#!/usr/bin/env python3
"""
Party cooldown relay: passes the skill casts of a player to the members of his party, in memory only (nothing is stored, no address is logged).
Who is in whose party comes from the clients themselves and is trusted only when both sides agree: A hears the cast of B only if A names B as a party member and B names A.
(The party id of the game is different for each member, so it cannot name a room.)

Protocol (TLS, one JSON object per line, UTF-8, at most MAX_LINE bytes):
  client -> {"hello":1,"key":"<app key>","app":"0.2.43","me":"<id of my character, 1-24 chars [0-9A-Za-z]>"}
  server -> {"ok":1}            or  {"err":"<reason>"} and the connection is closed
  client -> {"party":["<id>", ...]}   the other members of my party (at most MAX_PARTY), sent when it changes; replaces the list before
  client -> {"cast":{...}}      any JSON object up to MAX_LINE
  server -> {"from":"<id of the sender>","cast":{...}}   to the members that name each other with the sender
  client -> {"p":1}             keep-alive (every 30 s); the server answers {"p":1}; a connection that is silent for IDLE seconds is closed

Developer mode (the feature is not for everybody yet): the server holds secret codes (DEV_CODES_FILE, one per line) and a secret (DEV_SECRET_FILE); the token of a code is HMAC-SHA256(secret, code).
  client -> {"hello":1,"unlock":1,"key":"<app key>","code":"<code>"}   server -> {"ok":1,"token":"<token>"} or {"err":"code"|"slow"} and the connection is closed
  The hello must carry "dev":"<token>" of a code that is still in the file (REQUIRE_DEV=0 turns this off for the sharing; the packets always need it); removing a code from the file ends the tokens of it. The app keeps the token, never the code.
  Wrong codes are counted per address (FAIL_MAX in FAIL_WINDOW seconds, then "slow").

Packets of developers (a recording cut every 10 minutes, gzip), same connection rules:
  client -> {"hello":1,"key":..,"app":..,"me":"<id of the developer>","dev":"<token>","packets":1,"name":"<file name>","size":<bytes>} then exactly <size> raw bytes
  server -> {"ok":1} or {"err":"packet"|"full"}; the file is kept in PACKET_DIR/<me>/<name>. Room: PACKET_MAX per file, PACKET_QUOTA per developer and PACKET_TOTAL in all (the oldest files go first),
  and nothing is taken while the disk has less than PACKET_FREE_MIN free.

Limits (see the environment): MAX_PARTY, MAX_PER_IP connections per address, MAX_CONN in all, RATE messages per second per connection (a burst of BURST).
Needs: CERT (pem), KEY (pem of the cert), KEY_FILE (keys, one per line, optional "name:key") as the upload server has them. MIN_APP: refuse older apps.
"""
import asyncio, hashlib, hmac, json, os, re, ssl, sys, time
from collections import defaultdict

PORT = int(os.environ.get("PORT", "8444"))
CERT = os.environ.get("CERT", "/etc/aion2-upload/cert.pem")
KEY = os.environ.get("KEY", "/etc/aion2-upload/key.pem")
KEY_FILE = os.environ.get("KEY_FILE", "/etc/aion2-upload/upload.key")
MIN_APP = os.environ.get("MIN_APP", "")
MAX_LINE = int(os.environ.get("MAX_LINE", "1024"))
MAX_PARTY = int(os.environ.get("MAX_PARTY", "12"))
MAX_PER_IP = int(os.environ.get("MAX_PER_IP", "8"))
MAX_CONN = int(os.environ.get("MAX_CONN", "20000"))
IDLE = float(os.environ.get("IDLE", "90"))
HELLO_TIMEOUT = float(os.environ.get("HELLO_TIMEOUT", "10"))
RATE = float(os.environ.get("RATE", "5"))
BURST = float(os.environ.get("BURST", "20"))

DEV_SECRET_FILE = os.environ.get("DEV_SECRET_FILE", "/opt/aion2-relay/dev.secret")
DEV_CODES_FILE = os.environ.get("DEV_CODES_FILE", "/opt/aion2-relay/dev.codes")
REQUIRE_DEV = os.environ.get("REQUIRE_DEV", "1") != "0"
PACKET_DIR = os.environ.get("PACKET_DIR", "/var/lib/aion2-packets")
PACKET_MAX = int(os.environ.get("PACKET_MAX", str(24 * 1024 * 1024)))
PACKET_QUOTA = int(os.environ.get("PACKET_QUOTA", str(1024 ** 3)))
PACKET_TOTAL = int(os.environ.get("PACKET_TOTAL", str(4 * 1024 ** 3)))
PACKET_FREE_MIN = int(os.environ.get("PACKET_FREE_MIN", str(10 * 1024 ** 3)))
NAME_RE = re.compile(r"^[0-9A-Za-z][0-9A-Za-z._-]{0,79}$")
FAIL_MAX = int(os.environ.get("FAIL_MAX", "5"))
FAIL_WINDOW = float(os.environ.get("FAIL_WINDOW", "600"))
fails = {}                       # address -> [count, start of the window]

ME_RE = re.compile(r"^[0-9A-Za-z]{1,24}$")

conns = {}                       # me -> [writer, set of the members he names]
per_ip = defaultdict(int)
total = 0
stats = {"relayed": 0, "refused": 0, "started": time.time()}


def version(text):
    try:
        return tuple(int(p) for p in text.split("."))
    except ValueError:
        return None


def load_keys():
    keys = set()
    try:
        with open(KEY_FILE, encoding="utf-8") as f:
            for line in f:
                line = line.strip()
                if line and not line.startswith("#"):
                    keys.add(line.split(":", 1)[-1])
    except OSError as e:
        sys.stderr.write("cannot read the key file: %r\n" % (e,))
    return keys


KEYS = load_keys()


def read_lines(path):
    try:
        with open(path, encoding="utf-8") as f:
            return [l.strip() for l in f if l.strip() and not l.startswith("#")]
    except OSError:
        return []


def dev_token(code):
    secret = "".join(read_lines(DEV_SECRET_FILE)).encode("utf-8")
    return hmac.new(secret, code.encode("utf-8"), hashlib.sha256).hexdigest() if secret else None


def dev_tokens():
    return {t for t in (dev_token(c) for c in read_lines(DEV_CODES_FILE)) if t}


def too_many_fails(ip):
    now = time.monotonic()
    count, start = fails.get(ip, (0, now))
    if now - start > FAIL_WINDOW:
        count, start = 0, now
    return count >= FAIL_MAX


def note_fail(ip):
    now = time.monotonic()
    count, start = fails.get(ip, (0, now))
    if now - start > FAIL_WINDOW:
        count, start = 0, now
    fails[ip] = (count + 1, start)
    if len(fails) > 5000:
        for k in [k for k, v in fails.items() if now - v[1] > FAIL_WINDOW]:
            del fails[k]


def store_packets(me, name, data):
    """Writes one file and makes room: the oldest files of the developer, then the oldest of all, until the limits hold. Returns an error text or None."""
    try:
        os.makedirs(PACKET_DIR, exist_ok=True)
        st = os.statvfs(PACKET_DIR)
        if st.f_bavail * st.f_frsize - len(data) < PACKET_FREE_MIN:
            return "full"
        folder = os.path.join(PACKET_DIR, me)
        os.makedirs(folder, exist_ok=True)

        def files(root):
            out = []
            for d, _, names in os.walk(root):
                for n in names:
                    p = os.path.join(d, n)
                    try:
                        s = os.stat(p)
                        out.append((s.st_mtime, s.st_size, p))
                    except OSError:
                        pass
            return sorted(out)

        def trim(root, limit):
            items = files(root)
            total = sum(i[1] for i in items)
            for _, size, p in items:
                if total + len(data) <= limit:
                    break
                try:
                    os.remove(p)
                    total -= size
                except OSError:
                    pass
            return total + len(data) <= limit

        if len(data) > PACKET_QUOTA or not trim(folder, PACKET_QUOTA) or not trim(PACKET_DIR, PACKET_TOTAL):
            return "full"
        path = os.path.join(folder, name)
        with open(path + ".part", "wb") as f:
            f.write(data)
        os.replace(path + ".part", path)
        return None
    except OSError as e:
        sys.stderr.write("cannot store packets: %r\n" % (e,))
        return "full"


async def receive_packets(reader, writer, hello):
    name, size = str(hello.get("name", "")), hello.get("size")
    if not NAME_RE.match(name) or not isinstance(size, int) or isinstance(size, bool) or not 0 < size <= PACKET_MAX:
        await send(writer, {"err": "packet"})
        return
    data = await asyncio.wait_for(reader.readexactly(size), 180)
    err = await asyncio.get_running_loop().run_in_executor(None, store_packets, hello["me"], name, data)
    await send(writer, {"err": err} if err else {"ok": 1})
    if not err:
        sys.stderr.write("packets: %s %d bytes\n" % (hello["me"], size))


async def send(writer, obj):
    writer.write((json.dumps(obj, separators=(",", ":"), ensure_ascii=False) + "\n").encode("utf-8"))
    await writer.drain()


async def handle(reader, writer):
    global total
    peer = writer.get_extra_info("peername")
    ip = peer[0] if peer else "?"
    if total >= MAX_CONN or per_ip[ip] >= MAX_PER_IP:
        stats["refused"] += 1
        writer.close()
        return
    total += 1
    per_ip[ip] += 1
    me = None
    entry = None
    try:
        line = await asyncio.wait_for(reader.readline(), HELLO_TIMEOUT)
        hello = json.loads(line) if line and len(line) <= MAX_LINE else None
        err = None
        if not isinstance(hello, dict) or hello.get("hello") != 1:
            err = "hello"
        elif hello.get("key") not in KEYS:
            err = "key"
        elif hello.get("unlock") == 1:
            code = hello.get("code")
            if too_many_fails(ip):
                err = "slow"
            else:
                good = None
                if isinstance(code, str) and 0 < len(code) <= 64:
                    for c in read_lines(DEV_CODES_FILE):
                        if hmac.compare_digest(c.encode("utf-8"), code.encode("utf-8")):
                            good = dev_token(c)
                if good:
                    await send(writer, {"ok": 1, "token": good})
                    return
                note_fail(ip)
                err = "code"
        elif (REQUIRE_DEV or hello.get("packets") == 1) and not any(hmac.compare_digest(t, str(hello.get("dev", ""))) for t in dev_tokens()):   # (the packets of developers need the token even when the sharing is open to everybody)
            err = "dev"
        elif MIN_APP and (version(str(hello.get("app", ""))) or ()) < version(MIN_APP):
            err = "update"
        elif not ME_RE.match(str(hello.get("me", ""))):
            err = "id"
        if err:
            stats["refused"] += 1
            await send(writer, {"err": err})
            return
        if hello.get("packets") == 1:
            await receive_packets(reader, writer, hello)
            return
        me = hello["me"]
        entry = [writer, set()]
        old = conns.get(me)
        conns[me] = entry
        if old is not None:      # the same character connected again: the old connection goes
            old[0].close()
        await send(writer, {"ok": 1})

        tokens, last = BURST, time.monotonic()
        while True:
            line = await asyncio.wait_for(reader.readline(), IDLE)
            if not line or len(line) > MAX_LINE:
                break
            try:
                msg = json.loads(line)
            except ValueError:
                continue
            if not isinstance(msg, dict):
                continue
            if "p" in msg:
                await send(writer, {"p": 1})
                continue
            now = time.monotonic()
            tokens = min(BURST, tokens + (now - last) * RATE)
            last = now
            if tokens < 1:
                continue            # too many: dropped
            tokens -= 1
            party = msg.get("party")
            if isinstance(party, list):
                entry[1] = {p for p in party[:MAX_PARTY] if isinstance(p, str) and ME_RE.match(p) and p != me}
                continue
            cast = msg.get("cast")
            if not isinstance(cast, dict):
                continue
            out = (json.dumps({"from": me, "cast": cast}, separators=(",", ":"), ensure_ascii=False) + "\n").encode("utf-8")
            for other in entry[1]:
                target = conns.get(other)
                if target is not None and me in target[1]:
                    try:
                        target[0].write(out)
                        stats["relayed"] += 1
                    except Exception:
                        pass
    except (asyncio.TimeoutError, ConnectionError, OSError, asyncio.IncompleteReadError, ValueError, asyncio.LimitOverrunError):
        pass
    finally:
        if me is not None and conns.get(me) is entry:
            del conns[me]
        total -= 1
        per_ip[ip] -= 1
        if per_ip[ip] <= 0:
            del per_ip[ip]
        try:
            writer.close()
        except Exception:
            pass


async def report():
    while True:
        await asyncio.sleep(3600)
        sys.stderr.write("connections %d, relayed %d, refused %d\n" % (total, stats["relayed"], stats["refused"]))


async def main():
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(CERT, KEY)
    server = await asyncio.start_server(handle, "0.0.0.0", PORT, ssl=context, limit=MAX_LINE * 2, backlog=512, ssl_handshake_timeout=10)
    asyncio.create_task(report())
    sys.stderr.write("relay on port %d with %d key(s)\n" % (PORT, len(KEYS)))
    async with server:
        await server.serve_forever()


if __name__ == "__main__":
    asyncio.run(main())
