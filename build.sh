#!/usr/bin/env bash
# SPDX-License-Identifier: EUPL-1.2
# SPDX-FileCopyrightText: 2026 Lukas Weiß
# Baut und testet InkReset mit dem .NET SDK (ADR-010) und legt die fertigen exe-Dateien nach dist/.
# Läuft unter WSL (Entwicklung) und in Git Bash unter Windows (CI).
#   1. dotnet build (Release), Warnungen und Code-Stil sind Fehler
#   2. dotnet test: unter Windows alle Tests, unter WSL die Modul-Tests unter Linux und danach alle Tests unter Windows
#   3. dotnet publish: InkReset.exe und InkResetProbe.exe als je eine Datei (self-contained, win-x64)
#   4. nur WSL: Kopie nach %USERPROFILE%\InkReset zum Starten (Ziel änderbar mit INKRESET_APP_DIR, aus mit "-")
# Version: INKRESET_VERSION (e.g. 1.2.0 or 1.2.0-rc.1, set by the release workflow from the tag, ADR-025); without it
# the executables carry 0.0.0-dev from Directory.Build.props.
set -euo pipefail
cd "$(dirname "$0")"

if command -v wslpath >/dev/null; then
  wsl=1
  win_env() { cmd.exe /c "echo %$1%" 2>/dev/null | tr -d '\r'; }
  to_unix() { wslpath "$1"; }
  to_win() { wslpath -w "$1"; }
elif command -v cygpath >/dev/null; then
  wsl=0
  to_win() { cygpath -w "$1"; }
else
  echo "Weder WSL noch Git Bash: InkReset ist ein Windows-Programm."; exit 1
fi
command -v dotnet >/dev/null || { echo "dotnet nicht gefunden: .NET SDK 10 installieren (README, Abschnitt Building)"; exit 1; }

# Version from the release workflow (ADR-025), passed to build and publish as a global MSBuild property
props=()
if [ -n "${INKRESET_VERSION:-}" ]; then
  semver='^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z][0-9A-Za-z.-]*)?$'
  [[ $INKRESET_VERSION =~ $semver ]] || { echo "INKRESET_VERSION is not MAJOR.MINOR.PATCH[-suffix]: $INKRESET_VERSION"; exit 1; }
  props=("-p:Version=$INKRESET_VERSION")
fi

dotnet build InkReset.slnx -c Release --nologo "${props[@]}"

if [ "$wsl" = 1 ]; then
  dotnet test --project tests/InkReset.Tests -c Release --no-build
  # Alle Tests unter Windows: als eigenständige Test-exe in den Windows-Temp (aus \\wsl.localhost starten Programme
  # oft nicht), dort ausführen, danach löschen
  wintemp=$(to_unix "$(win_env TEMP)")
  run="$wintemp/inkreset-tests-$$"
  trap 'rm -rf "$run"' EXIT
  for t in InkReset.Tests InkReset.Gui.Tests; do
    dotnet publish "tests/$t" -c Release -r win-x64 --self-contained -o "$run/$t" --nologo -v:q
    echo "Tests unter Windows: $t"
    (cd "$run/$t" && "./$t.exe" 2>&1 | tr -d '\r')
  done
else
  dotnet test --solution InkReset.slnx -c Release --no-build
fi

for p in src/InkReset src/InkReset.Probe; do
  dotnet publish "$p" -c Release -r win-x64 -o dist --nologo "${props[@]}"
done
rm -f dist/*.pdb
cp src/InkReset/InkReset.ico dist/
# Licences next to the executables (ADR-023): InkReset (EUPL-1.2), the third-party parts, and the notices of the .NET
# runtime bundled into the self-contained executables (taken from the runtime pack the publish used)
cp LICENSE dist/LICENSE.txt
cp THIRD-PARTY-NOTICES.txt dist/
rt_version=$(dotnet msbuild src/InkReset -getProperty:BundledNETCoreAppPackageVersion)
pkg_root=$(dotnet msbuild src/InkReset -getProperty:NuGetPackageRoot)
rt_notices="${pkg_root//\\//}/microsoft.netcore.app.runtime.win-x64/$rt_version/THIRD-PARTY-NOTICES.TXT"
[ -f "$rt_notices" ] || { echo "Hinweise der .NET-Laufzeit fehlen: $rt_notices"; exit 1; }
cp "$rt_notices" dist/dotnet-THIRD-PARTY-NOTICES.txt
echo "Fertig: $(pwd)/dist ($(du -h dist/InkReset.exe | cut -f1) InkReset.exe)"

# Zum Starten in einen lokalen Windows-Ordner kopieren: Aus \\wsl.localhost fragt Windows bei jedem Start nach.
# Der Ordner InkReset-Daten dort bleibt unberührt.
if [ "$wsl" = 1 ]; then
  app_dir=${INKRESET_APP_DIR:-$(to_unix "$(win_env USERPROFILE)")/InkReset}
  if [ "$app_dir" != "-" ]; then
    [[ $app_dir == /* ]] || app_dir=$(to_unix "$app_dir")
    mkdir -p "$app_dir"
    if cp dist/InkReset.exe dist/InkResetProbe.exe dist/*.txt "$app_dir/" 2>/dev/null; then
      echo "Zum Starten: $(to_win "$app_dir")\\InkReset.exe"
    else
      echo "Hinweis: Kopieren nach $(to_win "$app_dir") fehlgeschlagen (läuft InkReset gerade?). dist/ ist aktuell."
    fi
  fi
fi
