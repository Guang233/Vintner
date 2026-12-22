#!/usr/bin/env bash
# Starts a packaged Vintner in an empty home and checks that its window opens and stays open.
# Usage: smoke-test.sh <display wrapper...> -- <program> [arguments]
# e.g.   smoke-test.sh xvfb-run -a -- ./artifacts/Vintner-x86_64.AppImage
set -euo pipefail

wrapper=()
while [ "$1" != -- ]; do wrapper+=("$1"); shift; done
shift
home=$(mktemp -d)
trap 'rm -rf "$home"' EXIT
mkdir -m 700 "$home/run"

# No session bus: neither the user's tray nor their keyring is touched.
set +e
env -i PATH="$PATH" HOME="$home" XDG_RUNTIME_DIR="$home/run" LANG=C.UTF-8 LIBGL_ALWAYS_SOFTWARE=1 \
    DBUS_SESSION_BUS_ADDRESS=unix:path=/nonexistent \
    timeout --kill-after=5 "${SMOKE_SECONDS:-15}" "${wrapper[@]}" "$@" > "$home/output" 2>&1
code=$?
set -e
cat "$home"/.local/state/vintner/logs/*.log || true
if [ $code -ne 124 ] && [ $code -ne 137 ]; then
    cat "$home/output"
    echo "Vintner ended by itself with code $code" >&2
    exit 1
fi
grep -q "Main window opened" "$home"/.local/state/vintner/logs/*.log
if grep -qE "terminated unexpectedly|Unhandled exception|Crash report written" "$home"/.local/state/vintner/logs/*.log; then exit 1; fi
echo "OK: the window opened and stayed open"
