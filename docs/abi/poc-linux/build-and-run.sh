#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
OUT="$ROOT/build"
KONANC="${KONANC:-kotlinc-native}"
CINTEROP="${CINTEROP:-cinterop}"

mkdir -p "$OUT"
cd "$ROOT"
cat > "$OUT/wcl.def" <<DEF
headers = wcl-application-abi-v0.h
headerFilter = wcl-application-abi-v0.h
compilerOpts = -I$ROOT/..
package = wclabi
DEF
"$CINTEROP" -def "$OUT/wcl.def" -o "$OUT/wclabi"
"$KONANC" "$ROOT/Entry.kt" \
  -library "$OUT/wclabi.klib" \
  -produce dynamic \
  -module-name wcl_abi_poc \
  -o "$OUT/libwcl_abi_poc.so"

cc -std=c11 -Wall -Wextra -Werror \
  -I"$ROOT" "$ROOT/host.c" -ldl -o "$OUT/host"

"$OUT/host" "$OUT/libwcl_abi_poc.so"
