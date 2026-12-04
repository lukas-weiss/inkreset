"""EEPROM-Backups: schreiben als JSON, lesen als JSON oder im Textformat der Windows-App InkReset.

Ein Backup enthält nur Adressen, die der Reset des Modells berührt. Beim Laden wird alles andere abgelehnt,
damit eine präparierte Datei nicht beliebige Speicherzellen setzen kann.
"""
from __future__ import annotations

import datetime
import json
import os
import re
from dataclasses import dataclass, field
from typing import Dict, Iterable, Optional

from .errors import BackupError

FORMAT = "inkreset-epc-backup"
VERSION = 1
MAX_SIZE = 64 * 1024


@dataclass
class Backup:
    model: str
    serial: str
    cells: Dict[int, int]
    created: str = ""
    reason: str = ""
    target: str = ""
    path: Optional[str] = None
    extra: Dict[str, str] = field(default_factory=dict)


def _clean(text: object, limit: int = 200) -> str:
    """Kopfwerte ohne Steuerzeichen, damit sie keine Zeilen oder Felder vortäuschen."""
    s = "" if text is None else str(text)
    return "".join(c if c.isprintable() else " " for c in s).strip()[:limit]


def save(folder: str, model: str, serial: str, cells: Dict[int, int], reason: str, target: str = "") -> str:
    """Schreibt ein neues Backup und gibt den Pfad zurück. Überschreibt nie eine vorhandene Datei."""
    if not cells:
        raise BackupError("Nichts zu sichern.")
    for a, v in cells.items():
        if not (isinstance(a, int) and 0 <= a <= 0xFFFF and isinstance(v, int) and 0 <= v <= 0xFF):
            raise BackupError("Ungültiger Wert für das Backup: %r=%r" % (a, v))
    os.makedirs(folder, exist_ok=True)
    now = datetime.datetime.now()
    doc = {
        "format": FORMAT, "version": VERSION,
        "model": _clean(model), "serial": _clean(serial), "reason": _clean(reason), "target": _clean(target),
        "created": now.isoformat(timespec="seconds"),
        "cells": {str(a): cells[a] for a in sorted(cells)},
    }
    stamp = now.strftime("%Y%m%d-%H%M%S-%f")
    for n in range(100):
        path = os.path.join(folder, "inkreset-backup-%s%s.json" % (stamp, "" if n == 0 else "-%d" % n))
        try:
            with open(path, "x", encoding="utf-8") as fh:
                json.dump(doc, fh, indent=2, ensure_ascii=False)
                fh.write("\n")
            return path
        except FileExistsError:
            continue
    raise BackupError("Kein freier Dateiname für das Backup in %s." % folder)


def _no_duplicates(pairs):
    seen = {}
    for k, v in pairs:
        if k in seen:
            raise BackupError("Der Eintrag „%s“ steht mehrfach in der Datei." % k)
        seen[k] = v
    return seen


def load(path: str, allowed: Iterable[int]) -> Backup:
    """Liest ein Backup und prüft es streng. ``allowed`` sind die Adressen, die zurückgeschrieben werden dürfen."""
    allowed = set(allowed)
    try:
        size = os.path.getsize(path)
    except OSError as exc:
        raise BackupError("Backup nicht lesbar: %s" % exc) from exc
    if size > MAX_SIZE:
        raise BackupError("Die Datei ist zu groß für ein Backup.")
    with open(path, "rb") as fh:
        raw = fh.read()
    try:
        text = raw.decode("utf-8-sig")
    except UnicodeDecodeError as exc:
        raise BackupError("Die Datei ist kein Text in UTF-8.") from exc
    b = _load_json(text) if text.lstrip().startswith("{") else _load_text(text)
    b.path = path
    if not b.cells:
        raise BackupError("Das Backup enthält keine Werte.")
    if not b.model or not b.serial:
        raise BackupError("Im Backup fehlen Modell oder Seriennummer.")
    foreign = sorted(a for a in b.cells if a not in allowed)
    if foreign:
        raise BackupError("Das Backup enthält Adressen, die dieses Modell beim Reset nicht nutzt: %s"
                          % ", ".join(map(str, foreign[:10])))
    return b


def _load_json(text: str) -> Backup:
    try:
        doc = json.loads(text, object_pairs_hook=_no_duplicates)
    except ValueError as exc:
        if isinstance(exc, BackupError):
            raise
        raise BackupError("Die Datei ist kein gültiges JSON: %s" % exc) from exc
    if not isinstance(doc, dict) or doc.get("format") != FORMAT:
        raise BackupError("Die Datei ist kein InkReset-Backup.")
    if doc.get("version") != VERSION:
        raise BackupError("Unbekannte Backup-Version %r." % doc.get("version"))
    cells_in = doc.get("cells")
    if not isinstance(cells_in, dict):
        raise BackupError("Im Backup fehlen die Werte.")
    cells = {}
    for k, v in cells_in.items():
        if not re.fullmatch(r"\d{1,5}", k) or type(v) is not int or not 0 <= v <= 255 or int(k) > 0xFFFF:
            raise BackupError("Ungültiger Eintrag im Backup: %r=%r" % (k, v))
        if int(k) in cells:
            raise BackupError("Die Adresse %s steht mehrfach im Backup." % int(k))
        cells[int(k)] = v
    for key in ("model", "serial", "created", "reason", "target"):
        if key in doc and not isinstance(doc[key], str):
            raise BackupError("Ungültiges Feld „%s“ im Backup." % key)
    return Backup(model=_clean(doc.get("model")), serial=_clean(doc.get("serial")), cells=cells,
                  created=_clean(doc.get("created")), reason=_clean(doc.get("reason")), target=_clean(doc.get("target")))


_HEADERS = {"Modell": "model", "Seriennummer": "serial", "Zeit": "created", "Anlass": "reason", "Drucker": "target"}


def _load_text(text: str) -> Backup:
    """Textformat der Windows-App: Kopfzeilen ``# Schlüssel: Wert``, danach ``Adresse=Wert``."""
    head: Dict[str, str] = {}
    cells: Dict[int, int] = {}
    for n, line in enumerate(text.splitlines(), start=1):
        t = line.strip()
        if not t:
            continue
        if t.startswith("#"):
            m = re.match(r"#\s*([^:]+):\s?(.*)$", t)
            if m and m.group(1).strip() in _HEADERS:
                key = _HEADERS[m.group(1).strip()]
                if key in head:
                    raise BackupError("Die Kopfzeile „%s“ steht mehrfach in der Datei." % m.group(1).strip())
                head[key] = _clean(m.group(2))
            continue
        m = re.fullmatch(r"(\d{1,5})\s*=\s*(\d{1,3})", t)
        if not m or int(m.group(1)) > 0xFFFF or int(m.group(2)) > 255:
            raise BackupError("Zeile %d ist ungültig: %s" % (n, _clean(t, 60)))
        a = int(m.group(1))
        if a in cells:
            raise BackupError("Die Adresse %d steht mehrfach im Backup." % a)
        cells[a] = int(m.group(2))
    return Backup(model=head.get("model", ""), serial=head.get("serial", ""), cells=cells,
                  created=head.get("created", ""), reason=head.get("reason", ""), target=head.get("target", ""))
