"""Kissen-Zähler eines ET-4800 über USB lesen, unter Linux bzw. WSL mit libusb. Nur lesend.

Hintergrund (12.12.2026, ET-4800 mit Firmware XD13Q2): Über den Windows-Druckertreiber (usbprint), den InkReset für
USB nutzt, antwortet dieser Drucker nicht auf D4. Über libusb auf Schnittstelle 1 (oder 2) schon, und der Speicher
ist dort lesbar, obwohl ihn die Firmware über das WLAN sperrt. Ablauf und Befunde: docs/arc42, Kapitel 6.

Das Skript bekommt absichtlich keinen Schreibschlüssel: Es kann nichts in den Drucker schreiben.

Aufruf (der Drucker muss per usbipd an WSL hängen; libusb braucht Schreibrechte am Gerät, daher sudo):

    sudo python3 -I tools/usb_wsl_read.py [Ordner mit epson_usb] [--interface N]

Ohne Ordner nimmt es die epson-usb-Version, die ./build.sh nach src/InkReset.Core/obj/epson-usb/ entpackt hat.
"""
import argparse
import glob
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
READ_KEY = (74, 54)   # ET-4800, wie PrinterModel.Known in src/InkReset.Core/Core.cs
# Zähler mit 2 Byte, niederwertiges zuerst; 47 und 254 sind Merker (siehe Core.cs)
COUNTERS = (("Haupt-Tintenkissen", (48, 49), 63.46),
            ("Randlos-Tintenkissen", (50, 51), 34.16),
            ("Drittes Tintenkissen", (252, 253), 13.0))
FLAGS = (47, 254)


def main():
    ap = argparse.ArgumentParser(description="Kissen-Zähler eines ET-4800 über USB lesen (nur lesend)")
    ap.add_argument("lib", nargs="?", help="Ordner, in dem das Paket epson_usb liegt")
    ap.add_argument("--interface", type=int, default=1, help="USB-Schnittstelle (Standard: 1)")
    args = ap.parse_args()
    lib = args.lib or next(iter(sorted(glob.glob(os.path.join(ROOT, "src/InkReset.Core/obj/epson-usb/*/")))), None)
    if not lib:
        sys.exit("epson_usb nicht gefunden: erst ./build.sh ausführen oder den Ordner angeben.")
    sys.path.insert(0, lib)

    from epson_usb.backends.libusb import LibusbTransport
    from epson_usb.d4 import EpsonCtrlSession
    from epson_usb.epson_ctrl import eeprom_read_frame, parse_eeprom_reply

    found = LibusbTransport.find()
    if not found:
        sys.exit("Kein Epson-Gerät über libusb gefunden. Hängt der Drucker per usbipd an WSL (lsusb: 04b8)?")
    info = found[0]
    transport = LibusbTransport(path=info.path, info=info, interface=args.interface)
    transport.open()
    session = EpsonCtrlSession(transport, read_key=READ_KEY, auto_open=False)   # kein write_key
    try:
        print("Gerät %s (04b8:%04x), Schnittstelle %d, D4-Revision 0x%02x"
              % (info.path, info.product_id or 0, args.interface, session.connect()))
        cells = {}
        for addr in sorted({a for _, addrs, _ in COUNTERS for a in addrs} | set(FLAGS)):
            reply = session.request(eeprom_read_frame(READ_KEY, addr))
            parsed = parse_eeprom_reply(reply) if reply else None
            print("Adresse %3d: %r" % (addr, reply))
            if parsed and parsed[0] == addr:
                cells[addr] = parsed[1]
        for name, addrs, divider in COUNTERS:
            if all(a in cells for a in addrs):
                raw = sum(cells[a] << (8 * i) for i, a in enumerate(addrs))
                print("%-21s %7.2f %% (roh %d)" % (name + ":", raw / divider, raw))
            else:
                print("%-21s nicht lesbar" % (name + ":"))
        print("Merker 47 / 254: %s / %s" % tuple(("%02X" % cells[a]) if a in cells else "?" for a in FLAGS))
    finally:
        session.close()
        transport.close()


if __name__ == "__main__":
    main()
