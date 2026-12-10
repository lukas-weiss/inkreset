# InkReset

> [!WARNING]
> **Nutzung auf eigene Gefahr.** InkReset ist ein privates, inoffizielles Werkzeug und stammt nicht von Epson.
> Ein Reset greift in den Speicher des Druckers ein. Dabei kann etwas schiefgehen: Im schlimmsten Fall startet der
> Drucker nicht mehr oder lässt sich gar nicht mehr benutzen („Brick“). Es gibt **keine Garantie**, dass InkReset
> funktioniert oder den Drucker nicht beschädigt; getestet wurde nur ein ET-4800 mit einer bestimmten Firmware.
> Wer den Zähler zurücksetzt, ohne die Tintenkissen zu tauschen, riskiert auslaufende Tinte. Ein solcher Eingriff
> kann die Garantie oder Gewährleistung bei Epson oder beim Händler gefährden. Soweit gesetzlich zulässig, haftet
> der Autor nicht für Schäden am Drucker, Datenverlust oder Folgeschäden.
>
> Die App zeigt diesen Hinweis bei jedem Start und startet erst, wenn man ihn bestätigt.

Windows-Programm (C# / WinForms, .NET Framework 4.x) zum Auslesen und Zurücksetzen der Tintenkissen-Zähler
von Epson-Druckern über das Netzwerk (SNMP) oder über USB. Getestet mit einem EcoTank ET-4800 (Firmware XD13Q2).

- **Druckerauswahl**: übernimmt die in Windows eingerichteten Epson-Drucker. „Im Netz suchen“ fragt alle Adressen
  der eigenen IPv4-Netze per SNMP. Eine IP-Adresse kann auch von Hand eingetragen werden.
- **Probelauf** ist standardmäßig an: Dann wird nur gelesen und angezeigt, was gesendet würde.
- **Temporärer Reset**: Epsons eingebauter Befehl `rw` (SHA-1 der Seriennummer). Er geht auch bei Firmware,
  die das EEPROM sperrt, ändert das EEPROM aber nicht und gilt nur bis zum nächsten Ausschalten des Druckers.
  Am ET-4800 (XD13Q2) am 04.12.2026 erfolgreich ausgeführt.
- **USB**: Ist Python ab 3.9 installiert, gibt es in der Druckerauswahl „USB-Kabel“. Die Library
  [epson-usb](https://pypi.org/project/epson-usb/) (MIT, unverändert in `usb/epson_usb`) und `usb/host.py` stecken als
  Ressourcen in `InkReset.exe`. InkReset startet `python -I` und lädt beides über stdin direkt in den Speicher: nichts
  wird entpackt, installiert oder abgelegt. `host.py` überträgt nur die Befehle, alle Schutzregeln bleiben in InkReset.
- **Verlauf und Backups** liegen im Ordner `InkReset-Daten` neben `InkReset.exe` (portabel); darf dort nicht geschrieben
  werden (oder gibt es `Dokumente\InkReset` schon), unter `Dokumente\InkReset`. Lesen und Schreiben nutzen immer
  denselben Ordner. Angelegt wird er erst beim ersten echten Reset oder Backup. Der Verlauf
  ist eine SQLite-Datenbank (`verlauf.db`, Windows-eigenes `winsqlite3.dll` per P/Invoke) mit eigener Seite „Verlauf“.
- **Druckerinfos**: alles, was der Drucker per SNMP und im Statusblock meldet, zum Kopieren oder Speichern.
- **Hilfe** im Programm erklärt die Abläufe und warum ein dauerhafter Reset über WLAN gesperrt sein kann.
- Das Design folgt Windows (hell/dunkel, Akzentfarbe, hoher Kontrast) und wechselt zur Laufzeit mit.

## Bauen

Unter WSL: `./build.sh`. Das Skript nutzt das in Windows eingebaute `csc.exe`, ein SDK ist nicht nötig.
Ergebnis in `dist/`: `InkReset.exe` (GUI), `InkResetProbe.exe` (Konsole, liest nur) und das Icon.
Danach kopiert `build.sh` beide exe nach `%USERPROFILE%\InkReset\`; von dort starten. Aus `\\wsl.localhost\…` fragt
Windows bei jedem Start nach, weil es den Pfad wie ein Netzlaufwerk behandelt. Anderes Ziel: `INKRESET_APP_DIR=<pfad>`,
abschalten mit `INKRESET_APP_DIR=-`. Der Ordner `InkReset-Daten` dort bleibt unberührt.
Der Ende-zu-Ende-Test für USB läuft über das installierte Python und den Mock-Drucker von epson-usb
(ohne Python wird er übersprungen).
Der Build führt die Unit-Tests aus `tests/Tests.cs` aus (eigener kleiner Test-Runner, ohne Framework, ohne Drucker
und ohne Netzwerk) und bricht ab, wenn einer fehlschlägt.

Schalter für Tests: `--accept-risk` (überspringt den Haftungsausschluss beim Start), `InkReset.exe --autoconnect`, `--page-info`, `--page-history` (mit `--open-latest`), `--page-help`, `--theme dark|light`.
`InkResetProbe.exe <ip>|usb`, `<ip>|usb --info` und `--discover`.

Geräte-Daten (Seriennummer, MAC, IP) erscheinen im Protokoll, in der Zwischenablage und in gespeicherten Info-Dateien. Sie verlassen den Rechner nur, wenn man sie selbst weitergibt.
`tools/screenshot.ps1` rendert nur das InkReset-Fenster (per `PrintWindow`) in eine PNG-Datei.

## Toolchain und CI

| Was | Werkzeug | Wo |
|---|---|---|
| Bauen und Unit-Tests | `./build.sh` mit dem in Windows eingebauten `csc.exe` (C# 5) | WSL; in der CI Git Bash auf Windows |
| Code-Stil | `tools/lint.sh` (`dotnet format`, .NET SDK 10, Regeln in `.editorconfig`) | WSL, CI |
| Python-Werkzeug | `python/test.sh` (pytest gegen den Fake-Drucker) | WSL, CI |
| Shell-Skripte | shellcheck | CI (lokal z. B. `docker run --rm -v "$PWD:/mnt" -w /mnt koalaman/shellcheck:stable build.sh tools/*.sh python/test.sh`) |
| Architekturdoku | `tools/docs.sh` (Asciidoctor + C4-PlantUML im Docker-Image) | WSL mit Docker, CI |
| Oberfläche | `tools/screenshot.ps1` (nur das App-Fenster) | Windows, von Hand oder Agent `ulla-ux` |

`.github/workflows/ci.yml` führt alles außer den Screenshots bei jedem Push auf `main` und bei Pull Requests aus.
Die CI läuft, sobald es ein GitHub-Repo gibt; bis dahin ist sie nur vorbereitet.

## Code-Stil, Linting und Formatierung

Stil nach den Microsoft „C# Coding Conventions“ und „.NET Naming Guidelines“, soweit C# 5 sie zulässt. Abweichungen:
private Felder ohne `_` (camelCase wie im bestehenden Code), `private static readonly` ohne `s_` in PascalCase, und
kurze Objekt-Initialisierer dürfen mehrere Eigenschaften in einer Zeile haben. Die Regeln stehen in `.editorconfig`.

Prüfen: `tools/lint.sh`, beheben: `tools/lint.sh --fix`. Das Skript ruft `dotnet format` für
`tools/lint/InkReset.Lint.csproj` auf. Dieses Projekt dient nur der Prüfung; gebaut wird weiter mit `csc.exe`.

**Warum das .NET SDK, obwohl `csc.exe` reicht?** Der eingebaute Compiler kann C# 5 bauen, aber weder formatieren noch
Stilregeln prüfen. `dotnet format` und die Roslyn-Analyzer gibt es nur mit dem .NET SDK. Das SDK läuft nur zum
Prüfen, es baut die exe nicht und landet nicht darin; Anwender brauchen es nie.

**Warum in WSL und nicht unter Windows?** `build.sh` und alle Werkzeuge laufen ohnehin in WSL, und Windows bleibt
unverändert. Das Hilfsprojekt zielt auf `net48` und holt die Referenz-Assemblies von .NET Framework 4.8 (auch
WinForms) über das NuGet-Paket `Microsoft.NETFramework.ReferenceAssemblies`. Damit kann das SDK unter Linux den Code
vollständig analysieren, ohne ihn auszuführen. Mit `LangVersion 5` meldet der Compiler zusätzlich jede Syntax, die
`csc.exe` nicht kennt.

**Warum .NET SDK 10?** Installation: `sudo apt install dotnet-sdk-10.0` (Stand 10.12.2026).

- .NET 10 ist eine LTS-Version (erschienen November 2025, Support bis November 2028).
- Ubuntu 24.04 liefert sie im eigenen Archiv (`noble-updates`) mit. Sicherheitsupdates kommen dann mit den normalen
  `apt`-Updates, ohne zusätzliche Paketquelle von Microsoft und ohne Skript, das man von Hand aktuell halten muss.
- .NET 11 (November 2026) ist eine STS-Version und für Ubuntu 24.04 noch nicht im Archiv. Für `dotnet format` bringt
  sie hier nichts: Wir prüfen C# 5 gegen .NET Framework 4.8, neue Sprach- und Laufzeitfunktionen nutzen wir nicht.
- Wechsel auf die nächste LTS (.NET 12, voraussichtlich November 2027) spätestens vor dem Support-Ende 2028.

## Architekturdokumentation

`docs/arc42/` enthält die Architektur nach [arc42](https://arc42.org) in AsciiDoc, mit Diagrammen nach dem
[C4-Modell](https://c4model.com) (C4-PlantUML). Bauen: `tools/docs.sh` (braucht Docker), Ergebnis
`build/docs/index.html`. Das Skript nutzt das offizielle Image `asciidoctor/docker-asciidoctor`; die Diagramme werden
lokal gerendert, nichts geht an fremde Server. Dasselbe Image kann später eine GitHub Action für GitHub Pages nutzen.

## Herkunft der Daten

Protokoll, Schlüssel und EEPROM-Adressen stammen aus
[epson_print_conf](https://github.com/Ircama/epson_print_conf) (EUPL-1.2).
