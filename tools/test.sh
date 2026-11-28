#!/usr/bin/env bash
# Runs the plain-.NET wire-protocol tests (no game needed). Exit code 0 = every check passed.
set -euo pipefail
# THE MEMORY GATE (the owner, 2026-10-11: "use the memory gate"). A dotnet build or test run is a heavy job on this shared 31 GB machine, so it
# goes through ~/valheim-testbed/heavy.sh: one heavy job at a time machine-wide, waits for cap + 8 GB of free RAM, runs memory-capped, logs to
# ~/valheim-testbed/heavy.log. ALICE_GATED marks "already inside the gate" so the tools can call each other without taking the lock twice (a deadlock).
GATE="${HEAVY_SH:-$HOME/valheim-testbed/heavy.sh}"
if [ -z "${ALICE_GATED:-}" ] && [ -x "$GATE" ]; then
  export ALICE_GATED=1
  exec "$GATE" "${ALICE_GATE_CAP:-4G}" alice-test "$(readlink -f "$0")" "$@"
fi
cd "$(dirname "$0")/.."
DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
exec "$DOTNET" run --project tests/LinkTests -c Release
