#!/bin/bash
# Runs TommyFries' built-in self-tests on a headless X server (needs Xvfb). Never touches your real accounts.
# usage: bash selftest.sh tommyfries      (or: bash selftest.sh "python3 tommyfries.py")
set -u
CMD="$1"
D=$(mktemp -d)
export WEBKIT_DISABLE_COMPOSITING_MODE=1 WEBKIT_DISABLE_DMABUF_RENDERER=1 LIBGL_ALWAYS_SOFTWARE=1 NO_AT_BRIDGE=1
Xvfb :99 -screen 0 1280x800x24 >/dev/null 2>&1 &
XPID=$!
export DISPLAY=:99
sleep 2
WRAP=""
command -v dbus-run-session >/dev/null && WRAP="dbus-run-session --"
run() { timeout 200 $WRAP $CMD --selftest "$1" "$2" "$D/$1.txt"; echo "exit code $?"; }
echo "== write";  run write "$D/data"
sleep 2
echo "== read";   run read  "$D/data"
echo "== first run of a brand-new user"; run load "$D/fresh"
kill $XPID 2>/dev/null
echo; echo "================ RESULTS"; cat "$D"/write.txt "$D"/read.txt "$D"/load.txt 2>/dev/null
P=$(cat "$D"/write.txt "$D"/read.txt 2>/dev/null | grep -c '^PASS')
F=$(cat "$D"/write.txt "$D"/read.txt 2>/dev/null | grep -c '^FAIL')
echo "PASS $P  FAIL $F"
grep -q 'ROW account "UTTP Forum"' "$D/load.txt" 2>/dev/null || { echo "first-run check failed"; exit 1; }
[ "$F" -eq 0 ] && [ "$P" -ge 15 ]
