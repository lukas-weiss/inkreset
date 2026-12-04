# Einstieg für die Windows-Einzeldatei inkreset-epc.exe (PyInstaller)
import sys

# Umlaute in jeder Konsole: Ausgabe immer als UTF-8 (die Bridge spricht ohnehin ASCII-JSON)
for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

from inkreset_epc.cli import run  # noqa: E402

sys.exit(run())
