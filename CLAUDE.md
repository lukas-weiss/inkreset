# InkReset – Regeln für Claude

- Sprache: C# 5 für das in Windows eingebaute `csc.exe` (.NET Framework 4.x). Kein `$"…"`, kein `?.`, kein `nameof`,
  keine Ausdrucksrümpfe (`=>` bei Membern). Warnungen gelten als Fehler.
- Bauen und testen: `./build.sh` (unter WSL). Er baut Icon, Probe, Tests und GUI und führt die Unit-Tests aus.
- `usb/epson_usb/` ist die Library epson-usb, unverändert; nie von Hand ändern (Prüfsummen in `UPSTREAM.md`).
  `usb/host.py` ist unser Teil. Beides wird in die exe eingebettet und im installierten Python aus dem Speicher geladen.
- Am echten Drucker nur lesen. Nie einen Reset, Schreibbefehl oder Wiederherstellen auslösen. Das macht der Nutzer
  selbst über die GUI. Lesend testen geht mit `dist/InkResetProbe.exe <ip> [--info]` und `--discover`.
- Screenshots nur vom App-Fenster: `tools/screenshot.ps1` (PrintWindow), nie den ganzen Bildschirm aufnehmen.
  Gestartete Instanzen danach schließen.
- Oberfläche auf Deutsch, Du-Form, für Laien verständlich. Hell und Dunkel prüfen (`--theme dark|light`).
- `python/`: Wrapper um epson_print_conf (Python 3.9+). Tests mit `python/test.sh`, nur gegen den Fake-Drucker.
  `python/inkreset_epc/_vendor/` nie von Hand ändern (Prüfsummen in `UPSTREAM.md`). Auch hier am echten Drucker
  nur lesen: `status`, `info`, `levels`, Probeläufe ohne `--execute`.
- Kein Remote einrichten, kein GitHub-Repo anlegen.
