#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.." || exit 1

APP=src/Spica-Kg/bin/Debug/net10.0/Spica-Kg
DIR=${1:-src/Spica-Kg/Data}

if [ ! -x "$APP" ]; then
  echo "找不到 $APP，先构建：dotnet build src/Spica-Kg/Spica-Kg.csproj -c Debug"
  exit 2
fi

rm -rf "$DIR/.snapshot-state"
mkdir -p "$DIR/.snapshot-state"

env SPICA_KG_EMPTY_STATE=1 SPICA_KG_RECORD_SNAPSHOT=1 \
  "$APP" --record-snapshot "$DIR"

rm -rf "$DIR/.snapshot-state"
echo "[snapshot] ready: $DIR/snapshot.json"
