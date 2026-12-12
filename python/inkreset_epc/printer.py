"""Sichere Fassade um ``epson_print_conf``.

Grundsätze:

* Alles, was den Drucker verändert, ist ein Probelauf, solange ``execute=True`` nicht ausdrücklich gesetzt ist.
* Vor jedem Schreiben wird geprüft, ob noch dasselbe Gerät antwortet (Seriennummer).
* Der temporäre Reset (``rw``) wird genau einmal gesendet, nie automatisch wiederholt.
* Vor einem dauerhaften Reset oder einer Wiederherstellung wird der jetzige Stand gesichert.
* Jedes geschriebene Byte wird zurückgelesen (macht die Bibliothek, hier zusätzlich ausgewertet).
"""
from __future__ import annotations

import hashlib
import ipaddress
import re
from dataclasses import dataclass, field
from typing import Callable, Dict, List, Optional, Tuple

from . import _lib, backup as backup_mod
from . import status as status_mod
from .errors import (BackupError, DeviceMismatchError, InkResetError, LockedError, NoAnswerError,
                     PartialWriteError, UnclearResultError, UnknownModelError)

HR_DEVICE_DESCR = "1.3.6.1.2.1.25.3.2.1.3.1"
SYS_DESCR = "1.3.6.1.2.1.1.1.0"

ACCESS_OPEN = "offen"
ACCESS_LOCKED = "gesperrt"
ACCESS_UNKNOWN = "unbekannt"

_WASTE_KEYS = ("main_waste", "borderless_waste", "first_waste", "second_waste", "third_waste")

# Modelle, deren Zähler nur 2 Byte haben, obwohl epson_print_conf eine dritte Adresse als höchstes Byte führt.
# ET-4800 (XD13Q2, über USB gelesen am 12.12.2026): 48/49 = D0 18 (6352 = 100,1 %), 47 = 01. Mit 47 als drittem
# Byte wären das 1132 %; 47 und 254 sind eher Merker. Wie InkReset.Core (PrinterModel.Known).
_TWO_BYTE_COUNTERS = {"ET-4800"}


@dataclass
class WriteStep:
    address: int
    old: Optional[int]
    new: int

    @property
    def changes(self) -> bool:
        return self.old != self.new


@dataclass
class TempResetResult:
    sent: bool
    serial: str
    payload_hex: str
    confirmed: bool = False
    answer: Optional[str] = None
    reset_count_before: Optional[int] = None
    reset_count_after: Optional[int] = None
    boxes_after: List[str] = field(default_factory=list)


@dataclass
class WriteResult:
    executed: bool
    steps: List[WriteStep]
    backup_file: Optional[str] = None
    levels_after: Optional[Dict[str, float]] = None


def validate_host(host: str) -> str:
    """Nur eine vollständige Unicast-IPv4/IPv6-Adresse oder ein Hostname mit Buchstaben."""
    host = (host or "").strip()
    try:
        ip = ipaddress.ip_address(host)
    except ValueError:
        if re.fullmatch(r"[A-Za-z0-9](?:[A-Za-z0-9\-]{0,62})(?:\.[A-Za-z0-9\-]{1,63})*", host) and \
                re.search(r"[A-Za-z]", host) and len(host) <= 253:
            return host
        raise InkResetError("Bitte eine vollständige IP-Adresse wie 192.168.178.50 oder einen Hostnamen angeben.")
    if ip.is_multicast or ip.is_unspecified or (ip.version == 4 and int(ip) == 0xFFFFFFFF):
        raise InkResetError("Das ist keine Geräteadresse: %s" % host)
    return str(ip)


def normalize_model(name: Optional[str]) -> str:
    """„EPSON ET-4800 Series“ → „ET-4800“."""
    s = (name or "").strip()
    s = re.sub(r"^EPSON\s+", "", s, flags=re.I)
    s = re.sub(r"\s+Series$", "", s, flags=re.I)
    return s.strip()


class Printer:
    """Ein Epson-Drucker über Netzwerk (SNMP) oder USB, mit Modelldaten aus epson_print_conf."""

    def __init__(self, epc, transport: str, target: str, model: Optional[str] = None):
        self._epc = epc
        self.transport = transport
        self.target = target
        self.description: Optional[str] = None
        if model:
            self._set_model(model)

    # ------------------------------------------------------------------ Aufbau

    @classmethod
    def network(cls, host: str, model: Optional[str] = None, timeout: float = 3.0, retries: int = 2) -> "Printer":
        host = validate_host(host)
        epc = _lib.network_class()(hostname=host, timeout=timeout, retries=retries)
        return cls(epc, "network", host, model)

    @classmethod
    def usb(cls, model: Optional[str] = None, backend: Optional[str] = None, device: Optional[str] = None,
            interface: Optional[int] = None, usb_options: Optional[dict] = None) -> "Printer":
        kwargs = {"backend": backend, "device": device}
        if interface is not None:
            kwargs["interface"] = interface
        if usb_options:
            kwargs["usb_options"] = usb_options
        epc = _lib.usb_class()(**kwargs)
        return cls(epc, "usb", device or backend or "usb", model)

    def close(self) -> None:
        close = getattr(self._epc, "close", None)
        if close:
            close()

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.close()

    # ------------------------------------------------------------------ Modell

    @property
    def model(self) -> Optional[str]:
        return self._epc.model if self._epc.parm else None

    @property
    def parm(self) -> dict:
        if not self._epc.parm:
            raise UnknownModelError("Kein Modell gesetzt. Bitte mit --model angeben oder erst verbinden.")
        return self._epc.parm

    def _set_model(self, name: str) -> None:
        conf = self._epc.PRINTER_CONFIG
        key = next((k for k in conf if k.lower() == normalize_model(name).lower()), None)
        if key is None:
            raise UnknownModelError("Modell „%s“ ist in epson_print_conf nicht bekannt." % normalize_model(name))
        self._epc.model = key
        self._epc.parm = conf[key]

    def connect(self) -> "Printer":
        """Fragt das Gerät nach seinem Namen und setzt das Modell, falls noch keins gesetzt ist."""
        self.description = self.detect_description()
        if self.description is None:
            raise NoAnswerError("Der Drucker unter %s antwortet nicht." % self.target)
        if not self._epc.parm:
            try:
                self._set_model(self.description)
            except UnknownModelError:
                pass   # Infos und der temporäre Reset gehen auch ohne Modelldaten
        return self

    def detect_description(self) -> Optional[str]:
        """Gerätename: über SNMP aus der Host-MIB, über USB aus der Geräte-ID (di)."""
        if self.transport == "network":
            for oid in (HR_DEVICE_DESCR, SYS_DESCR):
                tag, val = self._fetch(oid, "description")
                if isinstance(val, (bytes, bytearray)) and val:
                    return _printable(val.decode("latin-1"))
                if isinstance(val, str) and val:
                    return _printable(val)
            return None
        tag, val = self._fetch(self._epc.epctrl_snmp_oid("di", 1), "device id")
        if isinstance(val, (bytes, bytearray)):
            m = re.search(rb"MDL:([^;]*);", bytes(val))
            if m:
                return "EPSON " + _printable(m.group(1).decode("latin-1"))
            return "EPSON (unbekanntes Modell)"
        return None

    # ------------------------------------------------------------------ Lesen

    def _fetch(self, oid: str, label: str):
        try:
            result = self._epc.fetch_oid_values(oid, label=label)
        except TimeoutError as exc:
            detail = str(exc).strip()
            where = "unter %s" % self.target if self.transport == "network" else "am USB-Kabel"
            raise NoAnswerError("Der Drucker %s antwortet nicht%s. Ist er eingeschaltet und erreichbar?"
                                % (where, " (%s)" % detail if detail else "")) from exc
        if not result:
            return None, None
        return result[0]

    def _ctrl(self, cmd: str, payload, label: str) -> Optional[bytes]:
        tag, val = self._fetch(self._epc.epctrl_snmp_oid(cmd, payload), label)
        return bytes(val) if isinstance(val, (bytes, bytearray)) else None

    def status(self) -> status_mod.Status:
        raw = self._ctrl("st", 1, "status")
        st = status_mod.parse(raw)
        if raw:
            try:
                details = self._epc.status_parser(raw)
                if isinstance(details, dict):
                    st.details = details
            except Exception:   # die Texte der Bibliothek sind nur Beiwerk
                pass
        return st

    def firmware(self) -> Optional[str]:
        raw = self._ctrl("vi", 0, "firmware")
        if not raw:
            return None
        m = re.search(rb"vi:00:([^;]{6})", raw)
        return _printable(m.group(1).decode("latin-1")) if m else None

    def counter_addresses(self) -> List[int]:
        out: List[int] = []
        for key in _WASTE_KEYS:
            if key in self.parm:
                out.extend(int(a) for a in self.parm[key]["oids"])
        return out

    def reset_plan_values(self) -> Dict[int, int]:
        """Die Werte, die ein dauerhafter Reset schreibt, in der Reihenfolge der Bibliothek."""
        parm = self.parm
        if parm.get("waste_reset_commit_error"):
            raise InkResetError(str(parm["waste_reset_commit_error"]))
        if parm.get("waste_reset_commit"):
            # Gibt es beim ET-4800 nicht. Ohne Messung am Gerät lieber nicht nachbauen.
            raise InkResetError("Für dieses Modell braucht der Reset einen Abschlussschritt, den InkReset nicht unterstützt.")
        if "raw_waste_reset" in parm:
            return {int(a): int(v) for a, v in parm["raw_waste_reset"].items()}
        if "main_waste" in parm:
            values = {int(a): 0 for a in parm["main_waste"]["oids"]}
            if "borderless_waste" in parm:
                values.update({int(a): 0 for a in parm["borderless_waste"]["oids"]})
            return values
        raise InkResetError("Für dieses Modell kennt epson_print_conf keinen Reset.")

    def backup_addresses(self) -> List[int]:
        return sorted(set(self.reset_plan_values()) | set(self.counter_addresses()))

    def eeprom_access(self) -> str:
        """Prüft mit einem einzigen Lesebefehl, ob die Firmware den Speicher freigibt."""
        addrs = self.counter_addresses()
        if not addrs or "read_key" not in self.parm:
            return ACCESS_UNKNOWN
        tag, val = self._fetch(self._epc.eeprom_oid_read_address(addrs[0], label="access"), "access")
        if isinstance(val, (bytes, bytearray)):
            if b":NA;" in val:
                return ACCESS_LOCKED
            if re.search(rb"EE:[0-9A-Fa-f]{6}", val):
                return ACCESS_OPEN
        return ACCESS_UNKNOWN

    def read_cells(self, addresses: List[int]) -> Dict[int, int]:
        values = self._epc.read_eeprom(list(addresses), label="read_cells")
        if not isinstance(values, list) or len(values) != len(addresses) or any(v is None for v in values):
            if self.eeprom_access() == ACCESS_LOCKED:
                raise LockedError("Die Firmware sperrt das Lesen des Speichers über %s." % self._via())
            raise InkResetError("Der Speicher ließ sich nicht vollständig lesen.")
        return {a: int(v, 16) for a, v in zip(addresses, values)}

    def waste_levels(self) -> Dict[str, float]:
        """Füllstand der Zähler in Prozent, wie epson_print_conf ihn berechnet (beim ET-4800 nur 2 Byte)."""
        cells = self.read_cells(self.counter_addresses())
        out = {}
        for key in _WASTE_KEYS:
            if key in self.parm:
                oids = [int(a) for a in self.parm[key]["oids"]]
                if self.model in _TWO_BYTE_COUNTERS:
                    oids = oids[:2]
                value = 0
                for a in reversed(oids):          # letzte Adresse ist das höchstwertige Byte
                    value = (value << 8) | cells[a]
                out[key] = round(value / self.parm[key]["divider"], 2)
        return out

    def info(self) -> dict:
        """Alles, was sich ohne Schreiben herausfinden lässt."""
        st = self.status()
        out = {
            "transport": self.transport, "target": self.target, "description": self.description,
            "model": self.model, "firmware": self.firmware(), "status": st.to_dict(),
            "details": {k: _jsonable(v) for k, v in st.details.items()},
        }
        if self.model:
            access = self.eeprom_access()
            out["eeprom"] = access
            if access == ACCESS_OPEN:
                out["waste_levels"] = self.waste_levels()
        return out

    def check_same_device(self, expected_serial: bytes) -> status_mod.Status:
        st = self.status()
        if not expected_serial or st.serial_raw != expected_serial:
            raise DeviceMismatchError("Es antwortet ein anderes Gerät (Seriennummer %s statt %s). Abgebrochen."
                                      % (st.serial or "?", _printable(bytes(expected_serial or b"").decode("latin-1")) or "?"))
        return st

    # ------------------------------------------------------------------ Temporärer Reset

    @staticmethod
    def temp_reset_payload(serial_raw: bytes) -> bytes:
        return b"\x01\x00" + hashlib.sha1(bytes(serial_raw)).digest()

    def temp_reset(self, execute: bool = False, expected_serial: Optional[str] = None) -> TempResetResult:
        """Epsons eingebauter temporärer Reset. Braucht nur die Seriennummer, kein Modell und keinen Schlüssel."""
        st = self.status()
        if not st.serial_raw:
            raise InkResetError("Der Drucker meldet keine Seriennummer, der temporäre Reset ist so nicht möglich.")
        if expected_serial is not None and st.serial != expected_serial:
            raise DeviceMismatchError("Erwartet war Seriennummer %s, es antwortet %s." % (expected_serial, st.serial))
        payload = self.temp_reset_payload(st.serial_raw)
        result = TempResetResult(sent=False, serial=st.serial or "", payload_hex=payload.hex(" "),
                                 reset_count_before=st.reset_count)
        if not execute:
            return result
        self.check_same_device(st.serial_raw)
        oid = self._epc.epctrl_snmp_oid("rw", payload)
        old_retries = getattr(self._epc, "retries", None)
        if self.transport == "network":
            self._epc.retries = 0       # nie zweimal senden: ging nur die Antwort verloren, wäre ein Reset verbraucht
        result.sent = True
        try:
            answer = self._epc.fetch_oid_values(oid, label="temp_reset")
        except TimeoutError as exc:
            raise UnclearResultError(
                "Der Drucker hat auf den temporären Reset nicht geantwortet. Ob er angekommen ist, ist unklar. "
                "Nicht sofort wiederholen und den Drucker nicht ausschalten: mit „status“ nachsehen, ob das Kissen „nicht voll“ meldet und sich der "
                "Reset-Zähler erhöht hat.") from exc
        finally:
            if self.transport == "network":
                self._epc.retries = old_retries
        value = answer[0][1] if answer else None
        if not isinstance(value, (bytes, bytearray)) or not value:
            raise UnclearResultError("Keine verwertbare Antwort auf den temporären Reset. Ob er gewirkt hat, ist unklar; "
                                     "bitte nicht sofort wiederholen.")
        value = bytes(value)
        m = re.search(rb"rw:[^;]*;", value)
        result.answer = _printable((m.group(0) if m else value).decode("latin-1"))
        if b"rw:" not in value or b":OK;" not in value:
            raise InkResetError("Der Drucker hat den temporären Reset abgelehnt (%s)." % result.answer)
        result.confirmed = True
        try:
            after = self.status()
            result.reset_count_after = after.reset_count
            result.boxes_after = [b.state_text for b in after.boxes]
        except InkResetError:
            pass
        return result

    # ------------------------------------------------------------------ Dauerhafter Reset und Wiederherstellen

    def full_reset(self, execute: bool = False, backup_dir: Optional[str] = None,
                   expected_serial: Optional[str] = None,
                   progress: Optional[Callable[[WriteStep], None]] = None) -> WriteResult:
        """Setzt die Zähler im EEPROM laut epson_print_conf zurück. Ohne ``execute`` nur der Plan."""
        plan_values = self.reset_plan_values()
        st = self.status()
        if not st.serial_raw:
            raise InkResetError("Der Drucker meldet keine Seriennummer; ohne sie schreibt InkReset nichts.")
        if expected_serial is not None and st.serial != expected_serial:
            raise DeviceMismatchError("Erwartet war Seriennummer %s, es antwortet %s." % (expected_serial, st.serial))
        current = self.read_cells(self.backup_addresses())
        steps = [WriteStep(a, current[a], v) for a, v in plan_values.items()]
        if not execute:
            return WriteResult(False, steps)
        if not backup_dir:
            raise BackupError("Ohne Backup-Ordner wird nichts geschrieben.")
        path = backup_mod.save(backup_dir, self.model, st.serial or "", current, "vor dauerhaftem Reset", self.target)
        self._write_all(st.serial_raw, steps, path, progress)
        return WriteResult(True, steps, path, self.waste_levels())

    def restore_plan(self, path: str) -> Tuple[backup_mod.Backup, List[WriteStep], status_mod.Status]:
        data = backup_mod.load(path, self.backup_addresses())
        st = self.status()
        if data.model.lower() != (self.model or "").lower():
            raise BackupError("Das Backup gehört zu Modell %s, verbunden ist %s." % (data.model, self.model))
        if data.serial != (st.serial or ""):
            raise BackupError("Das Backup stammt von einem anderen Gerät (Seriennummer %s, verbunden ist %s)."
                              % (data.serial, st.serial or "?"))
        current = self.read_cells(sorted(data.cells))
        steps = [WriteStep(a, current[a], v) for a, v in sorted(data.cells.items()) if current[a] != v]
        return data, steps, st

    def restore(self, path: str, execute: bool = False, backup_dir: Optional[str] = None,
                progress: Optional[Callable[[WriteStep], None]] = None) -> WriteResult:
        data, steps, st = self.restore_plan(path)
        if not execute or not steps:
            return WriteResult(False, steps)
        if not backup_dir:
            raise BackupError("Ohne Backup-Ordner wird nichts geschrieben.")
        snapshot = self.read_cells(self.backup_addresses())
        for s in steps:
            if snapshot[s.address] != s.old:
                raise InkResetError("Der Speicher hat sich seit der Prüfung geändert (Adresse %d). Nichts geschrieben."
                                    % s.address)
        snap = backup_mod.save(backup_dir, self.model, st.serial or "", snapshot,
                               "vor Wiederherstellung von %s" % path, self.target)
        self._write_all(st.serial_raw, steps, snap, progress)
        return WriteResult(True, steps, snap)

    def _write_all(self, serial_raw: bytes, steps: List[WriteStep], backup_file: str,
                   progress: Optional[Callable[[WriteStep], None]]) -> None:
        done = 0
        try:
            for s in steps:
                self.check_same_device(serial_raw)
                report: list = []
                if not self._epc.write_eeprom(s.address, s.new, label="inkreset", report=report):
                    raise InkResetError("Der Drucker hat das Schreiben von Adresse %d nicht bestätigt "
                                        "oder der zurückgelesene Wert stimmt nicht." % s.address)
                done += 1
                if progress:
                    progress(s)
        except (InkResetError, TimeoutError) as exc:
            unclear = " Ob Adresse %d noch geschrieben wurde, ist unklar." % steps[done].address if done < len(steps) else ""
            raise PartialWriteError(
                "%s\nAbgebrochen nach %d von %d Bytes.%s Den vorherigen Stand stellst du mit „restore %s“ wieder her."
                % (exc, done, len(steps), unclear, backup_file), done, len(steps), backup_file) from exc

    def _via(self) -> str:
        return "das Netzwerk" if self.transport == "network" else "USB"


def _printable(text: str, limit: int = 200) -> str:
    return "".join(c if c.isprintable() else " " for c in text).strip(" \0")[:limit]


def _jsonable(v):
    if isinstance(v, (bytes, bytearray)):
        return bytes(v).hex(" ")
    if isinstance(v, dict):
        return {str(k): _jsonable(x) for k, x in v.items()}
    if isinstance(v, (list, tuple)):
        return [_jsonable(x) for x in v]
    if isinstance(v, (str, int, float, bool)) or v is None:
        return v
    return str(v)
