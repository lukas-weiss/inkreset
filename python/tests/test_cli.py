"""Kommandozeile gegen den Fake-Drucker."""
import json
import os

import pytest
from conftest import SERIAL, NetFake, et4800_config
from epson_usb.backends.mock import MockPrinter

from inkreset_epc import cli
from inkreset_epc.printer import Printer


@pytest.fixture(autouse=True)
def history_dir(tmp_path_factory):
    run.history_dir = str(tmp_path_factory.mktemp("verlauf"))
    return run.history_dir


@pytest.fixture
def env(monkeypatch):
    state = {"fake": NetFake(MockPrinter(et4800_config()))}

    def open_fake(args):
        if args.host is None and not args.usb:
            raise cli.InkResetError("Bitte --host <IP> oder --usb angeben.")
        return Printer(state["fake"], "network", args.host or "usb").connect()

    monkeypatch.setattr(cli, "open_printer", open_fake)
    return state


def run(capsys, *argv, typed=None):
    answers = iter([typed] if typed is not None else [])

    def inp():
        try:
            return next(answers)
        except StopIteration:
            raise EOFError

    argv = list(argv)
    if argv and argv[0] != "models" and "--history-dir" not in argv:
        argv = ["--history-dir", run.history_dir] + argv
    code = cli.run(argv, inp=inp)
    out, err = capsys.readouterr()
    return code, out, err


def test_ohne_befehl_hilfe(capsys):
    code, out, _ = run(capsys)
    assert code == 2 and "temp-reset" in out


def test_modelle(capsys):
    code, out, _ = run(capsys, "models")
    assert code == 0 and "ET-4800" in out.split()


def test_ohne_ziel(env, capsys):
    code, _, err = run(capsys, "status")
    assert code == 1 and "--host" in err


def test_status_und_json(env, capsys):
    code, out, _ = run(capsys, "--host", "fake", "status")
    assert code == 0 and "Tintenkissen 1: voll, bisher 0 temporäre Resets" in out
    code, out, _ = run(capsys, "--host", "fake", "--json", "info")
    data = json.loads(out)
    assert data["info"]["status"]["serial"] == SERIAL and data["model"] == "ET-4800"


def test_temp_reset_probelauf(env, capsys):
    code, out, _ = run(capsys, "--host", "fake", "temp-reset")
    assert code == 0 and "PROBELAUF" in out and not env["fake"].sent("rw")


def test_temp_reset_falsche_eingabe_bricht_ab(env, capsys):
    code, out, _ = run(capsys, "--host", "fake", "temp-reset", "--execute", typed="X8GT01180")
    assert code == 130 and not env["fake"].sent("rw")


def test_temp_reset_ohne_eingabe_bricht_ab(env, capsys):
    code, _, _ = run(capsys, "--host", "fake", "temp-reset", "--execute")
    assert code == 130 and not env["fake"].sent("rw")


def test_temp_reset_mit_eingetippter_seriennummer(env, capsys):
    code, out, _ = run(capsys, "--host", "fake", "temp-reset", "--execute", typed=SERIAL)
    assert code == 0 and "bestätigt" in out and len(env["fake"].sent("rw")) == 1


def test_yes_nur_mit_serial(env, capsys):
    code, _, err = run(capsys, "--host", "fake", "temp-reset", "--execute", "--yes")
    assert code == 1 and "--serial" in err and not env["fake"].sent("rw")


def test_serial_passt_nicht(env, capsys):
    code, _, _ = run(capsys, "--host", "fake", "temp-reset", "--execute", "--yes", "--serial", "ANDERES")
    assert code == 5 and not env["fake"].sent("rw")


def test_temp_reset_unklar_exit_4(env, capsys):
    env["fake"].timeout_on.add("rw")
    code, out, _ = run(capsys, "--host", "fake", "--json", "temp-reset", "--execute", "--yes", "--serial", SERIAL)
    assert code == 4 and json.loads(out)["error_type"] == "UnclearResultError"


def test_reset_probelauf_und_ausfuehren(env, capsys, tmp_path):
    code, out, _ = run(capsys, "--host", "fake", "reset", "--dir", str(tmp_path))
    assert code == 0 and "PROBELAUF" in out and not os.listdir(tmp_path)
    code, out, _ = run(capsys, "--host", "fake", "reset", "--dir", str(tmp_path), "--execute", typed=SERIAL)
    assert code == 0 and "main_waste 0.00 %" in out and len(os.listdir(tmp_path)) == 1
    backup_file = os.path.join(tmp_path, os.listdir(tmp_path)[0])
    code, out, _ = run(capsys, "--host", "fake", "restore", backup_file, "--dir", str(tmp_path))
    assert code == 0 and "PROBELAUF" in out
    code, out, _ = run(capsys, "--host", "fake", "restore", backup_file, "--dir", str(tmp_path),
                       "--execute", "--yes", "--serial", SERIAL)
    assert code == 0 and "Wiederhergestellt" in out


def test_gesperrt_exit_3(env, capsys, tmp_path):
    env["fake"] = NetFake(MockPrinter(et4800_config(eeprom_locked=True)))
    code, _, err = run(capsys, "--host", "fake", "levels")
    assert code == 3 and "sperrt" in err
    code, _, _ = run(capsys, "--host", "fake", "reset", "--dir", str(tmp_path), "--execute", "--yes", "--serial", SERIAL)
    assert code == 3 and not os.listdir(tmp_path)


def test_backup_befehl(env, capsys, tmp_path):
    code, out, _ = run(capsys, "--host", "fake", "--json", "backup", "--dir", str(tmp_path))
    assert code == 0 and os.path.exists(json.loads(out)["backup"])


def test_ungueltige_ip_ohne_netz(capsys):
    code, _, err = run(capsys, "--host", "1.2.3", "status")
    assert code == 1 and "vollständige IP-Adresse" in err


def test_usb_mock_ueber_kommandozeile(capsys, monkeypatch):
    """Ganzer Weg über USB ohne Fake-Ersatz: --device mock nutzt den Testdrucker aus epson-usb."""
    code, out, _ = run(capsys, "--device", "mock", "--model", "ET-4800", "--json", "temp-reset")
    data = json.loads(out)
    assert code == 0 and data["dry_run"] is True and data["transport"] == "usb"


def test_einzahl_und_mehrzahl():
    assert cli.resets_text(1) == "1 temporärer Reset"
    assert cli.resets_text(0) == "0 temporäre Resets"
    assert cli.resets_text(2) == "2 temporäre Resets"


def test_verlauf_nur_fuer_echte_aktionen(env, capsys, history_dir, tmp_path):
    run(capsys, "--host", "fake", "temp-reset")                                  # Probelauf: kein Eintrag
    assert not os.path.exists(os.path.join(history_dir, "verlauf.txt"))
    run(capsys, "--host", "fake", "temp-reset", "--execute", typed=SERIAL)
    env["fake"].timeout_on.add("rw")
    run(capsys, "--host", "fake", "temp-reset", "--execute", "--yes", "--serial", SERIAL)
    lines = open(os.path.join(history_dir, "verlauf.txt"), encoding="utf-8").read().splitlines()
    assert lines[0].startswith("#") and len(lines) == 3
    assert [l.split("\t")[2] for l in lines[1:]] == ["bestätigt", "unklar"]
    assert all(len(l.split("\t")) == 7 for l in lines[1:]) and SERIAL in lines[1]
