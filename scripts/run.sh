#!/usr/bin/env bash
# Run an editor method headless: scripts/run.sh Class.Method [log name]. Close the Unity editor for this project first.
set -uo pipefail
source "$(dirname "$0")/_unity.sh"
log="$PROJECT_DIR/TestResults/${2:-run}.log"
"$UNITY" -batchmode -quit -projectPath "$PROJECT_DIR" ${1:+-executeMethod "Sloboda.EditorTools.$1"} -logFile "$log"
code=$?
grep -hE "error CS|Shader error|[A-Za-z]Exception:|^SLOBODA" "$log" | sort -u | head -40
exit $code
