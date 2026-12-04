"""Verlauf echter Aktionen, dieselbe Datei und dasselbe Format wie die Windows-App (verlauf.txt)."""
from __future__ import annotations

import datetime
import os
from typing import Optional

FILE_NAME = "verlauf.txt"
HEADER = "# InkReset-Verlauf: Zeit, Aktion, Ergebnis, Drucker, Adresse, Seriennummer, Details (durch Tabulatoren getrennt)"


def _clean(text: Optional[object]) -> str:
    s = "" if text is None else str(text)
    return "".join(c if c.isprintable() else " " for c in s).replace("\t", " ").strip()[:200]


def add(folder: str, action: str, result: str, device, address, serial, details) -> str:
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, FILE_NAME)
    fresh = not os.path.exists(path)
    fields = [datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S"), action, result, device, address, serial, details]
    with open(path, "a", encoding="utf-8", newline="\r\n") as fh:
        if fresh:
            fh.write(HEADER + "\n")
        fh.write("\t".join(_clean(f) for f in fields) + "\n")
    return path


def try_add(folder: str, *args) -> Optional[str]:
    """Wie add, wirft aber nie: ein Fehler beim Verlauf darf keine Aktion stören. Gibt die Fehlermeldung zurück."""
    try:
        add(folder, *args)
        return None
    except OSError as exc:
        return str(exc)
