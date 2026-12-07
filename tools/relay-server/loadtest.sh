#!/bin/bash
# Load test of relay.py on the server: a separate instance on port 18444 (no developer token, a temporary certificate, nothing of the running service is touched),
# limited to 2 cores and 1 GB, and a load generator (loadtest.py, a few processes) on the same machine. Usage: bash loadtest.sh [stage ...]   a stage is "clients:processes", e.g. 600:1 3000:3
set -u
DIR=/tmp/relay-loadtest
PORT=18444
mkdir -p "$DIR"
cd "$DIR"
[ -f cert.pem ] || openssl req -x509 -newkey rsa:2048 -nodes -keyout key.pem -out cert.pem -days 1 -subj "/CN=loadtest" 2>/dev/null
echo testkey > keys.txt
: > dev.codes
STAGES=("$@")
[ ${#STAGES[@]} -eq 0 ] && STAGES=(600:1 3000:3 10000:5)

sudo systemd-run --quiet --unit=aion2-relay-loadtest -p CPUQuota=200% -p MemoryMax=1G -p LimitNOFILE=200000 -p User=ubuntu \
  --setenv=PORT=$PORT --setenv=CERT=$DIR/cert.pem --setenv=KEY=$DIR/key.pem --setenv=KEY_FILE=$DIR/keys.txt --setenv=REQUIRE_DEV=0 \
  --setenv=MAX_PER_IP=1000000 --setenv=MAX_CONN=1000000 --setenv=PACKET_DIR=$DIR/packets \
  /usr/bin/python3 /opt/aion2-relay/relay.py
sleep 2
PID=$(systemctl show -p MainPID --value aion2-relay-loadtest)
echo "test relay pid $PID"

for stage in "${STAGES[@]}"; do
  total=${stage%%:*}
  procs=${stage##*:}
  per=$(( (total / procs / 6) * 6 ))
  echo "== stage: $total clients, $procs processes ($per each), a cast about every 5 s per client"
  rm -f out.*.json mon.txt
  ( while kill -0 $PID 2>/dev/null; do
      echo "$(date +%T) $(ps -o %cpu=,rss=,nlwp= -p $PID | tr -s ' ') load $(cut -d' ' -f1 /proc/loadavg)" >> mon.txt
      sleep 5
    done ) &
  MON=$!
  for p in $(seq 0 $((procs - 1))); do
    ( ulimit -n 65535; python3 /tmp/loadtest.py --port $PORT --clients $per --party 6 --interval 5 --seconds 60 --ramp ${RAMP:-15} --offset $((p * 1000000)) > out.$p.json 2>out.$p.err ) &
  done
  wait $(jobs -p | grep -v "^$MON$") 2>/dev/null
  kill $MON 2>/dev/null
  for p in $(seq 0 $((procs - 1))); do cat out.$p.json; cat out.$p.err | tail -2; done
  echo "server samples (time %cpu rss_kb threads load):"
  awk 'NR%2==1' mon.txt | tail -12
  sleep 5
done

sudo systemctl stop aion2-relay-loadtest
echo "stopped"
