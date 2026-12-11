# inkreset-epc

Python wrapper around [epson_print_conf](https://github.com/Ircama/epson_print_conf) with the same safety rules as the
Windows app. It additionally supports **USB**, which is the way to go when the firmware locks the memory over Wi-Fi.

- Everything that changes the printer is a dry run as long as `--execute` is missing.
- With `--execute` the serial number has to be typed in (or `--serial … --yes`).
- The temporary reset is sent exactly once and never repeated. If no answer arrives, it reports "unclear".
- Before the permanent reset and before restoring, a backup is made, the serial number is checked before every byte
  and every byte is read back.
- Backups: JSON in `~/Documents/InkReset`. Backups of the Windows app (`.txt`) can be written back as well.

```
inkreset-epc --host 192.168.178.37 status      # read only
inkreset-epc --host 192.168.178.37 info --json
inkreset-epc --usb info
inkreset-epc --usb temp-reset                  # dry run
inkreset-epc --usb reset --execute             # with backup, asks for the serial number
inkreset-epc --usb restore <backup> --execute
inkreset-epc --help                            # all commands and exit codes
```

Without installing: `python -m inkreset_epc …` in the `python/` folder.

The command-line output is in German, like the Windows app.

## Development

- `./test.sh` creates `.venv` from `requirements.txt` (all dependencies pinned with SHA-256, installed with
  `--require-hashes`) and runs the tests; it recreates `.venv` when the lock file changes. After changing
  `pyproject.toml`, regenerate the lock file with the `pip-compile` command from its header (pip-tools). They run against the fake
  printer from `epson-usb` (real protocol, over USB with D4 framing) and need no device.
- `inkreset_epc/_vendor/` contains the library unmodified, with its licence (EUPL-1.2). Version and checksums are in
  `UPSTREAM.md`; `tests/test_vendor.py` fails if the files change.
- USB on Windows needs a Windows Python (USB is not passed through to WSL).
