"""Fehlerarten des Wrappers. Jede hat einen eigenen Exit-Code für die Kommandozeile."""


class InkResetError(Exception):
    """Allgemeiner Fehler, nichts Unklares am Drucker passiert."""

    exit_code = 1


class NoAnswerError(InkResetError):
    """Der Drucker antwortet nicht (aus, falsche Adresse, Kabel)."""

    exit_code = 1


class UnknownModelError(InkResetError):
    """Modell nicht erkannt oder nicht in der Bibliothek."""

    exit_code = 2


class LockedError(InkResetError):
    """Die Firmware sperrt den Speicher (EEPROM) über diesen Weg."""

    exit_code = 3


class UnclearResultError(InkResetError):
    """Ein Befehl wurde gesendet, aber ob er gewirkt hat, ist offen. Nicht einfach wiederholen."""

    exit_code = 4


class DeviceMismatchError(InkResetError):
    """Es antwortet ein anderes Gerät als erwartet (andere Seriennummer)."""

    exit_code = 5


class PartialWriteError(InkResetError):
    """Schreiben mittendrin abgebrochen. Die Meldung nennt das Backup zum Zurückschreiben."""

    exit_code = 6

    def __init__(self, message, done, total, backup_file):
        super().__init__(message)
        self.done = done
        self.total = total
        self.backup_file = backup_file


class BackupError(InkResetError):
    """Backup-Datei ungültig, unpassend oder nicht schreibbar."""

    exit_code = 7
