"""USB-Brücke: JSON-Zeilen rein, JSON-Zeilen raus, gegen den D4-Mock von epson-usb."""
import hashlib
import io
import json

from conftest import SERIAL, et4800_config

from inkreset_epc import _lib, bridge
from inkreset_epc.printer import HR_DEVICE_DESCR


def talk(requests, **cfg):
    config = et4800_config(**cfg)
    inp = io.StringIO("".join(r if isinstance(r, str) else json.dumps(r) + "\n" for r in requests))
    out = io.StringIO()
    code = bridge.serve(device="mock", usb_options={"config": config}, inp=inp, out=out)
    lines = [json.loads(l) for l in out.getvalue().splitlines()]
    return code, lines, config


def ctrl(cmd, payload):
    data = cmd.encode() + len(payload).to_bytes(2, "little") + bytes(payload)
    return _lib.CTRL_OID + "." + ".".join(str(b) for b in data)


def test_start_meldet_geraet():
    code, lines, _ = talk([])
    assert code == 0 and lines[0] == {"ready": True, "device": "EPSON ET-4800 Series", "backend": "mock"}


def test_status_und_geraetename():
    code, lines, _ = talk([{"id": 1, "oid": HR_DEVICE_DESCR}, {"id": 2, "oid": ctrl("st", [1])}])
    assert bytes.fromhex(lines[1]["hex"]) == b"EPSON ET-4800 Series"
    assert lines[2]["id"] == 2 and SERIAL.encode() in bytes.fromhex(lines[2]["hex"])


def test_eeprom_lesen_schreiben_ueber_usb():
    write = ctrl("||", [74, 54, 66, 189, 33, 48, 0, 7] + [c + 1 for c in b"Maribaya"])
    read = ctrl("||", [74, 54, 65, 190, 160, 48, 0])
    _, lines, config = talk([{"id": 1, "oid": write}, {"id": 2, "oid": read}])
    assert b":OK;" in bytes.fromhex(lines[1]["hex"])
    assert b"EE:003007;" in bytes.fromhex(lines[2]["hex"]) and config.eeprom[48] == 7


def test_temporaerer_reset_genau_einmal():
    payload = list(b"\x01\x00" + hashlib.sha1(SERIAL.encode()).digest())
    _, lines, _ = talk([{"id": 9, "oid": ctrl("rw", payload)}])
    assert b"rw:01:OK;" in bytes.fromhex(lines[1]["hex"])


def test_fremde_oids_und_kaputte_anfragen():
    _, lines, config = talk(["kein json\n", {"id": 1, "oid": "1.3.6.1.2.1.1.5.0"}, {"id": 2, "oid": "1.2; rm -rf"},
                             {"id": 3}, "x" * 9000 + "\n", "\n", {"id": 4, "oid": ctrl("vi", [0])}])
    assert lines[1]["error"].startswith("ungültige Anfrage")
    assert lines[2] == {"id": 1, "missing": True}            # Standard-MIB gibt es über USB nicht
    assert "ungültige" in lines[3]["error"] and "ungültige" in lines[4]["error"]
    assert lines[5]["error"] == "Anfrage zu lang"
    assert lines[6]["id"] == 4 and b"vi:00:" in bytes.fromhex(lines[6]["hex"])
    assert not config.eeprom_locked


def test_gesperrt_antwortet_na():
    read = ctrl("||", [74, 54, 65, 190, 160, 48, 0])
    _, lines, _ = talk([{"id": 1, "oid": read}], eeprom_locked=True)
    assert b":NA;" in bytes.fromhex(lines[1]["hex"])


def test_kein_drucker():
    code, lines, _ = talk([{"id": 1, "oid": HR_DEVICE_DESCR}], silent=True)
    assert code == 1 and lines[0]["ready"] is False and lines[0]["error"]
