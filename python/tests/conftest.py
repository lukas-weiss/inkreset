"""Fake-Drucker für die Tests.

Beide Wege nutzen den Mock aus epson-usb, der das echte EPSON-CTRL-Protokoll spricht (Lese- und Schreibschlüssel,
gesperrtes EEPROM, ``rw`` mit SHA-1 der Seriennummer, Statusblock). Über USB läuft zusätzlich das echte D4-Framing.
Für den Netzwerkweg ersetzt ``NetFake`` nur die eine Stelle, an der die Bibliothek SNMP spricht.
"""
from __future__ import annotations

import os
import sys

import pytest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from epson_usb.backends.mock import MockConfig, MockPrinter  # noqa: E402

from inkreset_epc import _lib  # noqa: E402
from inkreset_epc.printer import HR_DEVICE_DESCR, Printer  # noqa: E402

SERIAL = "TEST000001"
# Schreibschlüssel, wie er auf der Leitung steht: "Maribaya" mit jedem Byte +1
WIRE_WRITE_KEY = bytes(c + 1 for c in b"Maribaya")

# Zustand wie am echten ET-4800 gemessen: Kissen 1 voll, Kissen 2 nicht voll, je 0 temporäre Resets
ET4800_STATUS = (
    (0x01, b"\x00"),                    # Zustand: Fehler
    (0x02, b"\x10"),                    # Fehler: Tintenkissen voll
    (0x37, b"\x02\x02\x00\x00\x00"),    # 2 Byte je Kissen: Zustand, Reset-Zähler
    (0x0F, b"\x03\x01\x00\x69\x05\x00\x69\x04\x00\x69\x03\x00\x69"),
)

# Zählerzellen mit Werten ungleich den Reset-Werten, damit ein Reset sichtbar etwas ändert
ET4800_EEPROM = {48: 0x10, 49: 0x27, 47: 0x00, 50: 0x88, 51: 0x13, 52: 7, 53: 8, 54: 1, 55: 2,
                 28: 5, 252: 0x40, 253: 0x01, 254: 0x00, 255: 3}


def et4800_config(**overrides) -> MockConfig:
    kw = dict(
        model_name="ET-4800", serial=SERIAL, read_key=(74, 54), write_key=WIRE_WRITE_KEY,
        eeprom=dict(ET4800_EEPROM), status_extras=ET4800_STATUS,
        device_id=b"MFG:EPSON;CMD:ESCPL2,BDC,D4;MDL:ET-4800 Series;CLS:PRINTER;DES:EPSON ET-4800 Series;",
    )
    kw.update(overrides)
    return MockConfig(**kw)


class NetFake(_lib.network_class()):
    """Netzwerkweg ohne Netzwerk: dekodiert die OID zurück in den EPSON-CTRL-Befehl und fragt den Mock."""

    def __init__(self, mock: MockPrinter, description=b"EPSON ET-4800 Series", **kw):
        super().__init__(hostname="fake", timeout=1, retries=2, **kw)
        self.mock = mock
        self.description = description
        self.calls = []             # (Befehl, retries beim Aufruf)
        self.timeout_on = set()     # Befehle, bei denen keine Antwort kommt
        self.silent = False         # gar keine Antwort (Drucker aus)
        self.swap_serial_after = None   # nach so vielen Statusabfragen antwortet ein anderes Gerät
        self.answers = {}           # Befehl -> feste Antwort
        self._status_calls = 0

    def fetch_oid_values(self, oid, label="unknown"):
        if isinstance(oid, list):
            out = []
            for o in oid:
                out.extend(self.fetch_oid_values(o, label))
            return out
        if self.silent:
            raise TimeoutError()
        if oid in (HR_DEVICE_DESCR,):
            return [("OctetString", self.description)] if self.description else [(None, False)]
        prefix = _lib.CTRL_OID + "."
        if not oid.startswith(prefix):
            return [(None, False)]
        frame = bytes(int(x) for x in oid[len(prefix):].split("."))
        name = frame[:2].decode()
        self.calls.append((name, self.retries))
        if name in self.timeout_on:
            # der Befehl kommt an (der Drucker führt ihn aus), nur die Antwort geht verloren
            self.mock.execute(frame)
            raise TimeoutError("keine Antwort")
        if name == "st":
            self._status_calls += 1
            if self.swap_serial_after is not None and self._status_calls > self.swap_serial_after:
                self.mock.config.serial = "ANDERES123"
        if name in self.answers:
            return [("OctetString", self.answers[name])]
        return [("OctetString", self.mock.execute(frame))]

    def sent(self, name):
        return [c for c in self.calls if c[0] == name]


@pytest.fixture
def mock():
    return MockPrinter(et4800_config())


@pytest.fixture
def fake(mock):
    return NetFake(mock)


@pytest.fixture
def printer(fake):
    return Printer(fake, "network", "fake").connect()


@pytest.fixture
def locked_printer():
    f = NetFake(MockPrinter(et4800_config(eeprom_locked=True)))
    return Printer(f, "network", "fake").connect()
