#!/usr/bin/env bash
set -uo pipefail
cd "$(dirname "$0")/.." || exit 1

APP=${SPICA_RESPONSIVE_APP:-src/Spica-Kg/bin/Release/net10.0/Spica-Kg}
OUT=${SPICA_RESPONSIVE_OUT:-/tmp/spica-responsive}
SIZES=${SPICA_RESPONSIVE_SIZES:-"1280x832 1180x760 1024x768 900x700 800x560"}

if [ ! -x "$APP" ]; then
  echo "找不到 $APP，先构建：dotnet build src/Spica-Kg/Spica-Kg.csproj -c Release"
  exit 2
fi

mkdir -p "$OUT" || exit 2
fail=0

for size in $SIZES; do
  w=${size%x*}
  h=${size#*x}
  shot="$OUT/$size.bmp"
  if ! SPICA_HEADLESS=1 SPICA_KG_BACKEND=fixture SPICA_SIZE="$size" SPICA_SCALE=1 \
      SPICA_SHOT="$shot" "$APP" >/dev/null 2>"$OUT/$size.log"; then
    echo "FAIL run $size"
    fail=1
    continue
  fi
  if [ ! -f "$shot" ]; then
    echo "FAIL shot $size"
    fail=1
    continue
  fi
  dims=$(file "$shot" | sed -n 's/.*, \([0-9]*\) x \([0-9]*\) x [0-9]*,.*/\1x\2/p')
  if [ "$dims" != "$size" ]; then
    echo "FAIL size $size -> ${dims:-?}"
    fail=1
  else
    echo "ok   $size"
  fi
done

if [ "$fail" -eq 0 ]; then
  echo "[responsive] ok"
else
  echo "[responsive] FAILED"
fi
exit "$fail"
