# InkReset – Regeln für Claude

- Sprache: C# 5 für das in Windows eingebaute `csc.exe` (.NET Framework 4.x). Kein `$"…"`, kein `?.`, kein `nameof`,
  keine Ausdrucksrümpfe (`=>` bei Membern). Warnungen gelten als Fehler.
- Stil: Microsoft „C# Coding Conventions“ und „.NET Naming Guidelines“ (PascalCase für Typen und Member,
  camelCase für Parameter, Lokale und private Felder, Allman-Klammern, 4 Leerzeichen), soweit C# 5 sie zulässt.
  Abweichung: private Felder ohne `_`, wie der bestehende Code. Regeln in `.editorconfig`, Prüfung mit
  `tools/lint.sh` (beheben mit `--fix`); braucht das .NET SDK 10 in WSL, siehe README „Code style, linting and formatting“.
- Bauen und testen: `./build.sh` (unter WSL, in der CI Git Bash). Er baut Icon, Probe, Tests und GUI und führt die
  Unit-Tests aus. CI in `.github/workflows/ci.yml` (Build, Lint, Python, shellcheck, Doku); Übersicht im README.
- `usb/epson_usb/` ist die Library epson-usb, unverändert; nie von Hand ändern (Prüfsummen in `UPSTREAM.md`).
  `usb/host.py` ist unser Teil. Beides wird in die exe eingebettet und im installierten Python aus dem Speicher geladen.
- Am echten Drucker nur lesen. Nie einen Reset, Schreibbefehl oder Wiederherstellen auslösen. Das macht der Nutzer
  selbst über die GUI. Lesend testen geht mit `dist/InkResetProbe.exe <ip> [--info]` und `--discover`.
- Screenshots nur vom App-Fenster: `tools/screenshot.ps1` (PrintWindow), nie den ganzen Bildschirm aufnehmen.
  Gestartete Instanzen danach schließen. Die exe vorher in den Windows-Temp-Ordner kopieren (frisch gebaut über
  `\\wsl.localhost\…` hängt der Start oft) und jeden Aufruf mit `timeout` begrenzen. `--accept-risk` überspringt den
  Haftungsausschluss beim Start. Für Screenshots verbundener Zustände den Simulator nehmen statt des echten Druckers:
  `--fake-printer [locked] --autoconnect [--no-dry-run]` (Daten dann in `%TEMP%\InkReset-Simulator`).
- Dokumentation auf Englisch: README-Dateien, `docs/` (arc42), `UPSTREAM.md`. Ausnahme: die Anleitung gibt es auf Deutsch
  und Englisch (`docs/guide/de`, `docs/guide/en`); beide gemeinsam ändern. Deutsch bleiben Oberfläche, Hilfe in der
  App, Ausgaben des Python-Werkzeugs, Code-Kommentare, Commit-Nachrichten, `CLAUDE.md` und `.claude/agents/`.
- Oberfläche auf Deutsch (Du-Form) und Englisch, für Laien verständlich. Jeder sichtbare Text als Paar
  `Lang.T("Deutsch", "English")`; nie nur eine Sprache. Aktion und Ergebnis im Verlauf bleiben deutsch gespeichert
  (`History.TempReset` usw.), angezeigt über `History.Show`. Hell und Dunkel sowie beide Sprachen prüfen
  (`--theme dark|light`, `--lang de|en`).
- `python/`: Wrapper um epson_print_conf (Python 3.9+). Tests mit `python/test.sh`, nur gegen den Fake-Drucker.
  `python/inkreset_epc/_vendor/` nie von Hand ändern (Prüfsummen in `UPSTREAM.md`). Auch hier am echten Drucker
  nur lesen: `status`, `info`, `levels`, Probeläufe ohne `--execute`.
- Kein Remote einrichten, kein GitHub-Repo anlegen.
- Architektur: `docs/arc42/` (AsciiDoc, C4-PlantUML aus der PlantUML-Standardbibliothek, kein `!include` aus dem
  Netz). Bei Änderungen an Aufbau, Abläufen oder Entscheidungen das passende Kapitel bzw. einen ADR in Kapitel 9
  nachziehen; bauen und prüfen mit `tools/docs.sh` (Docker).
