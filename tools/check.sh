#!/usr/bin/env bash
# Everything that must stay green before Alice is handed over: the wire/escrow/key-press tests on plain .NET,
# a Release build with 0 warnings and 0 errors, and refcheck (every game member and Harmony target resolves
# against the current client assemblies). Exit code 0 = all three passed.
set -euo pipefail
# THE MEMORY GATE (the owner, 2026-10-11: "use the memory gate"). A dotnet build or test run is a heavy job on this shared 31 GB machine, so it
# goes through ~/valheim-testbed/heavy.sh: one heavy job at a time machine-wide, waits for cap + 8 GB of free RAM, runs memory-capped, logs to
# ~/valheim-testbed/heavy.log. ALICE_GATED marks "already inside the gate" so the tools can call each other without taking the lock twice (a deadlock).
GATE="${HEAVY_SH:-$HOME/valheim-testbed/heavy.sh}"
if [ -z "${ALICE_GATED:-}" ] && [ -x "$GATE" ]; then
  export ALICE_GATED=1
  exec "$GATE" "${ALICE_GATE_CAP:-4G}" alice-check "$(readlink -f "$0")" "$@"
fi
cd "$(dirname "$0")/.."
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
R="${LIBS_TOOLS:-$HOME/WubarrkCODING/ValheimMods/libs-Tools}"

echo "== tests =="
"$DOTNET" run --project tests/LinkTests -c Release | tail -3

echo "== build =="
OUT="$("$DOTNET" build Alice.csproj -c Release 2>&1)"
echo "$OUT" | tail -4
echo "$OUT" | grep -q "0 Warning(s)" || { echo "FAIL: the build has warnings"; exit 1; }
echo "$OUT" | grep -q "0 Error(s)" || { echo "FAIL: the build has errors"; exit 1; }

echo "== refcheck (against $R/1.0/client) =="
"$DOTNET" run --project "$R/refcheck" -c Release -- bin/Release/net472/Alice.dll --refs "$R/1.0/client" --refs "$R" | tail -4
echo "all green"
