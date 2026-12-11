"""USB-Host der Windows-App: genau so gestartet wie aus InkReset.exe (python -I -c Lader, Library über stdin).

Prüft, dass epson-usb aus dem Speicher läuft, nichts auf die Platte schreibt und die Leitung sauber antwortet.
"""
import json
import os
import re
import subprocess
import sys

import epson_usb

ROOT = os.path.join(os.path.dirname(__file__), "..", "..")
USB = os.path.join(ROOT, "usb")
CS = os.path.join(ROOT, "src", "InkReset.Core", "UsbPython.cs")
CTRL = "1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1"
# epson-usb aus der Umgebung (requirements.txt); dieselbe Version bettet der Build der GUI ein (usb/requirements.txt)
LIB = os.path.dirname(os.path.dirname(epson_usb.__file__))


def loader():
    src = open(CS, encoding="utf-8").read()
    block = src[src.index("// LOADER-BEGIN"):src.index("// LOADER-END")]
    code = "".join(re.findall(r'"((?:[^"\\]|\\.)*)"', block))
    assert '"' not in code
    return code


def bundle(device):
    modules, packages = {}, []
    for dirpath, _, files in os.walk(os.path.join(LIB, "epson_usb")):
        if "__pycache__" in dirpath:
            continue
        for f in files:
            if not f.endswith(".py"):
                continue
            rel = os.path.relpath(os.path.join(dirpath, f), LIB)[:-3].replace(os.sep, ".")
            if rel.endswith(".__init__"):
                rel = rel[: -len(".__init__")]
                packages.append(rel)
            modules[rel] = open(os.path.join(dirpath, f), encoding="utf-8").read()
    host = open(os.path.join(USB, "host.py"), encoding="utf-8").read()
    return {"host": host, "modules": modules, "packages": packages, "device": device}


def talk(tmp_path, lines, device="mock"):
    feed = json.dumps(bundle(device), ensure_ascii=True) + "\n" + "".join(
        l if isinstance(l, str) else json.dumps(l) + "\n" for l in lines)
    env = {"PATH": os.environ.get("PATH", "")}
    proc = subprocess.run([sys.executable, "-I", "-u", "-c", loader()], input=feed.encode(), capture_output=True,
                          cwd=str(tmp_path), env=env, timeout=120)
    return proc.returncode, [json.loads(l) for l in proc.stdout.decode().splitlines()], proc.stderr.decode()


def ctrl(cmd, payload):
    data = cmd.encode() + len(payload).to_bytes(2, "little") + bytes(payload)
    return CTRL + "." + ".".join(str(b) for b in data)


def test_mock_lesen_schreiben_reset_ohne_dateien(tmp_path):
    write = ctrl("||", [74, 54, 66, 189, 33, 48, 0, 7] + [c + 1 for c in b"Maribaya"])
    read = ctrl("||", [74, 54, 65, 190, 160, 48, 0])
    code, out, err = talk(tmp_path, [
        {"id": 1, "oid": "1.3.6.1.2.1.25.3.2.1.3.1"},
        {"id": 2, "oid": ctrl("st", [1])},
        {"id": 3, "oid": write},
        {"id": 4, "oid": read},
        {"id": 5, "oid": "1.3.6.1.2.1.1.5.0"},
    ])
    assert code == 0, err
    assert out[0]["ready"] is True and out[0]["backend"] == "mock"
    assert bytes.fromhex(out[1]["hex"]).decode().upper().startswith("EPSON")
    assert b"MOCKSERIAL" in bytes.fromhex(out[2]["hex"])
    assert b":OK;" in bytes.fromhex(out[3]["hex"])
    assert b"EE:003007;" in bytes.fromhex(out[4]["hex"])
    assert out[5] == {"id": 5, "missing": True}
    assert os.listdir(tmp_path) == []                       # kein __pycache__, keine Datei, nichts


def test_kaputte_anfragen(tmp_path):
    code, out, err = talk(tmp_path, ["kein json\n", {"id": 1, "oid": "1.2; rm -rf"}, {"id": 2},
                                     "x" * 9000 + "\n", {"id": 3, "oid": CTRL + ".1.2"}])
    assert code == 0, err
    assert out[1]["error"].startswith("ungültige Anfrage") and out[2]["error"].startswith("ungültige Anfrage")
    assert out[3]["error"].startswith("ungültige Anfrage") and out[4]["error"] == "Anfrage zu lang"
    assert out[5]["id"] == 3 and "ungültiger Befehl" in out[5]["error"]


def test_ohne_drucker_klare_meldung(tmp_path):
    code, out, _ = talk(tmp_path, [], device=None)
    assert code == 1 and out[0]["ready"] is False and out[0]["error"]
    assert os.listdir(tmp_path) == []


def test_gleiche_version_wie_die_gui():
    """GUI (usb/requirements.txt), pyproject.toml, Lock-Datei und installierte Library nennen dieselbe Version."""
    def pin(path):
        found = re.findall(r"^epson-usb==([0-9A-Za-z.]+)", open(path, encoding="utf-8").read(), re.M)
        assert len(found) == 1, path
        return found[0]
    gui = pin(os.path.join(USB, "requirements.txt"))
    assert pin(os.path.join(ROOT, "python", "requirements.txt")) == gui
    pyproject = open(os.path.join(ROOT, "python", "pyproject.toml"), encoding="utf-8").read()
    assert '"epson-usb==%s"' % gui in pyproject
    from importlib.metadata import version
    assert version("epson-usb") == gui
