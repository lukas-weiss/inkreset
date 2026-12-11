"""Verlauf in SQLite: gleiches Schema wie die Windows-App, ganze Einträge, keine Steuerzeichen, kein SQL aus Werten."""
import os
import re
import sqlite3

from inkreset_epc import history

CS = os.path.join(os.path.dirname(__file__), "..", "..", "src", "InkReset.Core", "History.cs")


def test_schema_gleich_wie_in_der_app():
    src = open(CS, encoding="utf-8").read()
    block = src[src.index("// SCHEMA-BEGIN"):src.index("// SCHEMA-END")]
    cs_schema = "".join(re.findall(r'"((?:[^"\\]|\\.)*)"', block))
    assert cs_schema.startswith(history.SCHEMA)
    upgrades = re.findall(r'new\[\] \{ "(\w+)", "([^"]*)" \}', block)
    assert tuple(upgrades) == history.UPGRADES
    assert "SchemaVersion = %d;" % history.SCHEMA_VERSION in src


def test_eintraege_und_reihenfolge(tmp_path):
    d = str(tmp_path)
    assert history.load(d) == [] and not os.listdir(d)
    history.add(d, "Temporärer Reset", "bestätigt", "EPSON ET-4800", "USB (usbprint)", "X8GT011805", "vorher 0, danach 1")
    history.add(d, "Temporärer Reset", "fehlgeschlagen", "Gerät\nmit\tUmbruch", "1.2.3.4", "S'); DROP TABLE verlauf; --", None)
    rows = history.load(d)
    assert [r["ergebnis"] for r in rows] == ["fehlgeschlagen", "bestätigt"]
    assert rows[0]["seriennummer"] == "S'); DROP TABLE verlauf; --"
    assert "\n" not in rows[0]["drucker"] and "\t" not in rows[0]["drucker"]
    assert rows[1]["details"] == "vorher 0, danach 1" and len(history.load(d, limit=1)) == 1


def test_ungueltiges_ergebnis_und_neuere_version(tmp_path):
    d = str(tmp_path)
    assert history.try_add(d, "x", "erfunden", "", "", "", "") is not None
    assert history.load(d) == []
    db = sqlite3.connect(history.path_in(d))
    db.execute("PRAGMA user_version = 99")
    db.close()
    assert "neueren" in history.try_add(d, "x", "erledigt", "", "", "", "")


def test_fehler_wird_gemeldet_nicht_geworfen(tmp_path):
    blocker = tmp_path / "datei"
    blocker.write_text("x")
    assert history.try_add(str(blocker / "unter"), "a", "erledigt", "", "", "", "") is not None


def test_nachgetragen_und_zustand(tmp_path):
    d = str(tmp_path)
    history.add(d, "Temporärer Reset", "bestätigt", "EPSON ET-4800 Series", "192.168.178.37", "X8GT011805",
                "später ergänzt", before="Zustand: Fehler\r\nKissen 1: voll", after="Zustand: Bereit\nKissen 1: nicht voll\x07",
                backfilled=True, time="2026-12-04, vor 20:56")
    row = history.load(d)[0]
    assert row["nachgetragen"] == 1 and row["zeit"] == "2026-12-04, vor 20:56"
    assert row["eingetragen"] != row["zeit"] and row["antwort"] == ""
    assert row["vorher"] == "Zustand: Fehler\nKissen 1: voll" and row["nachher"] == "Zustand: Bereit\nKissen 1: nicht voll"


def test_alte_datenbank_wird_erweitert(tmp_path):
    d = str(tmp_path)
    db = sqlite3.connect(history.path_in(d))
    db.execute(history.SCHEMA.split(" programm")[0] + " programm TEXT NOT NULL DEFAULT '')")
    db.execute("INSERT INTO verlauf (zeit, aktion, ergebnis) VALUES ('2026-12-01 10:00:00', 'Alt', 'erledigt')")
    db.execute("PRAGMA user_version = 1")
    db.commit()
    db.close()
    assert history.load(d)[0]["eingetragen"] == "2026-12-01 10:00:00"
    history.add(d, "Neu", "erledigt", "", "", "", "")
    rows = history.load(d)
    assert [r["aktion"] for r in rows] == ["Neu", "Alt"] and rows[1]["nachgetragen"] == 0


def test_ordner_mit_sonderzeichen_und_sortierung_nach_zeit(tmp_path):
    d = str(tmp_path / "pct%41 #?ordner")
    history.add(d, "Temporärer Reset", "bestätigt", "EPSON", "1.2.3.4", "S1", "neu")
    history.add(d, "Temporärer Reset", "bestätigt", "EPSON", "1.2.3.4", "S1", "alt", backfilled=True,
                time="2000-01-01 00:00:00")
    rows = history.load(d)
    assert [r["details"] for r in rows] == ["neu", "alt"]
