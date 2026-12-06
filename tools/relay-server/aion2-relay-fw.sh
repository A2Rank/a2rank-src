#!/bin/sh
# Opens TCP 8444 for the party cooldown relay in the host firewall, with the same per-address limits as the upload receiver (8443). Idempotent (run by aion2-relay-fw).
# Undo: iptables -D INPUT -p tcp --dport 8444 -m comment --comment aion2-relay -j ACCEPT   (and the two rules with the comments aion2-relay-connlimit and aion2-relay-rate)
PORT=8444
LINE=$(( $(iptables -L INPUT --line-numbers -n | awk '/dpt:22/{print $1; exit}') + 1 ))
iptables -C INPUT -p tcp --dport $PORT -m comment --comment aion2-relay -j ACCEPT 2>/dev/null || iptables -I INPUT $LINE -p tcp --dport $PORT -m comment --comment aion2-relay -j ACCEPT
iptables -C INPUT -p tcp --dport $PORT -m connlimit --connlimit-above 30 --connlimit-mask 32 -m comment --comment aion2-relay-connlimit -j REJECT --reject-with tcp-reset 2>/dev/null || iptables -I INPUT $LINE -p tcp --dport $PORT -m connlimit --connlimit-above 30 --connlimit-mask 32 -m comment --comment aion2-relay-connlimit -j REJECT --reject-with tcp-reset
iptables -C INPUT -p tcp --dport $PORT --syn -m hashlimit --hashlimit-name aion2relay --hashlimit-above 20/second --hashlimit-burst 40 --hashlimit-mode srcip -m comment --comment aion2-relay-rate -j DROP 2>/dev/null || iptables -I INPUT $LINE -p tcp --dport $PORT --syn -m hashlimit --hashlimit-name aion2relay --hashlimit-above 20/second --hashlimit-burst 40 --hashlimit-mode srcip -m comment --comment aion2-relay-rate -j DROP
