"""USB-Weg: Bibliothek + epson-usb mit echtem D4-Framing gegen den Mock."""
import pytest
from conftest import ET4800_EEPROM, SERIAL, et4800_config

from inkreset_epc.errors import LockedError, NoAnswerError
from inkreset_epc.printer import ACCESS_LOCKED, ACCESS_OPEN, Printer


def usb_printer(**cfg):
    config = et4800_config(**cfg)
    p = Printer.usb(device="mock", usb_options={"config": config})
    return p, config


def test_usb_erkennt_modell_ueber_geraete_id():
    p, _ = usb_printer()
    with p:
        p.connect()
        assert p.model == "ET-4800" and p.description == "EPSON ET-4800 Series"
        assert p.status().serial == SERIAL


def test_usb_dauerhafter_reset_und_zurueck(tmp_path):
    p, config = usb_printer()
    with p.connect():
        assert p.eeprom_access() == ACCESS_OPEN
        before = p.waste_levels()
        r = p.full_reset(execute=True, backup_dir=str(tmp_path))
        assert r.levels_after == {"main_waste": 0.0, "borderless_waste": 0.0, "third_waste": 0.0}
        p.restore(r.backup_file, execute=True, backup_dir=str(tmp_path))
        assert p.waste_levels() == before
        assert all(config.eeprom[a] == v for a, v in ET4800_EEPROM.items())


def test_usb_temporaerer_reset():
    p, _ = usb_printer(eeprom_locked=True)
    with p.connect():
        assert p.eeprom_access() == ACCESS_LOCKED
        with pytest.raises(LockedError):
            p.waste_levels()
        r = p.temp_reset(execute=True)
        assert r.confirmed and r.answer.startswith("rw:")


def test_usb_drucker_fehlt():
    p, _ = usb_printer(silent=True)
    with pytest.raises(NoAnswerError):
        p.connect()
