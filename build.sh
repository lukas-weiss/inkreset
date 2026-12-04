#!/usr/bin/env bash
# Baut InkReset.exe (GUI) und InkResetProbe.exe (Konsole, nur lesen) mit dem in Windows
# eingebauten C#-Compiler. Laeuft unter WSL; csc.exe kann keine \\wsl$-Pfade, daher wird
# ueber einen Ordner im Windows-Temp gebaut.
set -euo pipefail
cd "$(dirname "$0")"

CSC=/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
WINTEMP=$(wslpath "$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')")
BUILD="$WINTEMP/inkreset-build"

rm -rf "$BUILD" && mkdir -p "$BUILD" dist
cp src/*.cs "$BUILD/"

cd "$BUILD"
common=(/nologo /codepage:65001 /optimize+ /platform:anycpu /r:System.dll /r:System.Core.dll)
"$CSC" "${common[@]}" /target:exe /out:InkResetProbe.exe Core.cs Snmp.cs Probe.cs | tr -d '\r'
"$CSC" "${common[@]}" /target:winexe /out:InkReset.exe \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll \
  Core.cs Snmp.cs MainForm.cs | tr -d '\r'
cd - >/dev/null

cp "$BUILD/InkReset.exe" "$BUILD/InkResetProbe.exe" dist/
echo "Fertig: $(pwd)/dist"
