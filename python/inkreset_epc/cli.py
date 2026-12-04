"""Kommandozeile: ``python -m inkreset_epc``.

Alles, was den Drucker verändert, ist ohne ``--execute`` ein Probelauf. Mit ``--execute`` fragt das Programm
zusätzlich nach der Seriennummer (oder nimmt sie aus ``--serial``), damit nie das falsche Gerät getroffen wird.
"""
from __future__ import annotations

import argparse
import json
import logging
import os
import sys
from typing import List, Optional

from . import __version__, _lib, history
from .errors import InkResetError, UnclearResultError
from .printer import ACCESS_LOCKED, ACCESS_OPEN, Printer, WriteStep

DEFAULT_BACKUP_DIR = os.path.join(os.path.expanduser("~"), "Documents", "InkReset")

EPILOG = """Beispiele:
  inkreset-epc --host 192.168.178.37 status
  inkreset-epc --host 192.168.178.37 info --json
  inkreset-epc --usb temp-reset                 (Probelauf)
  inkreset-epc --usb temp-reset --execute       (sendet wirklich, fragt nach der Seriennummer)
  inkreset-epc --usb reset --execute --serial X8GT011805 --yes

Exit-Codes: 0 ok, 1 Fehler, 2 Modell unbekannt, 3 Speicher gesperrt, 4 Ergebnis unklar,
            5 anderes Gerät, 6 Schreiben abgebrochen, 7 Backup-Problem, 130 abgebrochen"""


def build_parser() -> argparse.ArgumentParser:
    ap = argparse.ArgumentParser(prog="inkreset-epc", description="Tintenkissen-Zähler von Epson-Druckern "
                                 "auslesen und zurücksetzen (über epson_print_conf).",
                                 epilog=EPILOG, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--version", action="version", version="%(prog)s " + __version__)
    where = ap.add_mutually_exclusive_group()
    where.add_argument("--host", help="IP-Adresse oder Name des Druckers im Netz (SNMP)")
    where.add_argument("--usb", action="store_true", help="über USB-Kabel statt Netzwerk")
    ap.add_argument("--model", help="Modell, z.B. ET-4800 (sonst automatisch erkannt)")
    ap.add_argument("--backend", help="USB-Backend (z.B. usbprint, libusb, mock)")
    ap.add_argument("--device", help="USB-Gerät (Pfad oder „mock“ für den eingebauten Testdrucker)")
    ap.add_argument("--timeout", type=float, default=3.0, help="Wartezeit je Anfrage in Sekunden (Netzwerk)")
    ap.add_argument("--json", action="store_true", help="Ausgabe als JSON")
    ap.add_argument("-v", "--verbose", action="store_true", help="Meldungen der Bibliothek anzeigen")
    ap.add_argument("--history-dir", default=DEFAULT_BACKUP_DIR, help="Ordner für verlauf.txt (Standard: %(default)s)")

    sub = ap.add_subparsers(dest="command", metavar="BEFEHL")
    sub.add_parser("models", help="bekannte Modelle auflisten")
    sub.add_parser("bridge", help="USB-Leitung für die Windows-App (JSON-Zeilen über stdin/stdout)")
    sub.add_parser("status", help="Zustand, Fehler, Tintenkissen und Seriennummer (nur lesen)")
    sub.add_parser("info", help="alles, was sich ohne Schreiben herausfinden lässt")
    sub.add_parser("levels", help="Zählerstände in Prozent aus dem Speicher (nur lesen)")
    b = sub.add_parser("backup", help="Zählerzellen in eine Backup-Datei sichern (nur lesen)")
    b.add_argument("--dir", default=DEFAULT_BACKUP_DIR, help="Ordner für Backups (Standard: %(default)s)")

    def writer(name, help_text):
        p = sub.add_parser(name, help=help_text)
        p.add_argument("--execute", action="store_true", help="wirklich senden statt Probelauf")
        p.add_argument("--serial", help="erwartete Seriennummer (Schutz vor dem falschen Gerät)")
        p.add_argument("--yes", action="store_true", help="ohne Rückfrage (nur zusammen mit --serial)")
        return p

    writer("temp-reset", "Epsons temporären Reset senden, gilt bis zum Ausschalten (Probelauf ohne --execute)")
    r = writer("reset", "Zähler dauerhaft zurücksetzen, mit Backup (Probelauf ohne --execute)")
    r.add_argument("--dir", default=DEFAULT_BACKUP_DIR, help="Ordner für Backups (Standard: %(default)s)")
    rs = writer("restore", "Backup zurückschreiben (Probelauf ohne --execute)")
    rs.add_argument("file", help="Backup-Datei (.json von inkreset-epc oder .txt der Windows-App)")
    rs.add_argument("--dir", default=DEFAULT_BACKUP_DIR, help="Ordner für das Sicherheits-Backup")
    return ap


class Out:
    def __init__(self, as_json: bool, stream=None):
        self.as_json = as_json
        self.stream = stream or sys.stdout
        self.data: dict = {}

    def line(self, text: str = "") -> None:
        if not self.as_json:
            print(text, file=self.stream)

    def set(self, **kw) -> None:
        self.data.update(kw)

    def finish(self) -> None:
        if self.as_json:
            json.dump(self.data, self.stream, indent=2, ensure_ascii=False)
            self.stream.write("\n")


def open_printer(args) -> Printer:
    if args.usb or args.device or args.backend:
        p = Printer.usb(model=args.model, backend=args.backend, device=args.device)
    elif args.host:
        p = Printer.network(args.host, model=args.model, timeout=args.timeout)
    else:
        raise InkResetError("Bitte --host <IP> oder --usb angeben.")
    return p.connect()


def confirm(args, serial: str, what: str, inp=input) -> bool:
    """Ein echter Schreibvorgang braucht die Seriennummer: eingetippt oder per --serial mit --yes."""
    if args.serial is not None and args.serial != serial:
        raise InkResetError("--serial %s passt nicht zum Gerät (%s). Nichts gesendet." % (args.serial, serial))
    if args.yes:
        if args.serial is None:
            raise InkResetError("--yes nur zusammen mit --serial, damit nie das falsche Gerät getroffen wird.")
        return True
    print("%s\nZum Bestätigen die Seriennummer des Druckers eintippen (%s): " % (what, serial), end="", flush=True)
    try:
        typed = inp().strip()
    except EOFError:
        typed = ""
    return typed == serial


def print_steps(out: Out, steps: List[WriteStep], dry: bool) -> None:
    for s in steps:
        mark = "" if s.changes else " (unverändert)"
        out.line("  Adresse %5d: %s %3s → %3d%s" % (s.address, "jetzt" if dry else "war", s.old, s.new, mark))


def run(argv: Optional[List[str]] = None, inp=input) -> int:
    args = build_parser().parse_args(argv)
    logging.basicConfig(level=logging.INFO if args.verbose else logging.CRITICAL, format="%(levelname)s %(message)s")
    out = Out(args.json)
    try:
        code = _dispatch(args, out, inp)
    except KeyboardInterrupt:
        out.set(error="abgebrochen")
        out.finish()
        return 130
    except InkResetError as exc:
        out.set(error=str(exc), error_type=type(exc).__name__)
        if args.json:
            out.finish()
        else:
            sys.stdout.flush()
            print("Fehler: %s" % exc, file=sys.stderr)
        return exc.exit_code
    out.finish()
    return code


def _dispatch(args, out: Out, inp) -> int:
    if args.command is None:
        build_parser().print_help()
        return 2
    if args.command == "bridge":
        from . import bridge
        return bridge.serve(backend=args.backend, device=args.device)
    if args.command == "models":
        models = _lib.known_models()
        out.set(models=models)
        out.line("\n".join(models))
        return 0

    with open_printer(args) as p:
        out.set(target=p.target, transport=p.transport, description=p.description, model=p.model)
        out.line("Drucker: %s (%s), Modell: %s" % (p.description, p.target, p.model or "nicht in epson_print_conf"))
        if args.command == "status":
            st = p.status()
            out.set(status=st.to_dict())
            _print_status(out, st)
            return 0
        if args.command == "info":
            info = p.info()
            out.set(info=info)
            out.line("Firmware: %s" % (info.get("firmware") or "?"))
            _print_status(out, p.status())
            if "eeprom" in info:
                out.line("Speicher (EEPROM): %s" % info["eeprom"])
            for k, v in (info.get("waste_levels") or {}).items():
                out.line("  %s: %.2f %%" % (k, v))
            for k, v in sorted(info.get("details", {}).items()):
                out.line("  [%s] %s" % (k, v))
            return 0
        if args.command == "levels":
            levels = p.waste_levels()
            out.set(levels=levels)
            for k, v in levels.items():
                out.line("%s: %.2f %%" % (k, v))
            return 0
        if args.command == "backup":
            st = p.status()
            from . import backup as backup_mod
            cells = p.read_cells(p.backup_addresses())
            path = backup_mod.save(args.dir, p.model, st.serial or "", cells, "Backup von Hand", p.target)
            out.set(backup=path, cells=cells)
            out.line("Backup gespeichert: %s (%d Zellen)" % (path, len(cells)))
            return 0
        if args.command == "temp-reset":
            return _temp_reset(args, out, p, inp)
        if args.command == "reset":
            return _reset(args, out, p, inp)
        if args.command == "restore":
            return _restore(args, out, p, inp)
    return 2


def _record(args, out: Out, action, result, p: Printer, serial, details) -> None:
    err = history.try_add(args.history_dir, action, result, p.description, p.target, serial, details)
    if err:
        out.line("Verlauf nicht speicherbar: %s" % err)


def resets_text(n: int) -> str:
    return "1 temporärer Reset" if n == 1 else "%d temporäre Resets" % n


def _print_status(out: Out, st) -> None:
    out.line("Zustand: %s%s" % (st.state_text, (", Fehler: %s" % st.error_text) if st.error_text else ""))
    out.line("Seriennummer: %s" % (st.serial or "?"))
    for b in st.boxes:
        extra = ", bisher %s" % resets_text(b.reset_count) if b.reset_count is not None else ""
        out.line("Tintenkissen %d: %s%s" % (b.index, b.state_text, extra))
    for name, level in st.inks.items():
        out.line("Tinte %s: %d %%" % (name, level))


def _temp_reset(args, out: Out, p: Printer, inp) -> int:
    plan = p.temp_reset(execute=False, expected_serial=args.serial)
    out.set(serial=plan.serial, payload=plan.payload_hex, reset_count_before=plan.reset_count_before)
    if not args.execute:
        out.set(dry_run=True, sent=False)
        out.line("PROBELAUF – nichts gesendet.")
        out.line("Würde den Befehl „rw“ mit Modus 01 00 und SHA-1 der Seriennummer %s senden:" % plan.serial)
        out.line("  " + plan.payload_hex)
        out.line("Zum Ausführen: --execute anhängen.")
        return 0
    if not confirm(args, plan.serial, "Temporären Reset an %s (%s) senden? Epson begrenzt, wie oft das geht."
                   % (p.description, p.target), inp):
        out.set(sent=False, cancelled=True)
        out.line("Abgebrochen, nichts gesendet.")
        return 130
    try:
        res = p.temp_reset(execute=True, expected_serial=plan.serial)
    except UnclearResultError as exc:
        _record(args, out, "Temporärer Reset", "unklar", p, plan.serial, str(exc))
        raise
    except InkResetError as exc:
        _record(args, out, "Temporärer Reset", "fehlgeschlagen", p, plan.serial, str(exc))
        raise
    _record(args, out, "Temporärer Reset", "bestätigt", p, plan.serial,
            "Reset-Zähler vorher %s, danach %s; Kissen %s" % (res.reset_count_before, res.reset_count_after,
                                                             ", ".join(res.boxes_after)))
    out.set(dry_run=False, sent=res.sent, confirmed=res.confirmed, answer=res.answer,
            reset_count_after=res.reset_count_after, boxes_after=res.boxes_after)
    out.line("Der Drucker hat den temporären Reset bestätigt (%s)." % res.answer)
    if res.reset_count_before is not None and res.reset_count_after is not None:
        out.line("Reset-Zähler vorher %d, jetzt %d." % (res.reset_count_before, res.reset_count_after))
    out.line("Drucker eingeschaltet lassen: Der temporäre Reset gilt nur bis zum nächsten Ausschalten.")
    return 0


def _reset(args, out: Out, p: Printer, inp) -> int:
    plan = p.full_reset(execute=False, expected_serial=args.serial)
    st = p.status()
    out.set(steps=[s.__dict__ for s in plan.steps], serial=st.serial)
    if not args.execute:
        out.set(dry_run=True)
        out.line("PROBELAUF dauerhafter Reset – nichts geschrieben. %d Bytes:" % len(plan.steps))
        print_steps(out, plan.steps, True)
        return 0
    if not confirm(args, st.serial or "", "Zähler von %s (%s) dauerhaft zurücksetzen? Vorher wird ein Backup in %s "
                   "gespeichert." % (p.description, p.target, args.dir), inp):
        out.set(cancelled=True)
        out.line("Abgebrochen, nichts geschrieben.")
        return 130
    try:
        res = p.full_reset(execute=True, backup_dir=args.dir, expected_serial=st.serial,
                           progress=lambda s: out.line("  Adresse %5d: %3s → %3d geprüft" % (s.address, s.old, s.new)))
    except InkResetError as exc:
        _record(args, out, "Dauerhafter Reset", "fehlgeschlagen", p, st.serial, str(exc))
        raise
    _record(args, out, "Dauerhafter Reset", "erledigt", p, st.serial,
            "%d Bytes geschrieben, Backup %s" % (len(res.steps), os.path.basename(res.backup_file or "")))
    out.set(dry_run=False, backup=res.backup_file, levels_after=res.levels_after)
    out.line("Backup: %s" % res.backup_file)
    out.line("Fertig. Zähler jetzt: %s" % ", ".join("%s %.2f %%" % kv for kv in (res.levels_after or {}).items()))
    out.line("Drucker jetzt aus- und einschalten.")
    return 0


def _restore(args, out: Out, p: Printer, inp) -> int:
    data, steps, st = p.restore_plan(args.file)
    out.set(file=args.file, steps=[s.__dict__ for s in steps], serial=st.serial)
    out.line("Backup %s vom %s: %d von %d Bytes ändern sich." % (args.file, data.created or "?", len(steps), len(data.cells)))
    print_steps(out, steps, True)
    if not steps:
        out.line("Nichts zu tun.")
        return 0
    if not args.execute:
        out.set(dry_run=True)
        out.line("PROBELAUF – nichts geschrieben. Zum Ausführen: --execute anhängen.")
        return 0
    if not confirm(args, st.serial or "", "Diese %d Bytes in %s (%s) zurückschreiben? Der jetzige Stand wird vorher "
                   "gesichert." % (len(steps), p.description, p.target), inp):
        out.set(cancelled=True)
        out.line("Abgebrochen, nichts geschrieben.")
        return 130
    if args.serial is None:
        args.serial = st.serial
    try:
        res = p.restore(args.file, execute=True, backup_dir=args.dir)
    except InkResetError as exc:
        _record(args, out, "Backup wiederhergestellt", "fehlgeschlagen", p, st.serial, str(exc))
        raise
    _record(args, out, "Backup wiederhergestellt", "erledigt", p, st.serial,
            "%d Bytes aus %s" % (len(res.steps), os.path.basename(args.file)))
    out.set(dry_run=False, backup=res.backup_file)
    out.line("Wiederhergestellt. Vorheriger Stand gesichert in %s" % res.backup_file)
    return 0


def main() -> None:  # pragma: no cover
    sys.exit(run())
