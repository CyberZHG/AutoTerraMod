#!/bin/bash
# Usage: tools/headless/run.sh [seconds] [--fresh]
# Runs the mod on a headless tModLoader server and stops it after the given time,
# or earlier once AUTOTERRA_STOP_PATTERN (default "nav bench done" for the nav scenario) appears in the log.
SECONDS_TO_RUN=${1:-300}
TML="$HOME/Library/Application Support/Steam/steamapps/common/tModLoader"
WORLDS="$HOME/Library/Application Support/Terraria/tModLoader/Worlds"
HERE="$(cd "$(dirname "$0")" && pwd)"
WORLD_NAME=${AUTOTERRA_WORLD:-AutoTest}
CONFIG="$(mktemp -t autoterra-serverconfig)"
{ echo "world=$WORLDS/$WORLD_NAME.wld"; cat "$HERE/serverconfig.txt"; } > "$CONFIG"
MODS="$(mktemp -d -t autoterra-mods)"
cp "$HOME/Library/Application Support/Terraria/tModLoader/Mods/AutoTerraMod.tmod" "$MODS/"
WORKSHOP="$HOME/Library/Application Support/Steam/steamapps/workshop/content/1281930"
ENABLED='"AutoTerraMod"'
for EXTRA in $AUTOTERRA_EXTRA_MODS; do
	SRC="$HOME/Library/Application Support/Terraria/tModLoader/Mods/$EXTRA.tmod"
	if [[ ! -f "$SRC" ]]; then
		SRC="$(ls "$WORKSHOP"/*/*/"$EXTRA.tmod" 2>/dev/null \
			| awk -F/ '{print $(NF-1)"\t"$0}' | sort -V | tail -1 | cut -f2-)"
	fi
	if [[ -z "$SRC" || ! -f "$SRC" ]]; then
		echo "extra mod not found: $EXTRA" >&2
		exit 1
	fi
	cp "$SRC" "$MODS/"
	ENABLED="$ENABLED, \"$EXTRA\""
done
echo "[$ENABLED]" > "$MODS/enabled.json"
if [[ "$2" == "--fresh" ]]; then
	rm -f "$WORLDS"/AutoTest.wld "$WORLDS"/AutoTest.twld "$WORLDS"/AutoTest.wld.bak "$WORLDS"/AutoTest.twld.bak
fi
STOP_PATTERN=${AUTOTERRA_STOP_PATTERN:-}
if [[ -z "$STOP_PATTERN" && "$AUTOTERRA_SCENARIO" == "nav" ]]; then
	STOP_PATTERN="AutoTerraMod]: nav bench done"
fi
LOG="$TML/tModLoader-Logs/server.log"
cd "$TML" || exit 1
[[ -n "$STOP_PATTERN" && -f "$LOG" ]] && mv "$LOG" "$LOG.prev"
(tail -f /dev/null | AUTOTERRA_HEADLESS=1 "$TML/dotnet/dotnet" tModLoader.dll -server -config "$CONFIG" -modpath "$MODS" -nosteam > "$HERE/server-console.txt" 2>&1) &
SERVER_SHELL=$!
WAITED=0
while (( WAITED < SECONDS_TO_RUN )); do
	sleep 2
	WAITED=$((WAITED + 2))
	if [[ -n "$STOP_PATTERN" && -f "$LOG" ]] && grep -aq "$STOP_PATTERN" "$LOG"; then
		echo "stop pattern seen after $WAITED s"
		break
	fi
done
pkill -9 -f "$CONFIG"
sleep 3
pkill -P "$SERVER_SHELL" 2>/dev/null
kill "$SERVER_SHELL" 2>/dev/null
rm -f "$CONFIG"
rm -rf "$MODS"
echo "server stopped after ${WAITED} s; see $TML/tModLoader-Logs/server.log"
