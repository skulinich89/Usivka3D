#!/usr/bin/env bash
# Run the built game on autopilot and save screenshots: scripts/shots.sh [names,comma,separated]
source "$(dirname "$0")/_unity.sh"
out="$PROJECT_DIR/Screenshots/auto"
mkdir -p "$out"
"$PROJECT_DIR/Build/Sloboda.exe" -shots "$out" ${1:+-only "$1"} -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -logFile "$PROJECT_DIR/TestResults/player.log"
cat "$out/report.txt"
