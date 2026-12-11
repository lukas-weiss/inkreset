#!/usr/bin/env bash
# Legt bei Bedarf die Umgebung an und führt alle Tests aus. Keine Verbindung zu einem Drucker.
# Abhängigkeiten nur aus requirements.txt (Lock-Datei mit SHA-256, ADR-014); ändert sie sich, wird neu installiert.
set -euo pipefail
cd "$(dirname "$0")"
lock=$(sha256sum requirements.txt | cut -d' ' -f1)
if [ ! -x .venv/bin/python ] || [ "$(cat .venv/.lock-sha256 2>/dev/null)" != "$lock" ]; then
  rm -rf .venv
  python3 -m venv .venv
  .venv/bin/pip install -q --require-hashes -r requirements.txt
  .venv/bin/pip install -q --no-deps -e .
  echo "$lock" > .venv/.lock-sha256
fi
.venv/bin/python -m pytest "$@"
