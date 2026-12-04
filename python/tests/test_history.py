"""Verlauf in SQLite: gleiches Schema wie die Windows-App, ganze Einträge, keine Steuerzeichen, kein SQL aus Werten."""
import os
import re
import sqlite3

from inkreset_epc import history

CS = os.path.join(os.path.dirname(__file__), "..", "..", "src", "History.cs")


def test_schema_gleich_wie_in_der_app():
    src = open(CS, encoding="utf-8").read()
    block = src[src.index("// SCHEMA-BEGIN"):src.index("// SCHEMA-END")]
    cs_schema = "".join(re.findall(r'"((?:[^"\\]|\\.)*)"', block))
    assert cs_schema == history.SCHEMA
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
