# InkReset – Regeln für Claude

- Sprache: C# mit dem .NET SDK 10 (`global.json`), Laufzeit .NET 10. Oberfläche `src/InkReset` (`net10.0-windows`,
  WinForms), Konsole `src/InkReset.Probe`. Warnungen gelten als Fehler. Bestehenden Code nicht auf Vorrat auf neue
  Sprachmittel umschreiben. Entscheidungen: ADR-009 bis 022.
- Modularer Monolith (ADR-021): fünf Module als Projekte unter `src/` (`net10.0`, laufen auch unter Linux), je mit
  Namespace `InkReset.<Modul>`: Shared (Lang, DataFolder), Transport (SNMP, USB), Printers (Modelle, `EpsonPrinter`,
  Simulator), History (`HistoryLog`), Maintenance (`MaintenanceService`, `WriteGuard`, Backups). Abhängigkeiten nur wie
  in der Tabelle in ADR-021 (`ModularityTests` prüft sie); keine neue ohne ADR. Neue Typen `internal`, solange kein
  anderes Modul sie braucht. Schreiben nur über `MaintenanceService`; die Oberfläche fragt und zeigt an, Abläufe gehören
  nach Maintenance. Maintenance kennt History nicht, verbunden wird in der Oberfläche (`HistoryRecorder`).
- Pakete nur über `Directory.Packages.props` (zentrale Versionen); nach einer Änderung die `packages.lock.json`
  mitcommitten. Werkzeuge (dotnet tools) nur über `.config/dotnet-tools.json` (dort findet sie Dependabot).
- Stil: Microsoft „C# Coding Conventions“ und „.NET Naming Guidelines“ (PascalCase für Typen und Member,
  camelCase für Parameter, Lokale und private Felder, Allman-Klammern, 4 Leerzeichen). Abweichung: private Felder
  ohne `_`, wie der bestehende Code. Regeln in `.editorconfig`, geprüft beim Bauen und mit `tools/lint.sh`
  (beheben mit `--fix`).
- Bauen und testen: `./build.sh` (unter WSL, in der CI Git Bash): `dotnet build`, Modul-Tests unter Linux, alle Tests
  unter Windows, `dotnet publish` nach `dist/`. Schnell zwischendurch: `dotnet build InkReset.slnx` und
  `dotnet test --project tests/InkReset.Tests`. Tests mit xUnit v3 in `tests/`. CI in `.github/workflows/ci.yml`
  (ADR-017; Linux: Build, Modul-Tests, Format, Schwachstellen, SBOM, shellcheck, Doku, SAST; Windows: `build.sh`),
  Updates über `.github/dependabot.yml`; Übersicht im README. Actions nur mit Commit-SHA und Versionskommentar einbinden.
- SAST (ADR-026): `tools/semgrep.sh` (Semgrep CE mit Docker, wie in der CI) und CodeQL nur in der CI; jeder Fund lässt
  die CI scheitern. Funde beheben, nicht wegdrücken; ein Fehlalarm nur mit Begründung (`nosemgrep: <regel> - <grund>`
  bzw. `query-filters` in `.github/codeql/codeql-config.yml`).
- Releases (ADR-025): ein Tag `vX.Y.Z` auf `main` startet `.github/workflows/release.yml` (prüft Tag und grüne CI, baut
  mit `INKRESET_VERSION`, erzeugt die SBOM mit `tools/sbom.sh`, legt einen Release-Entwurf mit ZIP, SBOM,
  `SHA256SUMS.txt` und Nachweisen an). Tags setzen
  und Entwürfe veröffentlichen macht nur der Nutzer; nie selbst taggen oder ein Release anlegen.
- Jede Entscheidung zu Aufbau, Werkzeugen oder Abhängigkeiten als ADR in Kapitel 9, im selben PR wie die Umsetzung.
  Abgelöste ADRs bleiben stehen und bekommen den Status „Superseded by …“.
- Kein Python (ADR-019). USB nur über WinUSB in C# (`UsbWinUsb.cs`, D4 portiert aus epson-usb, MIT, Lizenz in
  `src/InkReset.Transport/Licenses/`). Modell-Liste aus epson_print_conf als Daten in `src/InkReset.Printers/Models/`
  (EUPL-1.2, Lizenz in `src/InkReset.Printers/Licenses/`):
  ungeprüfte Community-Werte, nie zum Schreiben; geschrieben wird nur mit `PrinterModel.Known` (`Tested = true`).
- Schutz gegen einen kaputten Drucker (ADR-020) nicht aufweichen: schreibbare Adressen nur fest im Code
  (`WritableAddresses`), Kennbytes nie schreiben, echter Lauf nur mit Freigabe aus dem Probelauf (`WriteGuard`, `MaintenanceService`),
  gestörte USB-Sitzung bleibt gesperrt. Neue Reset-Werte nur aus einer Messung am echten Gerät, nie aus epson_print_conf. Ausnahme ADR-022: die Werte des ET-4800
  für 52 bis 55 und 255 stammen aus epson_print_conf und wurden am Gerät Schritt für Schritt eingegrenzt und bestätigt.
- Am echten Drucker nur lesen. Nie einen Reset, Schreibbefehl oder Wiederherstellen auslösen. Das macht der Nutzer
  selbst über die GUI. Lesend testen geht mit `dist/InkResetProbe.exe <ip>|usb [--info|--plan|--dump[=von-bis]]`, `--discover` und `--version` (`--plan` = Pflicht-Probelauf, `--dump` = EEPROM-Abbild, beides nur lesend).
- Screenshots nur vom App-Fenster: `tools/screenshot.ps1` (PrintWindow), nie den ganzen Bildschirm aufnehmen.
  Gestartete Instanzen danach schließen. Die exe vorher in den Windows-Temp-Ordner kopieren (frisch gebaut über
  `\\wsl.localhost\…` hängt der Start oft) und jeden Aufruf mit `timeout` begrenzen. `--accept-risk` überspringt den
  Haftungsausschluss beim Start. Für Screenshots verbundener Zustände den Simulator nehmen statt des echten Druckers:
  `--fake-printer [locked] --autoconnect [--no-dry-run]` (Daten dann in `%TEMP%\InkReset-Simulator`).
- Englisch: Dokumentation (README-Dateien, `docs/` arc42), Code-Kommentare, Commit-Nachrichten, PR-Titel und
  -Beschreibungen. Bestehende deutsche Kommentare nicht auf Vorrat übersetzen, neue und geänderte auf Englisch.
  Ausnahme: die Anleitung gibt es auf Deutsch und Englisch (`docs/guide/de`, `docs/guide/en`); beide gemeinsam
  ändern. Deutsch bleiben Hilfe in der App, `CLAUDE.md` und `.claude/agents/`; die Oberfläche ist zweisprachig.
- Oberfläche auf Deutsch (Du-Form) und Englisch, für Laien verständlich. Jeder sichtbare Text als Paar
  `Lang.T("Deutsch", "English")`; nie nur eine Sprache. Aktion und Ergebnis im Verlauf bleiben deutsch gespeichert
  (`HistoryLog.TempReset` usw.), angezeigt über `HistoryLog.Show`. Hell und Dunkel sowie beide Sprachen prüfen
  (`--theme dark|light`, `--lang de|en`).
- Remote `origin` ist `lukas-weiss/inkreset` auf GitHub (öffentlich seit 13.12.2026). Keine weiteren Remotes einrichten,
  keine GitHub-Repos anlegen. Die Doku geht bei jedem Push auf `main` nach GitHub Pages (ADR-024); alles im Repo ist
  öffentlich, also keine Gerätedaten (Seriennummer, MAC, IP) committen.
- Lizenz EUPL-1.2 (`LICENSE`, ADR-023). Jede neue Quelldatei (`.cs`, `.sh`, `.ps1`) beginnt mit
  `SPDX-License-Identifier: EUPL-1.2` und `SPDX-FileCopyrightText: 2026 Lukas Weiß`.
- Architektur: `docs/arc42/` (AsciiDoc, C4-PlantUML aus der PlantUML-Standardbibliothek, kein `!include` aus dem
  Netz). Bei Änderungen an Aufbau, Abläufen oder Entscheidungen das passende Kapitel bzw. einen ADR in Kapitel 9
  nachziehen; bauen und prüfen mit `tools/docs.sh` (Docker).
