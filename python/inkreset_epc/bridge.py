"""USB-Brücke für die Windows-App: ``inkreset-epc bridge``.

Die App schickt dieselben SNMP-OIDs, die sie übers Netz senden würde, zeilenweise als JSON über stdin. Die Brücke
reicht sie über USB (epson-usb, IEEE 1284.4/D4) an den Drucker weiter und antwortet als JSON-Zeile auf stdout.
Alle Schutzregeln (Probelauf, Bestätigung, Backup, Geräteprüfung, Rücklesen) bleiben in der App; die Brücke ist
nur die Leitung. Sie wiederholt nichts von sich aus.

Protokoll (eine JSON-Zeile je Nachricht):

* Start: ``{"ready": true, "device": "EPSON ET-4800 Series", "backend": "usbprint"}`` oder
  ``{"ready": false, "error": "..."}``
* Anfrage: ``{"id": 1, "oid": "1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1...."}``
* Antwort: ``{"id": 1, "hex": "40 42 ..."}``, ``{"id": 1, "missing": true}`` oder ``{"id": 1, "timeout": true, "error": "..."}``
"""
from __future__ import annotations

import json
import re
import sys
from typing import IO, Optional

from . import _lib
from .printer import HR_DEVICE_DESCR, SYS_DESCR

#: Nur diese OIDs gehen über die Leitung; alles andere wird als „nicht vorhanden“ beantwortet
_CTRL_PREFIX = _lib.CTRL_OID + "."
_OID_RE = re.compile(r"^\d+(\.\d+){1,300}$")
MAX_LINE = 8192


def _device_name(epc) -> Optional[str]:
    """Gerätename aus der Geräte-ID (``di``): ``MDL:ET-4800 Series;`` → ``EPSON ET-4800 Series``."""
    result = epc.fetch_oid_values(epc.epctrl_snmp_oid("di", 1), label="bridge device id")
    value = result[0][1] if result else None
    if not isinstance(value, (bytes, bytearray)):
        return None
    m = re.search(rb"MDL:([^;]*);", bytes(value))
    if not m:
        return None
    name = "".join(c for c in m.group(1).decode("latin-1") if c.isprintable()).strip()[:100]
    return name if name.upper().startswith("EPSON") else "EPSON " + name


def _send(out: IO[str], obj: dict) -> None:
    out.write(json.dumps(obj, ensure_ascii=True) + "\n")
    out.flush()


def serve(backend: Optional[str] = None, device: Optional[str] = None, usb_options: Optional[dict] = None,
          inp: IO[str] = None, out: IO[str] = None) -> int:
    inp = inp or sys.stdin
    out = out or sys.stdout
    try:
        kwargs = {"backend": backend, "device": device}
        if usb_options:
            kwargs["usb_options"] = usb_options
        epc = _lib.usb_class()(**kwargs)
        name = _device_name(epc)
    except Exception as exc:   # jede Ursache (kein Gerät, kein Treiber) als Meldung an die App
        _send(out, {"ready": False, "error": _short(exc)})
        return 1
    if name is None:
        _send(out, {"ready": False, "error": "Kein Epson-Drucker am USB gefunden, oder er meldet keinen Gerätenamen."})
        return 1
    backend_name = getattr(getattr(getattr(epc, "usb", None), "transport", None), "name", None) or backend or "usb"
    _send(out, {"ready": True, "device": name, "backend": backend_name})
    try:
        for line in inp:
            if len(line) > MAX_LINE:
                _send(out, {"id": None, "error": "Anfrage zu lang"})
                continue
            line = line.strip()
            if not line:
                continue
            try:
                req = json.loads(line)
                rid = req.get("id")
                oid = req.get("oid")
                if not isinstance(oid, str) or not _OID_RE.match(oid):
                    raise ValueError("ungültige OID")
            except (ValueError, AttributeError) as exc:
                _send(out, {"id": None, "error": "ungültige Anfrage: %s" % exc})
                continue
            if oid in (HR_DEVICE_DESCR, SYS_DESCR):
                _send(out, {"id": rid, "hex": name.encode("latin-1", "replace").hex(" ")})
                continue
            if not oid.startswith(_CTRL_PREFIX):
                _send(out, {"id": rid, "missing": True})
                continue
            try:
                result = epc.fetch_oid_values(oid, label="bridge")
            except TimeoutError as exc:
                _send(out, {"id": rid, "timeout": True, "error": _short(exc)})
                continue
            value = result[0][1] if result else None
            if isinstance(value, (bytes, bytearray)) and value:
                _send(out, {"id": rid, "hex": bytes(value).hex(" ")})
            else:
                _send(out, {"id": rid, "missing": True})
    finally:
        close = getattr(epc, "close", None)
        if close:
            close()
    return 0


def _short(exc: BaseException) -> str:
    text = str(exc).strip() or type(exc).__name__
    return "".join(c if c.isprintable() else " " for c in text)[:300]
