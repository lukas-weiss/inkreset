#!/usr/bin/env bash
# SPDX-License-Identifier: EUPL-1.2
# SPDX-FileCopyrightText: 2026 Lukas Weiß
# Prüft Code-Stil und Formatierung aller C#-Projekte mit dotnet format (Regeln in .editorconfig, ADR-013).
# Aufruf: tools/lint.sh          nur prüfen, Rückgabewert ungleich 0 bei Abweichungen
#         tools/lint.sh --fix    Abweichungen beheben
# Die Regeln gelten auch beim Bauen (EnforceCodeStyleInBuild); dieses Skript prüft zusätzlich die reine Formatierung.
set -euo pipefail
cd "$(dirname "$0")/.."
command -v dotnet >/dev/null || { echo "dotnet nicht gefunden: .NET SDK 10 installieren (README, Abschnitt Building)"; exit 1; }
if [[ ${1:-} == --fix ]]; then
  dotnet format InkReset.slnx --severity warn
else
  dotnet format InkReset.slnx --verify-no-changes --severity warn
fi
