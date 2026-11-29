#!/bin/bash
# Headless in-game tests for Wolf Taming on the Vintage Story dedicated server.
#
#   usage:  VINTAGE_STORY=/path/to/server bash TestHarness/run.sh <scenario>[+<scenario>...] [...]
#
# Each argument gets a brand-new world. Scenarios joined with '+' run one after another on the same
# world, each in its own server boot (that is how save/restart persistence is tested).
# The packaged mod from Releases/ is what gets installed, so build it first with: bash build.sh
#
#   env: WTT_DATA  where worlds and reports go (default: ${TMPDIR:-/tmp}/wolftaming-test)
#        WTT_PORT  server port (default 42993)
#        DOTNET    dotnet executable (default: dotnet)
set -u
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(dirname "$HERE")"
: "${VINTAGE_STORY:?set VINTAGE_STORY to the game or dedicated server folder}"
DOTNET="${DOTNET:-dotnet}"
DATA_ROOT="${WTT_DATA:-${TMPDIR:-/tmp}/wolftaming-test}"
PORT="${WTT_PORT:-42993}"
TIMEOUT="${WTT_TIMEOUT:-420}"

ZIP="$(ls -t "$REPO"/Releases/wolftaming_v*.zip 2>/dev/null | head -1)"
[ -n "$ZIP" ] || { echo "no Releases/wolftaming_v*.zip - run 'bash build.sh' first"; exit 2; }

"$DOTNET" build -c Release "$HERE/WolfTamingTest/WolfTamingTest.csproj" -nologo -v q >/dev/null || { echo "harness build failed"; exit 2; }

mkdir -p "$DATA_ROOT"
overall=0
for group in "$@"; do
  D="$DATA_ROOT/$(echo "$group" | tr '+' '_')"
  rm -rf "$D"; mkdir -p "$D/Mods/wolftamingtest"
  ( cd "$VINTAGE_STORY" && "$DOTNET" VintagestoryServer.dll --dataPath "$D" --setconfig "{
      \"Port\": $PORT, \"Ip\": \"127.0.0.1\", \"ServerName\": \"wolftaming-test\",
      \"VerifyPlayerAuth\": false, \"WhitelistMode\": 1, \"AdvertiseServer\": false, \"Upnp\": false,
      \"DisableModSafetyCheck\": true, \"PassTimeWhenEmpty\": false, \"AllowPvP\": true, \"CompressPackets\": false,
      \"MaxChunkRadius\": 4, \"MaxClients\": 16, \"ChatRateLimitMs\": 0, \"DefaultRoleCode\": \"suplayer\",
      \"WorldConfig\": {
        \"Seed\": \"424242\", \"WorldName\": \"wolftaming-test\", \"AllowCreativeMode\": true,
        \"PlayStyle\": \"surviveandbuild\", \"PlayStyleLangCode\": \"preset-surviveandbuild\", \"WorldType\": \"superflat\",
        \"WorldConfiguration\": { \"spawnRadius\": \"0\", \"temporalStorms\": \"off\", \"temporalStability\": \"false\", \"temporalRifts\": \"off\", \"harshWinters\": \"false\" }
      }
    }" > "$D/setconfig.out" 2>&1 )
  rc=$?; [ $rc = 200 ] || { echo "[$group] server config failed (rc=$rc)"; tail -5 "$D/setconfig.out"; overall=1; continue; }
  cp "$ZIP" "$D/Mods/"
  cp "$HERE"/WolfTamingTest/bin/wolftamingtest/WolfTamingTest.dll "$HERE"/WolfTamingTest/bin/wolftamingtest/modinfo.json "$D/Mods/wolftamingtest/"

  for sc in $(echo "$group" | tr '+' ' '); do
    FIFO="$D/stdin.fifo"; OUT="$D/console-$sc.out"
    rm -f "$FIFO" "$D/wtt-report-$sc.json"; mkfifo "$FIFO"
    t0=$(date +%s)
    ( cd "$VINTAGE_STORY" && WTT_SCENARIO="$sc" WTT_EXIT=1 exec "$DOTNET" VintagestoryServer.dll --dataPath "$D" < "$FIFO" > "$OUT" 2>&1 ) &
    srv=$!
    exec 9> "$FIFO"                       # keep stdin open so the server console never sees EOF
    for _ in $(seq 1 $((TIMEOUT * 5))); do kill -0 $srv 2>/dev/null || break; sleep 0.2; done
    if kill -0 $srv 2>/dev/null; then echo "[$sc] TIMEOUT after ${TIMEOUT}s"; echo "/stop 99" >&9; sleep 15; kill -0 $srv 2>/dev/null && kill -9 $srv; fi
    wait $srv; rc=$?
    exec 9>&-; rm -f "$FIFO"
    pass=$(grep -c '\[wtt\] PASS' "$OUT"); fail=$(grep -c '\[wtt\] FAIL' "$OUT")
    # anything the server itself reported as an error or exception, apart from the harness' own lines
    errs=$(grep -hE '\[(Server )?(Error|Fatal)\]|Exception' "$D"/Logs/server-main.log "$D"/Logs/server-debug.log 2>/dev/null | grep -v '\[wtt\]' | sort -u | wc -l)
    echo "[$sc] exit=$rc pass=$pass fail=$fail server_errors=$errs seconds=$(( $(date +%s) - t0 )) report=$D/wtt-report-$sc.json"
    grep '\[wtt\] FAIL' "$OUT" | sed 's/^/    /'
    [ "$errs" = 0 ] || grep -hE '\[(Server )?(Error|Fatal)\]|Exception' "$D"/Logs/server-main.log "$D"/Logs/server-debug.log 2>/dev/null | grep -v '\[wtt\]' | sort -u | head -15 | cut -c1-300 | sed 's/^/    ! /'
    cp "$D/Logs/server-main.log" "$D/server-main-$sc.log" 2>/dev/null
    [ $rc = 0 ] && [ "$fail" = 0 ] && [ "$errs" = 0 ] || overall=1
  done
done
exit $overall
