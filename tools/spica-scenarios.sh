#!/usr/bin/env bash
set -uo pipefail
cd "$(dirname "$0")/.." || exit 1

APP=src/Spica-Kg/bin/Debug/net10.0
OUT=${SPICA_SCENARIO_OUT:-/tmp/spica-scenarios}
BASE=${SPICA_SCENARIO_BASE:-tests/baselines}

record=0
only=""

for arg in "$@"; do
  case "$arg" in
    --record) record=1 ;;
    --no-pixels|-pixels) ;;
    -*) echo "未知参数: $arg"; exit 2 ;;
    *) only="$only $arg" ;;
  esac
done

if [ ! -x "$APP/Spica-Kg" ]; then
  echo "找不到 $APP/Spica-Kg，先构建：dotnet build src/Spica-Kg/Spica-Kg.csproj -c Debug"
  exit 2
fi

mkdir -p "$OUT" || exit 2
if [ "$record" = 1 ]; then
  mkdir -p "$BASE" || exit 2
fi

if [ -z "$only" ]; then
  for f in tests/scenarios/*.spica; do
    [ -e "$f" ] || continue
    only="$only $(basename "$f" .spica)"
  done
fi

if [ -z "$only" ]; then
  echo "tests/scenarios 下没有场景"
  exit 2
fi

fail=0
set -f
for name in $only; do
  file="tests/scenarios/$name.spica"
  if [ ! -f "$file" ]; then
    echo "FAIL $name  缺场景文件 $file"
    fail=1
    continue
  fi

  envstr=""
  script=""
  in_script=0
  while IFS= read -r line; do
    case "$line" in
      ''|'#'*) continue ;;
      '---') in_script=1; continue ;;
    esac
    if [ "$in_script" = 1 ]; then
      script="${script:+$script;}$line"
    else
      envstr="$envstr $line"
    fi
  done < "$file"

  dump="$OUT/$name.dump"
  log="$OUT/$name.log"
  rm -f "$dump"

  if [ -n "$script" ]; then
    env SPICA_HEADLESS=1 SPICA_KG_BACKEND=fixture SPICA_KG_SCHEME=dark \
        SPICA_HIT_DUMP="$dump" SPICA_SCRIPT="$script" $envstr \
        "$APP/Spica-Kg" >"$log" 2>&1
  else
    env SPICA_HEADLESS=1 SPICA_KG_BACKEND=fixture SPICA_KG_SCHEME=dark \
        SPICA_HIT_DUMP="$dump" $envstr \
        "$APP/Spica-Kg" >"$log" 2>&1
  fi

  if [ ! -f "$dump" ]; then
    echo "FAIL $name  没有生成 dump（见 ${log}）"
    fail=1
    continue
  fi

  if [ "$record" = 1 ]; then
    cp "$dump" "$BASE/$name.dump"
    echo "record $name"
    continue
  fi

  if [ -f "$BASE/$name.dump" ]; then
    if diff -q "$BASE/$name.dump" "$dump" >/dev/null 2>&1; then
      echo "ok   $name"
    else
      echo "FAIL $name  命中/滚动/文本 dump 与本地基线不同"
      echo "      diff $BASE/$name.dump $dump"
      fail=1
    fi
  else
    echo "ok   $name  （无本地基线，只验证可运行）"
  fi
done

if [ "$record" = 1 ]; then
  echo "基线已写入 $BASE"
  exit 0
fi

if [ "$fail" = 0 ]; then
  echo "全部通过"
else
  echo "有场景失败（结果在 ${OUT}）"
fi
exit "$fail"
