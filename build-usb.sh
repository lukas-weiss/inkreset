#!/usr/bin/env bash
# Baut dist/inkreset-epc.exe (Python-Wrapper + epson_print_conf + epson-usb) mit dem Windows-Python unter WSL.
# Die Build-Umgebung liegt in %LOCALAPPDATA%\InkReset-build und wird wiederverwendet.
set -euo pipefail
cd "$(dirname "$0")"
win() { powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$@" | tr -d '\r'; }
LOCAL=$(wslpath "$(win '[Environment]::GetFolderPath("LocalApplicationData")')")
[ -d "$LOCAL" ] || { echo "LocalAppData nicht gefunden"; exit 1; }
ROOT="$LOCAL/InkReset-build"
SRC="$ROOT/src"
rm -rf "$SRC" && mkdir -p "$SRC"
cp -r python/inkreset_epc python/pyproject.toml python/pyinstaller_entry.py "$SRC/"
find "$SRC" -name __pycache__ -prune -exec rm -rf {} +
WROOT=$(wslpath -w "$ROOT")
PY="$WROOT\\venv\\Scripts\\python.exe"
if [ ! -x "$ROOT/venv/Scripts/python.exe" ]; then
  win "python -m venv '$WROOT\\venv'"
fi
win "& '$PY' -m pip install -q --disable-pip-version-check '$WROOT\\src' pyinstaller==6.16.0"
win "Set-Location '$WROOT\\src'; & '$PY' -m PyInstaller --noconfirm --clean --onefile --console --name inkreset-epc \
  --distpath '$WROOT\\dist' --workpath '$WROOT\\work' --specpath '$WROOT\\work' \
  --paths '$WROOT\\src\\inkreset_epc\\_vendor' --hidden-import epson_print_conf --hidden-import epson_usb_bridge \
  --collect-submodules epson_usb --collect-all pysnmp --collect-submodules pysnmp_sync_adapter \
  --add-data '$WROOT\\src\\inkreset_epc\\_vendor\\LICENSE;inkreset_epc/_vendor' pyinstaller_entry.py" | grep -E "ERROR|completed successfully" || true
cp "$ROOT/dist/inkreset-epc.exe" dist/
echo "Fertig: dist/inkreset-epc.exe ($(du -h dist/inkreset-epc.exe | cut -f1))"
