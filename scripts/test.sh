#!/usr/bin/env bash
# Run tests headless: scripts/test.sh [EditMode|PlayMode]. Close the Unity editor for this project first.
set -uo pipefail
source "$(dirname "$0")/_unity.sh"
mode="${1:-EditMode}"
out="$PROJECT_DIR/TestResults/$mode"
"$UNITY" -batchmode -projectPath "$PROJECT_DIR" -runTests -testPlatform "$mode" -testResults "$out.xml" -logFile "$out.log"
code=$?
grep -hE "error CS" "$out.log" | sort -u | head -30
[ -f "$out.xml" ] && grep -oE '<test-run [^>]*' "$out.xml" | grep -oE ' (total|passed|failed)="[0-9]*"' | tr '\n' ' ' && echo
grep -E -A3 'result="Failed"' "$out.xml" 2>/dev/null | grep -oE 'fullname="[^"]*"|CDATA\[.*' | head -40
exit $code
