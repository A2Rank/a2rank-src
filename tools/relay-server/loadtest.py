#!/usr/bin/env python3
"""
Load generator for relay.py (run it on the server against a separate test instance, never against the running service):
  python3 loadtest.py --port 18444 --clients 2000 --party 6 --interval 5 --seconds 60 --offset 0
Every client connects with TLS, says hello, names the other members of its party (a group of --party clients) and sends a cast about every --interval seconds
(random, 0.5x to 1.5x). Every cast carries its send time; each received cast gives a delivery time. Prints one JSON line:
connected, failed, sent, expected deliveries, received, delivery ratio, latency percentiles (ms).
The ids are OFFSET + number, so several processes can run side by side with different offsets (a multiple of --party).
"""
import argparse, asyncio, json, random, ssl, time


async def client(i, args, ctx, stats, start_at, end_at):
    me = str(args.offset + i)
    group = (i // args.party) * args.party
    others = [str(args.offset + group + k) for k in range(args.party) if group + k != i and group + k < args.clients]
    try:
        await asyncio.sleep(random.random() * args.ramp)
        reader, writer = await asyncio.wait_for(asyncio.open_connection("127.0.0.1", args.port, ssl=ctx), 20)
        writer.write((json.dumps({"hello": 1, "key": "testkey", "app": "0.2.43", "me": me}) + "\n").encode())
        await writer.drain()
        answer = await asyncio.wait_for(reader.readline(), 20)
        if b'"ok"' not in answer:
            stats["failed"] += 1
            writer.close()
            return
        writer.write((json.dumps({"party": others}) + "\n").encode())
        await writer.drain()
        stats["connected"] += 1
    except Exception:
        stats["failed"] += 1
        return

    async def reading():
        try:
            while True:
                line = await reader.readline()
                if not line:
                    return
                if b'"from"' in line:
                    msg = json.loads(line)
                    sent = msg["cast"].get("t")
                    if sent:
                        stats["lat"].append((time.time() - sent) * 1000)
                    stats["received"] += 1
        except Exception:
            return

    task = asyncio.create_task(reading())

    async def pinging():
        try:
            while True:
                await asyncio.sleep(30)
                writer.write(b'{"p":1}' + bytes([10]))
        except Exception:
            return

    ping = asyncio.create_task(pinging())
    try:
        await asyncio.sleep(max(0, start_at - time.time()))
        while time.time() < end_at:
            await asyncio.sleep(args.interval * (0.5 + random.random()))
            if time.time() >= end_at:
                break
            writer.write((json.dumps({"cast": {"s": 1727, "l": 25, "r": 24.7, "v": 1, "t": time.time()}}) + "\n").encode())
            await writer.drain()
            stats["sent"] += 1
            stats["expected"] += len(others)
        await asyncio.sleep(2)   # the last casts arrive
    except Exception:
        stats["errors"] += 1
    finally:
        task.cancel()
        ping.cancel()
        try:
            writer.close()
        except Exception:
            pass


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=18444)
    ap.add_argument("--clients", type=int, default=1000)
    ap.add_argument("--party", type=int, default=6)
    ap.add_argument("--interval", type=float, default=5)
    ap.add_argument("--seconds", type=float, default=60)
    ap.add_argument("--ramp", type=float, default=10)
    ap.add_argument("--offset", type=int, default=0)
    args = ap.parse_args()
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    stats = {"connected": 0, "failed": 0, "sent": 0, "expected": 0, "received": 0, "errors": 0, "lat": []}
    start_at = time.time() + args.ramp + 5
    end_at = start_at + args.seconds
    await asyncio.gather(*(client(i, args, ctx, stats, start_at, end_at) for i in range(args.clients)))
    lat = sorted(stats.pop("lat"))
    pick = lambda p: round(lat[min(len(lat) - 1, int(len(lat) * p))], 1) if lat else None
    stats.update(ratio=round(stats["received"] / stats["expected"], 4) if stats["expected"] else None, p50=pick(0.5), p95=pick(0.95), p99=pick(0.99), max=round(lat[-1], 1) if lat else None)
    print(json.dumps(stats))


asyncio.run(main())
