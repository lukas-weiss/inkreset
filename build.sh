#!/usr/bin/env bash
# Baut InkReset.exe (GUI) und InkResetProbe.exe (Konsole, nur lesen) mit dem in Windows
# eingebauten C#-Compiler. Laeuft unter WSL; csc.exe kann keine \\wsl$-Pfade, daher wird
# ueber einen Ordner im Windows-Temp gebaut.
set -euo pipefail
cd "$(dirname "$0")"

CSC=/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
WINTEMP=$(wslpath "$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')")
[ -n "$WINTEMP" ] && [ -d "$WINTEMP" ] || { echo "Windows-Temp nicht gefunden (läuft das unter WSL?)"; exit 1; }
# Eigener Ordner pro Lauf, damit parallele Builds sich nicht stören; wird am Ende entfernt
BUILD="$WINTEMP/inkreset-build-$$"
trap 'rm -rf "$BUILD"' EXIT
mkdir -p "$BUILD" dist
cp src/*.cs tools/MakeIcon.cs res/app.manifest "$BUILD/"
cp tests/Tests.cs "$BUILD/"

# set -e und pipefail brechen bei einem Compilerfehler ab; die Ausgabe wird nur von \r befreit
csc() { "$CSC" /nologo /codepage:65001 /warnaserror+ "$@" | tr -d '\r'; }

cd "$BUILD"
# 1. Icon zeichnen
csc /target:exe /out:MakeIcon.exe /r:System.Drawing.dll MakeIcon.cs
./MakeIcon.exe InkReset.ico icon-256.png

common=(/optimize+ /platform:anycpu /r:System.dll /r:System.Core.dll /r:System.Web.Extensions.dll)
# 2. Konsolen-Werkzeug (nur lesen)
csc "${common[@]}" /target:exe /out:InkResetProbe.exe Core.cs Snmp.cs UsbBridge.cs History.cs Probe.cs
# 3. GUI: alle Quellen aus src/ ausser dem Konsolenprogramm
gui_sources=$(cd "$OLDPWD" && ls src/*.cs | xargs -n1 basename | grep -v -x Probe.cs)
csc "${common[@]}" /target:winexe /out:InkReset.exe /win32icon:InkReset.ico /win32manifest:app.manifest \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll $gui_sources
# 4. Unit-Tests (Kern ohne GUI) bauen und ausfuehren; ein Fehler bricht den Build ab
csc "${common[@]}" /target:exe /out:InkResetTests.exe Core.cs Snmp.cs UsbBridge.cs History.cs Tests.cs
# USB-Hilfsdatei (falls mit ./build-usb.sh gebaut) neben die Tests legen, damit der Ende-zu-Ende-Test laeuft
if [ -f "$OLDPWD/dist/inkreset-epc.exe" ]; then cp "$OLDPWD/dist/inkreset-epc.exe" .; fi
if ! ./InkResetTests.exe | tr -d '\r'; then echo "Unit-Tests fehlgeschlagen"; exit 1; fi
cd - >/dev/null

cp "$BUILD/InkReset.exe" "$BUILD/InkResetProbe.exe" dist/
cp "$BUILD/InkReset.ico" "$BUILD/icon-256.png" dist/
echo "Fertig: $(pwd)/dist"
