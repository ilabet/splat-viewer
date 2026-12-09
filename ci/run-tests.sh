#!/usr/bin/env bash
# Opens the Splat Viewer project in Unity and runs the EditMode/PlayMode tests.
# Needs Unity 6 (6000.x) with the Android module; nothing here touches the grid.
set -euo pipefail
UNITY="${UNITY:-C:/Program Files/Unity/Hub/Editor/6000.5.1f1/Editor/Unity.exe}"
"$UNITY" -batchmode -nographics -quit -projectPath "$(dirname "$0")/../client" \
  -runTests -testPlatform EditMode -testResults "$(dirname "$0")/../Build/test-results.xml" \
  -logFile - | tee "$(dirname "$0")/../Build/test.log"
