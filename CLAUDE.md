# InkReset – Regeln für Claude

- Sprache: C# 5 für das in Windows eingebaute `csc.exe` (.NET Framework 4.x). Kein `$"…"`, kein `?.`, kein `nameof`,
  keine Ausdrucksrümpfe (`=>` bei Membern). Warnungen gelten als Fehler.
- Bauen und testen: `./build.sh` (unter WSL). Er baut Icon, Probe, Tests und GUI und führt die Unit-Tests aus.
- Am echten Drucker nur lesen. Nie einen Reset, Schreibbefehl oder Wiederherstellen auslösen. Das macht der Nutzer
  selbst über die GUI. Lesend testen geht mit `dist/InkResetProbe.exe <ip> [--info]` und `--discover`.
- Screenshots nur vom App-Fenster: `tools/screenshot.ps1` (PrintWindow), nie den ganzen Bildschirm aufnehmen.
  Gestartete Instanzen danach schließen.
- Oberfläche auf Deutsch, Du-Form, für Laien verständlich. Hell und Dunkel prüfen (`--theme dark|light`).
- Kein Remote einrichten, kein GitHub-Repo anlegen.
