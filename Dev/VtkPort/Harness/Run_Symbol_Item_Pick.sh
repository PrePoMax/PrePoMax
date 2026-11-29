#!/bin/bash
# Integration: a click on a symbol of the view goes to the open item dialog, driven by Win32 messages.
# PREPOMAX_EXE selects another build.
set -e
ROOT_U="$(cd "$(dirname "$0")/../../.." && pwd)"
ROOT="$(cygpath -w "$ROOT_U")"
EXE="$(cygpath -u "${PREPOMAX_EXE:-$ROOT\PrePoMax\bin\x64\Debug\PrePoMax.com}")"
WORK="$(cygpath -w "${TEMP:-/tmp}")\SymbolItemPickWork"
mkdir -p "$(cygpath -u "$WORK")"
RESULT="$("$EXE" -f "$ROOT\APIs\Python\Test_Scripts\Models\cube.inp" -u MM_TON_S_C \
    --script "$ROOT\Dev\VtkPort\Harness\Test_Symbol_Item_Pick.py" --scriptArgs "$ROOT\Dev\VtkPort\Harness" -g No \
    -w "$WORK" | grep -E "^ok|^FAIL|TEST|Error|Exception|line")"
echo "$RESULT"
echo "$RESULT" | grep -q "TEST PASSED"
