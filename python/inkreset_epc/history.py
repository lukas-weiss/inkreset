"""Verlauf echter Aktionen in SQLite, im selben Format wie die Windows-App (``verlauf.db``).

Die App legt ihn im Ordner ``InkReset-Daten`` neben InkReset.exe ab (sonst ``Dokumente/InkReset``). Für einen
gemeinsamen Verlauf dem Kommandozeilen-Werkzeug diesen Ordner mit ``--history-dir`` geben.

Jeder Eintrag ist eine eigene Transaktion: ganz gespeichert oder gar nicht. SQLite sperrt beim Schreiben, damit
App und Wrapper sich nicht in die Quere kommen. Das Schema muss mit ``src/InkReset.Core/History.cs`` übereinstimmen (Test).
"""
from __future__ import annotations

import datetime
import os
import sqlite3
from typing import List, Optional

FILE_NAME = "verlauf.db"
SCHEMA_VERSION = 2
RESULTS = ("bestätigt", "unklar", "fehlgeschlagen", "erledigt")
MAX_FIELD = 500
MAX_LONG_FIELD = 8000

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
    " programm TEXT NOT NULL DEFAULT '',"
    " antwort TEXT NOT NULL DEFAULT '',"
    " vorher TEXT NOT NULL DEFAULT '',"
    " nachher TEXT NOT NULL DEFAULT '',"
    " nachgetragen INTEGER NOT NULL DEFAULT 0 CHECK (nachgetragen IN (0, 1)),"
    " eingetragen TEXT NOT NULL DEFAULT ''"
    ")"
)

#: Spalten, die Version 2 zu einer Datenbank aus Version 1 hinzufügt
UPGRADES = (
    ("antwort", "TEXT NOT NULL DEFAULT ''"),
    ("vorher", "TEXT NOT NULL DEFAULT ''"),
    ("nachher", "TEXT NOT NULL DEFAULT ''"),
    ("nachgetragen", "INTEGER NOT NULL DEFAULT 0 CHECK (nachgetragen IN (0, 1))"),
    ("eingetragen", "TEXT NOT NULL DEFAULT ''"),
)


def path_in(folder: str) -> str:
    return os.path.join(folder, FILE_NAME)


def _clean(text: Optional[object]) -> str:
    s = "" if text is None else str(text)
    return "".join(c if c.isprintable() else " " for c in s).strip()[:MAX_FIELD]


def _long(text: Optional[object]) -> str:
    """Mehrzeilig erlaubt (Zustand, Antwort), sonst keine Steuerzeichen."""
    s = ("" if text is None else str(text)).replace("\r\n", "\n")
    return "".join(c if c == "\n" or c.isprintable() else " " for c in s).strip()[:MAX_LONG_FIELD]


def _columns(db: sqlite3.Connection) -> set:
    return {row[1] for row in db.execute("PRAGMA table_info(verlauf)")}


def _prepare(db: sqlite3.Connection) -> None:
    """Legt die Tabelle an oder erweitert eine ältere; läuft innerhalb der Schreib-Transaktion."""
    version = db.execute("PRAGMA user_version").fetchone()[0]
    if version > SCHEMA_VERSION:
        raise sqlite3.DatabaseError("Der Verlauf stammt von einer neueren InkReset-Version und wird nicht verändert.")
    db.execute(SCHEMA)
    have = _columns(db)
    for name, definition in UPGRADES:
        if name not in have:
            db.execute("ALTER TABLE verlauf ADD COLUMN %s %s" % (name, definition))
    db.execute("UPDATE verlauf SET eingetragen = zeit WHERE eingetragen = ''")
    if version < SCHEMA_VERSION:
        db.execute("PRAGMA user_version = %d" % SCHEMA_VERSION)


def add(folder: str, action: str, result: str, device, address, serial, details, answer=None, before=None,
        after=None, backfilled: bool = False, time: Optional[str] = None) -> str:
    """Einen Eintrag schreiben. ``backfilled=True`` markiert einen später von Hand nachgetragenen Eintrag;
    ``time`` ist dann die (ungefähre) Zeit der Aktion, ``eingetragen`` immer der Zeitpunkt des Schreibens."""
    os.makedirs(folder, exist_ok=True)
    path = path_in(folder)
    now = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
    db = sqlite3.connect(path, timeout=5.0, isolation_level=None)
    try:
        db.execute("PRAGMA journal_mode = DELETE")    # kein WAL: der Ordner kann synchronisiert werden
        db.execute("PRAGMA synchronous = FULL")
        db.execute("BEGIN IMMEDIATE")
        try:
            _prepare(db)
            db.execute(
                "INSERT INTO verlauf (zeit, aktion, ergebnis, drucker, adresse, seriennummer, details, programm,"
                " antwort, vorher, nachher, nachgetragen, eingetragen) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                (_clean(time) if time else now, _clean(action), _clean(result), _clean(device), _clean(address),
                 _clean(serial), _clean(details), "inkreset-epc", _long(answer), _long(before), _long(after),
                 1 if backfilled else 0, now))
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
    uri = "file:%s?mode=ro" % path.replace("%", "%25").replace("?", "%3f").replace("#", "%23")
    db = sqlite3.connect(uri, uri=True, timeout=5.0)
    try:
        db.row_factory = sqlite3.Row
        if not db.execute("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'verlauf'").fetchone():
            return []
        if db.execute("PRAGMA user_version").fetchone()[0] > SCHEMA_VERSION:
            raise sqlite3.DatabaseError("Der Verlauf stammt von einer neueren InkReset-Version.")
        rows = [dict(r) for r in db.execute("SELECT * FROM verlauf ORDER BY zeit DESC, id DESC LIMIT ?", (limit,))]
        for r in rows:            # Version 1 hat die neuen Spalten noch nicht
            for name, _ in UPGRADES:
                r.setdefault(name, 0 if name == "nachgetragen" else "")
            r["eingetragen"] = r["eingetragen"] or r["zeit"]
        return rows
    finally:
        db.close()
