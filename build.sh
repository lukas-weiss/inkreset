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
cp -r usb "$BUILD/"

# set -e und pipefail brechen bei einem Compilerfehler ab; die Ausgabe wird nur von \r befreit
csc() { "$CSC" /nologo /codepage:65001 /warnaserror+ "$@" | tr -d '\r'; }

cd "$BUILD"
# 1. Icon zeichnen
csc /target:exe /out:MakeIcon.exe /r:System.Drawing.dll MakeIcon.cs
./MakeIcon.exe InkReset.ico icon-256.png

# USB: epson-usb (unveraendert) und host.py als Ressourcen; Pakete heissen pkg/<name>, Module py/<name>
usb_res=(/resource:usb/host.py,host.py /resource:usb/epson_usb/LICENSE,epson_usb/LICENSE)
while IFS= read -r f; do
  mod=${f#usb/}; mod=${mod%.py}; mod=${mod//\//.}
  if [[ $mod == *.__init__ ]]; then usb_res+=("/resource:$f,pkg/${mod%.__init__}"); else usb_res+=("/resource:$f,py/$mod"); fi
done < <(cd "$OLDPWD" && find usb/epson_usb -name '*.py' | sort)
common=(/optimize+ /platform:anycpu /r:System.dll /r:System.Core.dll /r:System.Web.Extensions.dll)
# 2. Konsolen-Werkzeug (nur lesen)
csc "${common[@]}" /target:exe /out:InkResetProbe.exe "${usb_res[@]}" Core.cs Snmp.cs UsbPython.cs History.cs Probe.cs
# 3. GUI: alle Quellen aus src/ ausser dem Konsolenprogramm
gui_sources=$(cd "$OLDPWD" && ls src/*.cs | xargs -n1 basename | grep -v -x Probe.cs)
csc "${common[@]}" "${usb_res[@]}" /target:winexe /out:InkReset.exe /win32icon:InkReset.ico /win32manifest:app.manifest \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll $gui_sources
# 4. Unit-Tests (Kern ohne GUI) bauen und ausfuehren; ein Fehler bricht den Build ab
csc "${common[@]}" /target:exe /out:InkResetTests.exe "${usb_res[@]}" Core.cs Snmp.cs UsbPython.cs History.cs Tests.cs
if ! ./InkResetTests.exe | tr -d '\r'; then echo "Unit-Tests fehlgeschlagen"; exit 1; fi
cd - >/dev/null

cp "$BUILD/InkReset.exe" "$BUILD/InkResetProbe.exe" dist/
cp "$BUILD/InkReset.ico" "$BUILD/icon-256.png" dist/
echo "Fertig: $(pwd)/dist"

# Zum Starten in einen lokalen Windows-Ordner kopieren: Aus \\wsl.localhost fragt Windows bei jedem Start nach
# (Netzwerkpfad). Ziel aenderbar mit INKRESET_APP_DIR (Windows- oder WSL-Pfad), INKRESET_APP_DIR=- schaltet es ab.
# InkReset-Daten (Verlauf, Backups) im Zielordner bleibt unberuehrt.
app_dir=${INKRESET_APP_DIR:-$(wslpath "$(cmd.exe /c 'echo %USERPROFILE%' 2>/dev/null | tr -d '\r')")/InkReset}
if [ "$app_dir" != "-" ]; then
  [[ $app_dir == /* ]] || app_dir=$(wslpath "$app_dir")
  mkdir -p "$app_dir"
  if cp dist/InkReset.exe dist/InkResetProbe.exe "$app_dir/" 2>/dev/null; then
    echo "Zum Starten: $(wslpath -w "$app_dir")\InkReset.exe"
  else
    echo "Hinweis: Kopieren nach $(wslpath -w "$app_dir") fehlgeschlagen (läuft InkReset gerade?). dist/ ist aktuell."
  fi
fi
