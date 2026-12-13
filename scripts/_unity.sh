# Shared settings for the helper scripts. Override with: UNITY=/path/to/Unity.exe
UNITY="${UNITY:-/f/Unity/6000.6.12f1/Editor/Unity.exe}"
PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && { pwd -W 2>/dev/null || pwd; })"
mkdir -p "$PROJECT_DIR/TestResults"
