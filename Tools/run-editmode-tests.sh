#!/bin/bash
# Usage: bash Tools/run-editmode-tests.sh [testFilter]
S="${TEMP:-/tmp}/horde-tests"
mkdir -p "$S"
cd "/c/Users/Yavuz/unity projeleri/Horde simulator/My project"
rm -f "$S/results.xml"
"/c/Program Files/Unity/Hub/Editor/6000.5.0f1/Editor/Unity.exe" -batchmode -nographics -projectPath "$(pwd -W)" -runTests -testPlatform EditMode -testResults "$S/results.xml" -logFile "$S/test.log" ${1:+-testFilter "$1"}
echo exit=$?
grep -E "error CS" "$S/test.log" | sort -u | head -20
grep -o 'name="[A-Za-z_(),0-9 ]*" fullname="[^"]*" [^>]*result="[A-Za-z]*"' "$S/results.xml" | sed -E 's/fullname="[^"]*"//; s/ [a-z]+="[^"]*"//g' | head -40
grep -oE 'name="[^"]+"[^>]*result="Failed"' "$S/results.xml" | head
grep -A6 "<failure>" "$S/results.xml" | head -30
grep -E "SiegeReport|BalanceReport|Exception" "$S/test.log" | grep -v "^\s*at " | sort -u | head -20
