import hashlib
import os
import re

VENDOR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "inkreset_epc", "_vendor")


def test_bibliothek_unveraendert():
    """Die eingebundene Bibliothek darf nur bewusst (mit neuem Eintrag in UPSTREAM.md) geändert werden."""
    notes = open(os.path.join(VENDOR, "UPSTREAM.md"), encoding="utf-8").read()
    expected = dict((name, digest) for digest, name in re.findall(r"([0-9a-f]{64})\s+(\S+\.py)", notes))
    assert set(expected) == {"epson_print_conf.py", "epson_usb_bridge.py"}
    for name, digest in expected.items():
        with open(os.path.join(VENDOR, name), "rb") as fh:
            assert hashlib.sha256(fh.read()).hexdigest() == digest, name
    assert os.path.exists(os.path.join(VENDOR, "LICENSE"))


def test_netzwerkklasse_bleibt_unangetastet():
    from inkreset_epc import _lib
    usb = _lib.usb_class()
    assert _lib.epc.EpsonPrinter is _lib.network_class()     # kein globaler Austausch wie bei enable_usb_transport
    assert issubclass(usb, _lib.network_class()) and usb is not _lib.network_class()
