# inkreset-epc

Python-Wrapper um [epson_print_conf](https://github.com/Ircama/epson_print_conf) mit denselben Schutzregeln wie die
Windows-App. Er kann zusätzlich **USB**, das ist der Weg, wenn die Firmware den Speicher über WLAN sperrt.

- Alles, was den Drucker verändert, ist ein Probelauf, solange `--execute` fehlt.
- Mit `--execute` muss die Seriennummer eingetippt werden (oder `--serial … --yes`).
- Der temporäre Reset wird genau einmal gesendet, nie wiederholt. Bleibt die Antwort aus, meldet er „unklar“.
- Vor dem dauerhaften Reset und vor dem Wiederherstellen wird gesichert, vor jedem Byte die Seriennummer geprüft
  und jedes Byte zurückgelesen.
- Backups: JSON in `~/Documents/InkReset`. Backups der Windows-App (`.txt`) lassen sich ebenfalls zurückschreiben.

```
inkreset-epc --host 192.168.178.37 status      # nur lesen
inkreset-epc --host 192.168.178.37 info --json
inkreset-epc --usb info
inkreset-epc --usb temp-reset                  # Probelauf
inkreset-epc --usb reset --execute             # mit Backup, fragt nach der Seriennummer
inkreset-epc --usb restore <backup> --execute
inkreset-epc --help                            # alle Befehle und Exit-Codes
```

Ohne Installation: `python -m inkreset_epc …` im Ordner `python/`.

## Entwicklung

- `./test.sh` legt `.venv` mit den Versionen aus `pyproject.toml` an und führt die Tests aus. Sie laufen gegen den
  Fake-Drucker aus `epson-usb` (echtes Protokoll, über USB mit D4-Framing) und brauchen kein Gerät.
- `inkreset_epc/_vendor/` enthält die Bibliothek unverändert mit Lizenz (EUPL-1.2). Stand und Prüfsummen stehen
  in `UPSTREAM.md`; `tests/test_vendor.py` schlägt an, wenn sich die Dateien ändern.
- USB unter Windows braucht ein Windows-Python (unter WSL ist kein USB durchgereicht).
