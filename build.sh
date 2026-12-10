#!/usr/bin/env bash
# Baut InkReset.exe (GUI) und InkResetProbe.exe (Konsole, nur lesen) mit dem in Windows
# eingebauten C#-Compiler. Laeuft unter WSL (Entwicklung) und in Git Bash unter Windows (GitHub Actions).
# csc.exe kann keine \\wsl$-Pfade, daher wird ueber einen Ordner im Windows-Temp gebaut.
set -euo pipefail
cd "$(dirname "$0")"

if command -v wslpath >/dev/null; then
  # WSL: Windows-Umgebungsvariablen ueber cmd.exe, Pfade mit wslpath
  win_env() { cmd.exe /c "echo %$1%" 2>/dev/null | tr -d '\r'; }
  to_unix() { wslpath "$1"; }
  to_win() { wslpath -w "$1"; }
elif command -v cygpath >/dev/null; then
  # Git Bash: Variablen direkt, MSYS schreibt manche gross (SYSTEMROOT); Argumente wie /target:exe nicht in Pfade
  # umwandeln lassen
  win_env() { printenv "$1" || printenv "${1^^}" || true; }
  to_unix() { cygpath -u "$1"; }
  to_win() { cygpath -w "$1"; }
  export MSYS2_ARG_CONV_EXCL='*'
else
  echo "Weder WSL noch Git Bash: build.sh braucht Windows (csc.exe)."; exit 1
fi

sysroot=$(win_env SystemRoot)
[ -n "$sysroot" ] || { echo "SystemRoot nicht gefunden"; exit 1; }
CSC="$(to_unix "$sysroot")/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
[ -x "$CSC" ] || { echo "csc.exe nicht gefunden: $CSC"; exit 1; }
wintemp=$(win_env TEMP)
[ -n "$wintemp" ] || { echo "TEMP nicht gefunden"; exit 1; }
WINTEMP=$(to_unix "$wintemp")
[ -n "$WINTEMP" ] && [ -d "$WINTEMP" ] || { echo "Windows-Temp nicht gefunden"; exit 1; }
# Eigener Ordner pro Lauf, damit parallele Builds sich nicht stören; wird am Ende entfernt
BUILD="$WINTEMP/inkreset-build-$$"
trap 'rm -rf "$BUILD"' EXIT
mkdir -p "$BUILD" dist
cp src/*.cs tools/MakeIcon.cs res/app.manifest "$BUILD/"
cp tests/Tests.cs "$BUILD/"
cp -R usb "$BUILD/"

# set -e und pipefail brechen bei einem Compilerfehler ab; die Ausgabe wird nur von \r befreit
csc() { "$CSC" /nologo /codepage:65001 /warnaserror+ "$@" | tr -d '\r'; }

cd "$BUILD"
# 1. Icon zeichnen
csc /target:exe /out:MakeIcon.exe /r:System.Drawing.dll MakeIcon.cs
./MakeIcon.exe InkReset.ico icon-256.png

# USB: epson-usb (unveraendert) und host.py als Ressourcen; Pakete heissen pkg/<name>, Module py/<name>
# shellcheck disable=SC2054  # Kommas gehoeren zur csc-Syntax /resource:<datei>,<name>
usb_res=(/resource:usb/host.py,host.py /resource:usb/epson_usb/LICENSE,epson_usb/LICENSE)
while IFS= read -r f; do
  mod=${f#usb/}; mod=${mod%.py}; mod=${mod//\//.}
  if [[ $mod == *.__init__ ]]; then usb_res+=("/resource:$f,pkg/${mod%.__init__}"); else usb_res+=("/resource:$f,py/$mod"); fi
done < <(cd "$OLDPWD" && find usb/epson_usb -name '*.py' | sort)
common=(/optimize+ /platform:anycpu /r:System.dll /r:System.Core.dll /r:System.Web.Extensions.dll)
# 2. Konsolen-Werkzeug (nur lesen)
csc "${common[@]}" /target:exe /out:InkResetProbe.exe "${usb_res[@]}" Core.cs Snmp.cs UsbPython.cs History.cs Lang.cs Probe.cs
# 3. GUI: alle Quellen aus src/ ausser dem Konsolenprogramm
mapfile -t gui_sources < <(cd "$OLDPWD" && find src -maxdepth 1 -name '*.cs' ! -name Probe.cs -printf '%f\n' | sort)
csc "${common[@]}" "${usb_res[@]}" /target:winexe /out:InkReset.exe /win32icon:InkReset.ico /win32manifest:app.manifest \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll "${gui_sources[@]}"
# 4. Unit-Tests (Kern ohne GUI) bauen und ausfuehren; ein Fehler bricht den Build ab
csc "${common[@]}" /target:exe /out:InkResetTests.exe "${usb_res[@]}" Core.cs Snmp.cs UsbPython.cs History.cs Lang.cs Messages.cs SimulatedPrinter.cs Tests.cs
if ! ./InkResetTests.exe | tr -d '\r'; then echo "Unit-Tests fehlgeschlagen"; exit 1; fi
cd - >/dev/null

cp "$BUILD/InkReset.exe" "$BUILD/InkResetProbe.exe" dist/
cp "$BUILD/InkReset.ico" "$BUILD/icon-256.png" dist/
echo "Fertig: $(pwd)/dist"

# Zum Starten in einen lokalen Windows-Ordner kopieren: Aus \\wsl.localhost fragt Windows bei jedem Start nach
# (Netzwerkpfad). Ziel aenderbar mit INKRESET_APP_DIR (Windows- oder WSL-Pfad), INKRESET_APP_DIR=- schaltet es ab.
# InkReset-Daten (Verlauf, Backups) im Zielordner bleibt unberuehrt.
app_dir=${INKRESET_APP_DIR:-$(to_unix "$(win_env USERPROFILE)")/InkReset}
if [ "$app_dir" != "-" ]; then
  [[ $app_dir == /* ]] || app_dir=$(to_unix "$app_dir")
  mkdir -p "$app_dir"
  if cp dist/InkReset.exe dist/InkResetProbe.exe "$app_dir/" 2>/dev/null; then
    echo "Zum Starten: $(to_win "$app_dir")\InkReset.exe"
  else
    echo "Hinweis: Kopieren nach $(to_win "$app_dir") fehlgeschlagen (läuft InkReset gerade?). dist/ ist aktuell."
  fi
fi
