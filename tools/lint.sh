#!/usr/bin/env bash
# Prüft Code-Stil und Formatierung aller C#-Quellen mit dotnet format (Regeln in .editorconfig).
# Aufruf: tools/lint.sh          nur prüfen, Rückgabewert 1 bei Abweichungen
#         tools/lint.sh --fix    Abweichungen beheben
# Braucht das .NET SDK in WSL (siehe README, Abschnitt „Code style, linting and formatting“). Gebaut wird weiter mit csc.exe über build.sh.
set -euo pipefail
cd "$(dirname "$0")/.."

if ! command -v dotnet >/dev/null; then
  echo "dotnet nicht gefunden. Installieren: sudo apt install dotnet-sdk-10.0 (siehe README, Abschnitt Code style)"
  exit 1
fi

project=tools/lint/InkReset.Lint.csproj
if [[ ${1:-} == --fix ]]; then
  dotnet format "$project" --severity warn
else
  dotnet format "$project" --verify-no-changes --severity warn
fi
