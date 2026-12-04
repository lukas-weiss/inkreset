#!/usr/bin/env bash
# Legt bei Bedarf die Umgebung mit festen Versionen an und führt alle Tests aus. Keine Verbindung zu einem Drucker.
set -euo pipefail
cd "$(dirname "$0")"
if [ ! -x .venv/bin/python ]; then
  python3 -m venv .venv
  .venv/bin/pip install -q -e ".[test]"
fi
.venv/bin/python -m pytest "$@"
