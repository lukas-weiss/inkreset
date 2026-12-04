# InkReset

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
Der Ende-zu-Ende-Test für USB läuft über das installierte Python und den Mock-Drucker von epson-usb
(ohne Python wird er übersprungen).
Der Build führt die Unit-Tests aus `tests/Tests.cs` aus (eigener kleiner Test-Runner, ohne Framework, ohne Drucker
und ohne Netzwerk) und bricht ab, wenn einer fehlschlägt.

Schalter für Tests: `InkReset.exe --autoconnect`, `--page-info`, `--page-history` (mit `--open-latest`), `--page-help`, `--theme dark|light`.
`InkResetProbe.exe <ip>|usb`, `<ip>|usb --info` und `--discover`.

Geräte-Daten (Seriennummer, MAC, IP) erscheinen im Protokoll, in der Zwischenablage und in gespeicherten Info-Dateien. Sie verlassen den Rechner nur, wenn man sie selbst weitergibt.
`tools/screenshot.ps1` rendert nur das InkReset-Fenster (per `PrintWindow`) in eine PNG-Datei.

## Herkunft der Daten

Protokoll, Schlüssel und EEPROM-Adressen stammen aus
[epson_print_conf](https://github.com/Ircama/epson_print_conf) (EUPL-1.2).
