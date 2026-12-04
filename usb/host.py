"""USB für InkReset: läuft im installierten Python, die Library epson-usb kommt aus InkReset.exe.

InkReset startet ``python -I -c <Lader>`` und schickt als erste Zeile über stdin ein JSON-Paket mit diesem Skript
und den Quelltexten von epson-usb. Der Lader führt dieses Skript aus; es importiert epson-usb direkt aus dem
Speicher. Es wird nichts auf die Platte geschrieben, nichts installiert, keine Umgebung verändert (``-I``).

Danach ist es nur die Leitung: Die App schickt dieselben OIDs wie übers Netz, dieses Skript reicht sie über USB
(epson-usb: Windows-Druckertreiber, IEEE 1284.4/D4, EPSON-CTRL) an den Drucker und antwortet als JSON-Zeile. Alle
Schutzregeln (Probelauf, Bestätigung, Backup, Geräteprüfung, Zurücklesen) bleiben in der App.

Protokoll (eine JSON-Zeile je Nachricht):

* Start: ``{"ready": true, "device": "EPSON ET-4800 Series", "backend": "usbprint"}``
  oder ``{"ready": false, "error": "..."}``
* Anfrage: ``{"id": 1, "oid": "1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1...."}``
* Antwort: ``{"id": 1, "hex": "40 42 ..."}``, ``{"id": 1, "missing": true}``, ``{"id": 1, "timeout": true}``
  oder ``{"id": 1, "error": "..."}``
"""
import importlib.abc
import importlib.util
import json
import re
import sys

BUNDLE = globals()["BUNDLE"]          # vom Lader übergeben
MODULES = BUNDLE["modules"]
PACKAGES = set(BUNDLE["packages"])
HR_DEVICE_DESCR = "1.3.6.1.2.1.25.3.2.1.3.1"
SYS_DESCR = "1.3.6.1.2.1.1.1.0"
OID_RE = re.compile(r"^\d+(\.\d+){1,300}$")
MAX_LINE = 8192


class MemoryImporter(importlib.abc.MetaPathFinder, importlib.abc.Loader):
    """Importiert genau die mitgelieferten Module aus dem Speicher, vor allem anderen auf sys.path."""

    def find_spec(self, name, path=None, target=None):
        if name not in MODULES:
            return None
        return importlib.util.spec_from_loader(name, self, origin="InkReset.exe:" + name,
                                               is_package=name in PACKAGES)

    def create_module(self, spec):
        return None

    def exec_module(self, module):
        filename = "InkReset.exe/%s.py" % module.__name__.replace(".", "/")
        exec(compile(MODULES[module.__name__], filename, "exec"), module.__dict__)


def send(obj):
    sys.stdout.write(json.dumps(obj, ensure_ascii=True) + "\n")
    sys.stdout.flush()


def short(exc):
    text = str(exc).strip() or type(exc).__name__
    return "".join(c if c.isprintable() else " " for c in text)[:300]


def device_name(printer):
    """Gerätename aus der Geräte-ID (``di``): ``MDL:ET-4800 Series;`` → ``EPSON ET-4800 Series``."""
    reply = printer.command(b"di", b"\x01")
    m = re.search(rb"MDL:([^;]*);", reply or b"")
    if not m:
        return None
    name = "".join(c for c in m.group(1).decode("latin-1") if c.isprintable()).strip()[:100]
    return name if name.upper().startswith("EPSON") else "EPSON " + name


def main():
    sys.meta_path.insert(0, MemoryImporter())
    from epson_usb.epson_ctrl import is_epson_ctrl_oid, parse_snmp_oid
    from epson_usb.printer import EpsonUsbPrinter

    try:
        printer = EpsonUsbPrinter(device=BUNDLE.get("device"))
        name = device_name(printer)
    except Exception as exc:          # kein Gerät, kein Treiber, keine D4-Antwort: als Meldung an die App
        send({"ready": False, "error": short(exc)})
        return 1
    if name is None:
        send({"ready": False, "error": "Der Drucker am USB-Kabel meldet keinen Gerätenamen."})
        printer.close()
        return 1
    backend = getattr(printer.transport, "name", None) or "usb"
    send({"ready": True, "device": name, "backend": backend})
    try:
        for line in sys.stdin:
            if len(line) > MAX_LINE:
                send({"id": None, "error": "Anfrage zu lang"})
                continue
            line = line.strip()
            if not line:
                continue
            try:
                req = json.loads(line)
                rid = req.get("id")
                oid = req.get("oid")
                if not isinstance(oid, str) or not OID_RE.match(oid):
                    raise ValueError("ungültige OID")
            except (ValueError, AttributeError) as exc:
                send({"id": None, "error": "ungültige Anfrage: %s" % exc})
                continue
            if oid in (HR_DEVICE_DESCR, SYS_DESCR):
                send({"id": rid, "hex": name.encode("latin-1", "replace").hex()})
                continue
            if not is_epson_ctrl_oid(oid):
                send({"id": rid, "missing": True})    # Standard-MIB gibt es über USB nicht
                continue
            try:
                command, payload = parse_snmp_oid(oid)
                frame = command.encode("ascii") + len(payload).to_bytes(2, "little") + payload
                # rw wartet so lange wie in epson-usb selbst (service_tries); sonst die Standardwerte
                tries = printer.session.timeouts.service_tries if command == "rw" and printer.session else None
                reply = printer.request(frame, tries=tries)
            except ValueError as exc:
                send({"id": rid, "error": "ungültiger Befehl: %s" % short(exc)})
                continue
            except Exception as exc:
                send({"id": rid, "error": short(exc)})
                continue
            if reply is None:
                send({"id": rid, "timeout": True})    # keine Antwort: ob der Befehl ankam, ist unklar
            else:
                send({"id": rid, "hex": bytes(reply).hex()})
    finally:
        printer.close()
    return 0


sys.exit(main())
