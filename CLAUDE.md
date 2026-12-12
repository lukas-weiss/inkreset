# InkReset – Regeln für Claude

- Sprache: C# mit dem .NET SDK 10 (`global.json`), Laufzeit .NET 10. Kern `src/InkReset.Core` (`net10.0`, läuft auch
  unter Linux), Oberfläche `src/InkReset` (`net10.0-windows`, WinForms), Konsole `src/InkReset.Probe`. Warnungen gelten
  als Fehler. Bestehenden Code nicht auf Vorrat auf neue Sprachmittel umschreiben. Entscheidungen: ADR-009 bis 017.
- Pakete nur über `Directory.Packages.props` (zentrale Versionen); nach einer Änderung die `packages.lock.json`
  mitcommitten.
- Stil: Microsoft „C# Coding Conventions“ und „.NET Naming Guidelines“ (PascalCase für Typen und Member,
  camelCase für Parameter, Lokale und private Felder, Allman-Klammern, 4 Leerzeichen). Abweichung: private Felder
  ohne `_`, wie der bestehende Code. Regeln in `.editorconfig`, geprüft beim Bauen und mit `tools/lint.sh`
  (beheben mit `--fix`).
- Bauen und testen: `./build.sh` (unter WSL, in der CI Git Bash): `dotnet build`, Kern-Tests unter Linux, alle Tests
  unter Windows, `dotnet publish` nach `dist/`. Schnell zwischendurch: `dotnet build InkReset.slnx` und
  `dotnet test --project tests/InkReset.Tests`. Tests mit xUnit v3 in `tests/`. CI in `.github/workflows/ci.yml`
  (ADR-017; Linux: Build, Kern-Tests, Format, Schwachstellen, Python, shellcheck, Doku; Windows: `build.sh`), Updates
  über `.github/dependabot.yml`; Übersicht im README. Actions nur mit Commit-SHA und Versionskommentar einbinden.
- Jede Entscheidung zu Aufbau, Werkzeugen oder Abhängigkeiten als ADR in Kapitel 9, im selben PR wie die Umsetzung.
  Abgelöste ADRs bleiben stehen und bekommen den Status „Superseded by …“.
- epson-usb kommt von PyPI: Version und SHA-256 nur in `usb/requirements.txt` (ADR-014); der Build lädt das Wheel nach
  `obj/` und bricht ab, wenn der Hash nicht passt. Dieselbe Version in `python/pyproject.toml` und
  `python/requirements.txt` (ein Test prüft das). `usb/host.py` ist unser Teil. Beides wird in die exe eingebettet und
  im installierten Python aus dem Speicher geladen.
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
  Abhängigkeiten in `pyproject.toml`, festgeschrieben mit Hashes in `requirements.txt` (pip-compile, Befehl im Kopf
  der Datei); nach einer Änderung an `pyproject.toml` neu erzeugen.
  `python/inkreset_epc/_vendor/` nie von Hand ändern (Prüfsummen in `UPSTREAM.md`). Auch hier am echten Drucker
  nur lesen: `status`, `info`, `levels`, Probeläufe ohne `--execute`.
- Remote `origin` ist `lukas-weiss/inkreset` auf GitHub (privat, seit 12.12.2026). Keine weiteren Remotes einrichten,
  keine GitHub-Repos anlegen; GitHub Pages nur auf ausdrücklichen Wunsch (macht die Seite öffentlich).
- Architektur: `docs/arc42/` (AsciiDoc, C4-PlantUML aus der PlantUML-Standardbibliothek, kein `!include` aus dem
  Netz). Bei Änderungen an Aufbau, Abläufen oder Entscheidungen das passende Kapitel bzw. einen ADR in Kapitel 9
  nachziehen; bauen und prüfen mit `tools/docs.sh` (Docker).
