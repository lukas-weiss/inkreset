"""Verlauf echter Aktionen in SQLite, dieselbe Datenbank wie die Windows-App (``Dokumente/InkReset/verlauf.db``).

Jeder Eintrag ist eine eigene Transaktion: ganz gespeichert oder gar nicht. SQLite sperrt beim Schreiben, damit
App und Wrapper sich nicht in die Quere kommen. Das Schema muss mit ``src/History.cs`` übereinstimmen (Test).
"""
from __future__ import annotations

import datetime
import os
import sqlite3
from typing import List, Optional

FILE_NAME = "verlauf.db"
SCHEMA_VERSION = 1
RESULTS = ("bestätigt", "unklar", "fehlgeschlagen", "erledigt")
MAX_FIELD = 500

SCHEMA = (
    "CREATE TABLE IF NOT EXISTS verlauf ("
    " id INTEGER PRIMARY KEY,"
    " zeit TEXT NOT NULL,"
    " aktion TEXT NOT NULL,"
    " ergebnis TEXT NOT NULL CHECK (ergebnis IN ('bestätigt', 'unklar', 'fehlgeschlagen', 'erledigt')),"
    " drucker TEXT NOT NULL DEFAULT '',"
    " adresse TEXT NOT NULL DEFAULT '',"
    " seriennummer TEXT NOT NULL DEFAULT '',"
    " details TEXT NOT NULL DEFAULT '',"
    " programm TEXT NOT NULL DEFAULT ''"
    ")"
)


def path_in(folder: str) -> str:
    return os.path.join(folder, FILE_NAME)


def _clean(text: Optional[object]) -> str:
    s = "" if text is None else str(text)
    return "".join(c if c.isprintable() else " " for c in s).strip()[:MAX_FIELD]


def _prepare(db: sqlite3.Connection) -> None:
    db.execute("PRAGMA journal_mode = DELETE")    # kein WAL: Dokumente kann synchronisiert werden
    db.execute("PRAGMA synchronous = FULL")
    version = db.execute("PRAGMA user_version").fetchone()[0]
    if version > SCHEMA_VERSION:
        raise sqlite3.DatabaseError("Der Verlauf stammt von einer neueren InkReset-Version und wird nicht verändert.")
    db.execute(SCHEMA)
    if version < SCHEMA_VERSION:
        db.execute("PRAGMA user_version = %d" % SCHEMA_VERSION)


def add(folder: str, action: str, result: str, device, address, serial, details) -> str:
    os.makedirs(folder, exist_ok=True)
    path = path_in(folder)
    db = sqlite3.connect(path, timeout=5.0, isolation_level=None)
    try:
        _prepare(db)
        db.execute("BEGIN IMMEDIATE")
        try:
            db.execute(
                "INSERT INTO verlauf (zeit, aktion, ergebnis, drucker, adresse, seriennummer, details, programm)"
                " VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
                (datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S"), _clean(action), _clean(result),
                 _clean(device), _clean(address), _clean(serial), _clean(details), "inkreset-epc"))
            db.execute("COMMIT")
        except BaseException:
            db.execute("ROLLBACK")
            raise
    finally:
        db.close()
    return path


def try_add(folder: str, *args) -> Optional[str]:
    """Wie add, wirft aber nie: ein Fehler beim Verlauf darf keine Aktion stören. Gibt die Fehlermeldung zurück."""
    try:
        add(folder, *args)
        return None
    except (OSError, sqlite3.Error) as exc:
        return str(exc)


def load(folder: str, limit: int = 1000) -> List[dict]:
    """Neueste zuerst; fehlt die Datenbank, ist der Verlauf leer (es wird nichts angelegt)."""
    path = path_in(folder)
    if not os.path.exists(path):
        return []
    uri = "file:%s?mode=ro" % path.replace("?", "%3f").replace("#", "%23")
    db = sqlite3.connect(uri, uri=True, timeout=5.0)
    try:
        db.row_factory = sqlite3.Row
        if not db.execute("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'verlauf'").fetchone():
            return []
        return [dict(r) for r in db.execute("SELECT * FROM verlauf ORDER BY id DESC LIMIT ?", (limit,))]
    finally:
        db.close()
