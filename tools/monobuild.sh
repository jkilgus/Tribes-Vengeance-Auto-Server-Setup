#!/bin/bash
# Test build with Mono's C# 5 compiler (checks the code also builds with the csc.exe in Windows). Not the release build.
cd "$(dirname "$0")/.."
RES=""; for f in payload/mods/*.u; do RES="$RES -resource:$f,mods/$(basename $f)"; done; for f in payload/settings/*; do RES="$RES -resource:$f,settings/$(basename $f)"; done
mcs -langversion:5 -target:winexe -optimize+ -out:"$1" -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Core.dll $RES src/*.cs 2>&1 | grep -v "succeeded\|CS0414"
