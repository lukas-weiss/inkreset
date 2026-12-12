"""Die Fassade über den Netzwerkweg gegen den Fake-Drucker."""
import hashlib
import json
import os

import pytest
from conftest import ET4800_EEPROM, SERIAL, NetFake, et4800_config
from epson_usb.backends.mock import MockPrinter

from inkreset_epc import backup
from inkreset_epc.errors import (BackupError, DeviceMismatchError, InkResetError, LockedError, NoAnswerError,
                                 PartialWriteError, UnclearResultError, UnknownModelError)
from inkreset_epc.printer import ACCESS_LOCKED, ACCESS_OPEN, Printer, normalize_model, validate_host

RESET_VALUES = {48: 0, 49: 0, 47: 0, 52: 0, 53: 0, 54: 94, 50: 0, 51: 0, 55: 94, 28: 0, 252: 0, 253: 0, 254: 0, 255: 94}


# ---------------------------------------------------------------- Modell und Verbindung

def test_modell_wird_erkannt(printer):
    assert printer.model == "ET-4800"
    assert printer.description == "EPSON ET-4800 Series"


@pytest.mark.parametrize("raw, norm", [("EPSON ET-4800 Series", "ET-4800"), ("ET-4800", "ET-4800"),
                                       (" epson et-4800 series ", "et-4800"), ("EPSON ET-4800 Series Extra", "ET-4800 Series Extra")])
def test_modellname_normalisiert(raw, norm):
    assert normalize_model(raw) == norm


def test_unbekanntes_modell_nur_temporaerer_reset(mock):
    f = NetFake(mock, description=b"EPSON Phantasie 9000 Series")
    p = Printer(f, "network", "fake").connect()
    assert p.model is None
    assert p.temp_reset(execute=True).confirmed
    with pytest.raises(UnknownModelError):
        p.full_reset()
    with pytest.raises(UnknownModelError):
        Printer(f, "network", "fake", model="Phantasie 9000")


def test_drucker_antwortet_nicht(mock):
    f = NetFake(mock)
    f.silent = True
    with pytest.raises(NoAnswerError):
        Printer(f, "network", "fake").connect()


@pytest.mark.parametrize("host", ["192.168.178", "999.1.1.1", "255.255.255.255", "0.0.0.0", "239.1.2.3",
                                  "1.2.3.4.5", "", "bad host", "-x.de", "a" * 300,
                                  "192.168.178.045", "010.0.0.1"])
def test_ungueltige_adressen(host):
    with pytest.raises(InkResetError):
        validate_host(host)


@pytest.mark.parametrize("host", ["192.168.178.50", "drucker.fritz.box", "EPSON123456", "fe80::1"])
def test_gueltige_adressen(host):
    assert validate_host(host)


def test_modelldaten_wie_in_der_csharp_app(printer):
    """Die Windows-App hat die ET-4800-Daten von Hand übernommen. Beide Quellen müssen gleich sein."""
    parm = printer.parm
    assert parm["read_key"] == [74, 54] and parm["write_key"] == b"Maribaya"
    assert parm["main_waste"] == {"oids": [48, 49, 47], "divider": 63.46}
    assert parm["borderless_waste"] == {"oids": [50, 51, 47], "divider": 34.16}
    assert parm["third_waste"] == {"oids": [252, 253, 254], "divider": 13.0}
    assert list(printer.reset_plan_values().items()) == list(RESET_VALUES.items())


# ---------------------------------------------------------------- Lesen

def test_status_wie_gemessen(printer):
    st = printer.status()
    assert st.serial == SERIAL and st.error == 0x10 and st.any_full
    assert [b.state_text for b in st.boxes] == ["voll", "nicht voll"]
    assert st.details.get("serial_number_info") == SERIAL   # Texte der Bibliothek hängen mit dran


def test_zaehler_gleich_wie_bibliothek(printer, fake):
    assert printer.eeprom_access() == ACCESS_OPEN
    assert printer.waste_levels() == fake.get_waste_ink_levels()
    assert printer.waste_levels()["main_waste"] == round(0x002710 / 63.46, 2)


def test_zaehler_et4800_ohne_merker_byte():
    # Werte wie am echten ET-4800 (XD13Q2) über USB gelesen: 47 und 254 stehen auf 01
    cells = {48: 0xD0, 49: 0x18, 47: 0x01, 50: 0x00, 51: 0x00, 252: 0x2C, 253: 0x01, 254: 0x01}
    f = NetFake(MockPrinter(et4800_config(eeprom={**ET4800_EEPROM, **cells})))
    p = Printer(f, "network", "fake").connect()
    levels = p.waste_levels()
    assert levels["main_waste"] == round(6352 / 63.46, 2)          # 100,1 %, nicht 1132 %
    assert levels["borderless_waste"] == 0.0
    assert levels["third_waste"] == round(300 / 13.0, 2)


def test_gesperrter_speicher(locked_printer):
    assert locked_printer.eeprom_access() == ACCESS_LOCKED
    with pytest.raises(LockedError):
        locked_printer.waste_levels()
    info = locked_printer.info()
    assert info["eeprom"] == ACCESS_LOCKED and "waste_levels" not in info
    json.dumps(info)


def test_info_ist_json(printer):
    info = printer.info()
    text = json.dumps(info, ensure_ascii=False)
    assert info["firmware"] == "AB11I5" and info["waste_levels"]["main_waste"] > 100
    assert SERIAL in text


def test_falscher_leseschluessel_gilt_als_gesperrt():
    f = NetFake(MockPrinter(et4800_config(read_key=(1, 2))))
    p = Printer(f, "network", "fake").connect()
    assert p.eeprom_access() == ACCESS_LOCKED


# ---------------------------------------------------------------- Temporärer Reset

def test_temporaerer_reset_probelauf_sendet_nichts(printer, fake):
    r = printer.temp_reset()
    assert not r.sent and not fake.sent("rw")
    assert r.payload_hex.replace(" ", "") == "0100" + hashlib.sha1(SERIAL.encode()).hexdigest()


def test_temporaerer_reset_genau_einmal_ohne_wiederholung(printer, fake):
    r = printer.temp_reset(execute=True)
    assert r.sent and r.confirmed and r.answer == "rw:01:OK;"
    assert fake.sent("rw") == [("rw", 0)]          # ein Versuch, Wiederholungen auf 0
    assert fake.retries == 2                       # danach wieder normal
    assert r.reset_count_before == 0 and r.boxes_after == ["voll", "nicht voll"]


def test_temporaerer_reset_ohne_antwort_ist_unklar(printer, fake):
    fake.timeout_on.add("rw")
    with pytest.raises(UnclearResultError):
        printer.temp_reset(execute=True)
    assert len(fake.sent("rw")) == 1 and fake.retries == 2


def test_temporaerer_reset_leere_antwort_ist_unklar(printer, fake):
    fake.answers["rw"] = b""
    with pytest.raises(UnclearResultError):
        printer.temp_reset(execute=True)


def test_temporaerer_reset_abgelehnt(printer, fake):
    fake.answers["rw"] = b"rw:00:NA;\x0c"
    with pytest.raises(InkResetError) as e:
        printer.temp_reset(execute=True)
    assert not isinstance(e.value, UnclearResultError)


def test_temporaerer_reset_falsches_geraet_sendet_nichts(printer, fake):
    with pytest.raises(DeviceMismatchError):
        printer.temp_reset(execute=True, expected_serial="ANDERES")
    assert not fake.sent("rw")


def test_temporaerer_reset_geraet_wechselt_vor_dem_senden(printer, fake):
    fake.swap_serial_after = 1
    with pytest.raises(DeviceMismatchError):
        printer.temp_reset(execute=True)
    assert not fake.sent("rw")


def test_temporaerer_reset_geht_bei_gesperrtem_speicher(locked_printer):
    assert locked_printer.temp_reset(execute=True).confirmed


# ---------------------------------------------------------------- Dauerhafter Reset

def test_dauerhafter_reset_probelauf_schreibt_nichts(printer, mock, tmp_path):
    r = printer.full_reset(backup_dir=str(tmp_path))
    assert not r.executed and not mock.eeprom_writes and not os.listdir(tmp_path)
    assert [(s.address, s.old, s.new) for s in r.steps][:2] == [(48, 0x10, 0), (49, 0x27, 0)]


def test_dauerhafter_reset_mit_backup(printer, mock, tmp_path):
    seen = []
    r = printer.full_reset(execute=True, backup_dir=str(tmp_path), progress=seen.append)
    assert r.executed and len(seen) == len(RESET_VALUES)
    for a, v in RESET_VALUES.items():
        assert mock.config.eeprom[a] == v
    assert r.levels_after == {"main_waste": 0.0, "borderless_waste": 0.0, "third_waste": 0.0}
    b = backup.load(r.backup_file, printer.backup_addresses())
    assert b.serial == SERIAL and all(b.cells[a] == ET4800_EEPROM[a] for a in RESET_VALUES)


def test_dauerhafter_reset_ohne_backup_ordner(printer, mock):
    with pytest.raises(BackupError):
        printer.full_reset(execute=True)
    assert not mock.eeprom_writes


def test_dauerhafter_reset_gesperrt(locked_printer, tmp_path):
    with pytest.raises(LockedError):
        locked_printer.full_reset(execute=True, backup_dir=str(tmp_path))
    assert not os.listdir(tmp_path)


def test_dauerhafter_reset_falscher_schreibschluessel(tmp_path):
    m = MockPrinter(et4800_config(write_key=b"Maribaya"))   # ohne +1: die Bibliothek muss scheitern
    p = Printer(NetFake(m), "network", "fake").connect()
    with pytest.raises(PartialWriteError) as e:
        p.full_reset(execute=True, backup_dir=str(tmp_path))
    assert e.value.done == 0 and os.path.exists(e.value.backup_file) and not m.eeprom_writes


def test_dauerhafter_reset_geraetewechsel_mittendrin(printer, fake, mock, tmp_path):
    fake.swap_serial_after = 5
    with pytest.raises(PartialWriteError) as e:
        printer.full_reset(execute=True, backup_dir=str(tmp_path))
    assert 0 < e.value.done < len(RESET_VALUES)
    assert len(mock.eeprom_writes) == e.value.done
    assert "restore" in str(e.value) and e.value.backup_file in str(e.value)


def test_dauerhafter_reset_drucker_verstummt_mittendrin(printer, fake, mock, tmp_path):
    original = fake.fetch_oid_values
    count = {"n": 0}

    def flaky(oid, label="unknown"):
        if label == "inkreset":
            count["n"] += 1
            if count["n"] > 3:
                raise TimeoutError()
        return original(oid, label)

    fake.fetch_oid_values = flaky
    with pytest.raises(PartialWriteError) as e:
        printer.full_reset(execute=True, backup_dir=str(tmp_path))
    assert "unklar" in str(e.value)


def test_schreiben_ohne_wirkung_wird_erkannt(printer, fake, tmp_path):
    original = fake.mock._eeprom_reply

    def ignore_writes(data):
        if len(data) > 2 and data[2] == 0x42:
            return fake.mock._block(b"||:42:OK;")
        return original(data)

    fake.mock._eeprom_reply = ignore_writes
    with pytest.raises(PartialWriteError) as e:
        printer.full_reset(execute=True, backup_dir=str(tmp_path))
    assert e.value.done == 0


# ---------------------------------------------------------------- Wiederherstellen

def test_wiederherstellen_rundreise(printer, mock, tmp_path):
    r = printer.full_reset(execute=True, backup_dir=str(tmp_path))
    data, steps, _ = printer.restore_plan(r.backup_file)
    assert steps and not printer.restore(r.backup_file).executed           # Probelauf
    assert all(mock.config.eeprom[a] == v for a, v in RESET_VALUES.items())
    res = printer.restore(r.backup_file, execute=True, backup_dir=str(tmp_path))
    assert res.executed and os.path.exists(res.backup_file)
    for a, v in ET4800_EEPROM.items():
        assert mock.config.eeprom[a] == v
    assert printer.restore_plan(r.backup_file)[1] == []                    # nichts mehr zu tun


def test_wiederherstellen_aus_windows_backup(printer, mock, tmp_path):
    path = tmp_path / "w.txt"
    path.write_text("# Modell: ET-4800\n# Seriennummer: %s\n48=1\n49=2\n" % SERIAL, encoding="utf-8")
    printer.restore(str(path), execute=True, backup_dir=str(tmp_path))
    assert mock.config.eeprom[48] == 1 and mock.config.eeprom[49] == 2


@pytest.mark.parametrize("text", [
    "# Modell: ET-4800\n# Seriennummer: ANDERES\n48=1\n",
    "# Modell: L3250\n# Seriennummer: %s\n48=1\n" % SERIAL,
    "# Modell: ET-4800\n# Seriennummer: %s\n100=1\n" % SERIAL,
])
def test_wiederherstellen_unpassend(printer, mock, tmp_path, text):
    path = tmp_path / "x.txt"
    path.write_text(text, encoding="utf-8")
    with pytest.raises(BackupError):
        printer.restore(str(path), execute=True, backup_dir=str(tmp_path))
    assert not mock.eeprom_writes


def test_wiederherstellen_bricht_ab_wenn_speicher_sich_aendert(printer, mock, tmp_path):
    path = tmp_path / "y.txt"
    path.write_text("# Modell: ET-4800\n# Seriennummer: %s\n48=1\n" % SERIAL, encoding="utf-8")
    original = printer.restore_plan

    def plan_then_print(p):
        result = original(p)
        mock.config.eeprom[48] = 99      # Drucker druckt zwischen Prüfung und Schreiben
        return result

    printer.restore_plan = plan_then_print
    with pytest.raises(InkResetError):
        printer.restore(str(path), execute=True, backup_dir=str(tmp_path))
    assert not mock.eeprom_writes
