import json
import os

import pytest

from inkreset_epc import backup
from inkreset_epc.errors import BackupError

ALLOWED = [28, 47, 48, 49, 50, 51]


def write(tmp_path, name, text):
    p = tmp_path / name
    p.write_text(text, encoding="utf-8")
    return str(p)


def test_speichern_und_laden(tmp_path):
    path = backup.save(str(tmp_path), "ET-4800", "TEST000001", {48: 16, 47: 0}, "Test", "192.168.178.50")
    b = backup.load(path, ALLOWED)
    assert (b.model, b.serial, b.cells, b.reason) == ("ET-4800", "TEST000001", {47: 0, 48: 16}, "Test")


def test_nie_ueberschreiben(tmp_path):
    paths = {backup.save(str(tmp_path), "ET-4800", "S", {48: i}, "x") for i in range(20)}
    assert len(paths) == 20 and len(os.listdir(tmp_path)) == 20


def test_textformat_der_windows_app(tmp_path):
    path = write(tmp_path, "a.txt", "# InkReset EEPROM-Backup\n# Anlass: vor dauerhaftem Reset\n"
                 "# Drucker: EPSON ET-4800 Series\n# Modell: ET-4800\n# Seriennummer: TEST000001\n"
                 "# Zeit: 2026-12-04T10:00:00\n48=16\n49=39\n47=0\n")
    b = backup.load(path, ALLOWED)
    assert b.model == "ET-4800" and b.serial == "TEST000001" and b.cells == {48: 16, 49: 39, 47: 0}


def test_kopfzeilen_koennen_nichts_einschleusen(tmp_path):
    path = backup.save(str(tmp_path), "ET-4800\n48=255", "X\r\n49=1", {48: 1}, "a\nb")
    b = backup.load(path, ALLOWED)
    assert b.cells == {48: 1}
    assert "\n" not in b.model and "\n" not in b.serial


@pytest.mark.parametrize("text, reason", [
    ("# Modell: ET-4800\n# Seriennummer: S\n9999=1\n", "fremde Adresse"),
    ("# Modell: ET-4800\n# Seriennummer: S\n48=256\n", "Wert zu groß"),
    ("# Modell: ET-4800\n# Seriennummer: S\n48=1\n48=2\n", "doppelte Adresse"),
    ("# Modell: ET-4800\n# Seriennummer: S\n# Seriennummer: T\n48=1\n", "doppelte Kopfzeile"),
    ("# Modell: ET-4800\n# Seriennummer: S\n48 = 1 ; rm -rf\n", "kaputte Zeile"),
    ("# Modell: ET-4800\n# Seriennummer: S\n", "keine Werte"),
    ("48=1\n", "ohne Modell und Seriennummer"),
])
def test_ungueltige_textdateien(tmp_path, text, reason):
    with pytest.raises(BackupError):
        backup.load(write(tmp_path, "b.txt", text), ALLOWED)


@pytest.mark.parametrize("doc", [
    {"format": "anderes", "version": 1, "model": "ET-4800", "serial": "S", "cells": {"48": 1}},
    {"format": "inkreset-epc-backup", "version": 2, "model": "ET-4800", "serial": "S", "cells": {"48": 1}},
    {"format": "inkreset-epc-backup", "version": 1, "model": "ET-4800", "serial": "S", "cells": {"48": "1"}},
    {"format": "inkreset-epc-backup", "version": 1, "model": "ET-4800", "serial": "S", "cells": {"48": True}},
    {"format": "inkreset-epc-backup", "version": 1, "model": "ET-4800", "serial": "S", "cells": {"-1": 1}},
    {"format": "inkreset-epc-backup", "version": 1, "model": "ET-4800", "serial": "S", "cells": {"048": 1, "48": 2}},
    {"format": "inkreset-epc-backup", "version": 1, "model": ["ET-4800"], "serial": "S", "cells": {"48": 1}},
    {"format": "inkreset-epc-backup", "version": 1, "model": "ET-4800", "serial": "S", "cells": []},
])
def test_ungueltige_json_dateien(tmp_path, doc):
    with pytest.raises(BackupError):
        backup.load(write(tmp_path, "c.json", json.dumps(doc)), ALLOWED)


def test_doppelte_json_schluessel(tmp_path):
    text = '{"format": "inkreset-epc-backup", "version": 1, "model": "ET-4800", "serial": "S", ' \
           '"cells": {"48": 1, "48": 255}}'
    with pytest.raises(BackupError):
        backup.load(write(tmp_path, "d.json", text), ALLOWED)


def test_zu_gross_und_kein_utf8(tmp_path):
    with pytest.raises(BackupError):
        backup.load(write(tmp_path, "e.txt", "#" * (backup.MAX_SIZE + 1)), ALLOWED)
    p = tmp_path / "f.txt"
    p.write_bytes(b"\xff\xfe\x00")
    with pytest.raises(BackupError):
        backup.load(str(p), ALLOWED)
    with pytest.raises(BackupError):
        backup.load(str(tmp_path / "gibtsnicht.json"), ALLOWED)


def test_ungueltige_werte_werden_nicht_gesichert(tmp_path):
    for cells in ({}, {48: 256}, {48: -1}, {70000: 1}):
        with pytest.raises(BackupError):
            backup.save(str(tmp_path), "ET-4800", "S", cells, "x")
