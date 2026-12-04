"""Lädt die eingebundene Bibliothek epson_print_conf, ohne ihren globalen Zustand zu verändern."""
from __future__ import annotations

import os
import sys

_VENDOR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_vendor")
if _VENDOR not in sys.path:
    # epson_print_conf importiert epson_usb_bridge absolut, deshalb muss der Ordner im Suchpfad stehen
    sys.path.insert(0, _VENDOR)

import epson_print_conf as epc  # noqa: E402

#: Präfix aller EPSON-CTRL-Befehle als SNMP-OID
CTRL_OID = epc.EpsonPrinter.EPSON_CTRL_TO_OID

_usb_class = None


def network_class():
    """Die SNMP-Klasse der Bibliothek, auch wenn EPSON_USB beim Import gesetzt war."""
    return getattr(epc, "NetworkEpsonPrinter", None) or epc.EpsonPrinter


def usb_class():
    """Eine USB-fähige Unterklasse. Die Klasse der Bibliothek selbst wird nicht ausgetauscht."""
    global _usb_class
    if _usb_class is None:
        try:
            from epson_usb_bridge import usb_printer
        except ImportError as exc:  # pragma: no cover - nur ohne epson-usb
            raise RuntimeError("Für USB fehlt das Paket epson-usb (pip install epson-usb).") from exc
        _usb_class = usb_printer(network_class(), name="InkResetUsbPrinter")
    return _usb_class


def known_models():
    """Alle Modellnamen der Bibliothek, inklusive Aliase."""
    return sorted(network_class()().PRINTER_CONFIG.keys())
