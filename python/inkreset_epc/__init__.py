"""InkReset-Wrapper um epson_print_conf: Tintenkissen-Zähler von Epson-Druckern sicher lesen und zurücksetzen."""

__version__ = "0.1.0"

from .errors import (BackupError, DeviceMismatchError, InkResetError, LockedError, NoAnswerError,  # noqa: E402,F401
                     PartialWriteError, UnclearResultError, UnknownModelError)
from .printer import Printer, TempResetResult, WriteResult, WriteStep  # noqa: E402,F401
