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
cp src/*.cs tools/*.cs res/app.manifest "$BUILD/"
cp tests/Tests.cs "$BUILD/"

csc() { "$CSC" /nologo /codepage:65001 /warnaserror+ "$@" | tr -d '\r'; return "${PIPESTATUS[0]}"; }

cd "$BUILD"
# 1. Icon zeichnen
csc /target:exe /out:MakeIcon.exe /r:System.Drawing.dll MakeIcon.cs
./MakeIcon.exe InkReset.ico icon-256.png

common=(/optimize+ /platform:anycpu /r:System.dll /r:System.Core.dll)
# 2. Konsolen-Werkzeug (nur lesen)
csc "${common[@]}" /target:exe /out:InkResetProbe.exe Core.cs Snmp.cs Probe.cs
# 3. GUI: alle Quellen ausser den Konsolenprogrammen
gui_sources=$(ls *.cs | grep -v -x -e Probe.cs -e MakeIcon.cs -e Tests.cs)
csc "${common[@]}" /target:winexe /out:InkReset.exe /win32icon:InkReset.ico /win32manifest:app.manifest \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll $gui_sources
# 4. Unit-Tests (Kern ohne GUI) bauen und ausfuehren; ein Fehler bricht den Build ab
csc "${common[@]}" /target:exe /out:InkResetTests.exe Core.cs Snmp.cs Tests.cs
./InkResetTests.exe | tr -d '\r'
[ "${PIPESTATUS[0]}" -eq 0 ] || { echo "Unit-Tests fehlgeschlagen"; exit 1; }
cd - >/dev/null

cp "$BUILD/InkReset.exe" "$BUILD/InkResetProbe.exe" dist/
cp "$BUILD/InkReset.ico" "$BUILD/icon-256.png" dist/
echo "Fertig: $(pwd)/dist"
