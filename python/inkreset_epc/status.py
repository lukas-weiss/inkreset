"""Statusblock (@BDC ST2) des Druckers.

Die Bibliothek dekodiert den Block zu Texten. Für Entscheidungen (Seriennummer für den Reset, Zustand der
Tintenkissen, Zahl der bisherigen Resets) liest dieser Parser die Rohwerte selbst und prüft jede Länge. Die
Texte der Bibliothek hängen zusätzlich unter ``details``.
"""
from __future__ import annotations

from dataclasses import dataclass, field
from typing import Dict, List, Optional

HEADER = b"@BDC ST2\r\n"

STATE_NAMES = {
    0x00: "Fehler", 0x01: "Selbstdruck", 0x02: "Beschäftigt", 0x03: "Wartet", 0x04: "Bereit",
    0x05: "Pausiert", 0x07: "Reinigung", 0x08: "Auslieferungszustand", 0x0A: "Fährt herunter",
    0x0F: "Düsentest", 0x11: "Lädt",
}

ERROR_NAMES = {
    0x00: "Schwerer Fehler", 0x01: "Andere Schnittstelle gewählt", 0x02: "Abdeckung offen",
    0x04: "Papierstau", 0x05: "Tinte leer", 0x06: "Papier leer", 0x0C: "Papiergröße oder -art falsch",
    0x10: "Tintenkissen voll (Zähler übergelaufen)", 0x11: "Warte auf Rückkehr aus der Abreißposition",
    0x12: "Doppelzufuhr", 0x1A: "Tintenabdeckung offen", 0x22: "Kein Wartungstank",
    0x25: "Rückwärtige Abdeckung offen", 0x2C: "Tintenpatronen-Überlauf", 0x33: "Erstbefüllung nicht möglich",
    0x36: "Abdeckung der Wartungsbox offen", 0x41: "Wartung erforderlich", 0x47: "Drucken gesperrt",
    0x4A: "Wartungsbox fast voll", 0x4B: "Treiber passt nicht",
}

BOX_STATES = {0: "nicht voll", 1: "fast voll", 2: "voll"}


@dataclass
class Box:
    """Ein Tintenkissen (Wartungsbox) laut Statusblock."""

    index: int
    state: int
    reset_count: Optional[int] = None   # bereits ausgeführte temporäre Resets, falls gemeldet

    @property
    def state_text(self) -> str:
        return BOX_STATES.get(self.state, "unbekannt (%d)" % self.state)

    @property
    def full(self) -> bool:
        return self.state >= 2


@dataclass
class Status:
    valid: bool = False
    state: Optional[int] = None
    error: Optional[int] = None
    serial_raw: Optional[bytes] = None     # genau wie gemeldet, Eingabe für den rw-Hash
    boxes: List[Box] = field(default_factory=list)
    inks: Dict[str, int] = field(default_factory=dict)
    details: Dict[str, object] = field(default_factory=dict)

    @property
    def serial(self) -> Optional[str]:
        """Seriennummer zur Anzeige: nur druckbare Zeichen, ohne Füllbytes."""
        if self.serial_raw is None:
            return None
        text = self.serial_raw.decode("latin-1")
        return "".join(c if c.isprintable() else " " for c in text).strip(" \0")[:64]

    @property
    def state_text(self) -> str:
        if self.state is None:
            return "unbekannt"
        return STATE_NAMES.get(self.state, "unbekannt (0x%02X)" % self.state)

    @property
    def error_text(self) -> Optional[str]:
        if self.error is None:
            return None
        return ERROR_NAMES.get(self.error, "Fehler 0x%02X" % self.error)

    @property
    def reset_count(self) -> Optional[int]:
        """Summe der gemeldeten temporären Resets aller Kissen, None wenn nicht gemeldet."""
        counts = [b.reset_count for b in self.boxes if b.reset_count is not None]
        return sum(counts) if counts else None

    @property
    def any_full(self) -> bool:
        return any(b.full for b in self.boxes)

    def to_dict(self) -> dict:
        return {
            "valid": self.valid,
            "state": self.state, "state_text": self.state_text,
            "error": self.error, "error_text": self.error_text,
            "serial": self.serial,
            "boxes": [{"index": b.index, "state": b.state, "state_text": b.state_text,
                       "reset_count": b.reset_count} for b in self.boxes],
            "inks": dict(self.inks),
            "reset_count": self.reset_count,
        }


INK_NAMES = {0x01: "Schwarz", 0x03: "Cyan", 0x04: "Magenta", 0x05: "Gelb", 0x06: "Hell-Cyan",
             0x07: "Hell-Magenta", 0x0A: "Hellschwarz", 0x0B: "Mattschwarz"}


def parse(data: Optional[bytes]) -> Status:
    """Liest einen Statusblock. Wirft nie; ein kaputter Block ergibt ``valid=False``."""
    st = Status()
    if not data:
        return st
    data = bytes(data)
    start = data.find(HEADER)
    if start < 0 or len(data) < start + len(HEADER) + 2:
        return st
    p = start + len(HEADER)
    length = data[p] | (data[p + 1] << 8)
    p += 2
    end = min(len(data), p + length)
    while p + 2 <= end:
        typ, n = data[p], data[p + 1]
        p += 2
        if p + n > end:
            break
        item = data[p:p + n]
        p += n
        if typ == 0x01 and n >= 1:
            st.state = item[0]
        elif typ == 0x02 and n >= 1:
            st.error = item[0]
        elif typ == 0x40:
            st.serial_raw = item
        elif typ == 0x0F and n >= 1:
            step = item[0]
            if step >= 3:
                for i in range(1, n - step + 1, step):
                    colour = item[i]
                    name = INK_NAMES.get(colour, "Farbe 0x%02X" % colour)
                    st.inks[name] = item[i + 2]
        elif typ == 0x37 and n >= 1:
            step = item[0]
            st.boxes = []
            if step in (1, 2):
                for k, i in enumerate(range(1, n - step + 1, step), start=1):
                    st.boxes.append(Box(k, item[i], item[i + 1] if step == 2 else None))
    st.valid = st.state is not None or st.serial_raw is not None
    return st
