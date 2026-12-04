# InkReset

Windows-Programm (C# / WinForms, .NET Framework 4.x) zum Auslesen und Zurücksetzen der Tintenkissen-Zähler
von Epson-Druckern über das Netzwerk (SNMP) oder über USB. Getestet mit einem EcoTank ET-4800 (Firmware XD13Q2).

- **Druckerauswahl**: übernimmt die in Windows eingerichteten Epson-Drucker. „Im Netz suchen“ fragt alle Adressen
  der eigenen IPv4-Netze per SNMP. Eine IP-Adresse kann auch von Hand eingetragen werden.
- **Probelauf** ist standardmäßig an: Dann wird nur gelesen und angezeigt, was gesendet würde.
- **Temporärer Reset**: Epsons eingebauter Befehl `rw` (SHA-1 der Seriennummer). Er geht auch bei Firmware,
  die das EEPROM sperrt, ändert das EEPROM aber nicht und gilt nur bis zum nächsten Ausschalten des Druckers.
  Am ET-4800 (XD13Q2) am 04.12.2026 erfolgreich ausgeführt.
- **USB**: Liegt `inkreset-epc.exe` neben `InkReset.exe`, gibt es in der Druckerauswahl „USB-Kabel“. Die Hilfsdatei
  ist der Python-Wrapper aus `python/` (epson_print_conf + epson-usb) im Modus `bridge`; er überträgt nur die Befehle,
  alle Schutzregeln bleiben in InkReset. Über USB kann der Speicher offen sein, auch wenn WLAN gesperrt ist.
- **Verlauf**: Jeder echte Reset und jede Wiederherstellung landet in der SQLite-Datenbank `Dokumente\InkReset\verlauf.db` (Windows-eigenes `winsqlite3.dll`
  per P/Invoke, keine zusätzliche DLL). Die Seite „Verlauf“ zeigt sie an; der Python-Wrapper schreibt dieselbe Datenbank.
- **Dauerhafter Reset**: schreibt die Zähler im EEPROM. Vorher wird ein Backup unter `Dokumente\InkReset`
  gespeichert, und jedes Byte wird nach dem Schreiben noch einmal gelesen. Das geht nur, wenn die Firmware
  das EEPROM über das Netzwerk freigibt; beim ET-4800 mit XD13Q2 ist es gesperrt.
- **Druckerinfos**: alles, was der Drucker per SNMP und im Statusblock meldet, zum Kopieren oder Speichern.
- **Hilfe** im Programm erklärt die Abläufe und warum ein dauerhafter Reset über WLAN gesperrt sein kann.
- Das Design folgt Windows (hell/dunkel, Akzentfarbe, hoher Kontrast) und wechselt zur Laufzeit mit.

## Bauen

Unter WSL: `./build.sh`. Das Skript nutzt das in Windows eingebaute `csc.exe`, ein SDK ist nicht nötig.
Ergebnis in `dist/`: `InkReset.exe` (GUI), `InkResetProbe.exe` (Konsole, liest nur) und das Icon.
`./build-usb.sh` baut zusätzlich `dist/inkreset-epc.exe` mit dem Windows-Python und PyInstaller (Umgebung in
`%LOCALAPPDATA%\InkReset-build`). Danach `./build.sh`, dann läuft auch der Ende-zu-Ende-Test über den Mock-Drucker.
Der Build führt die Unit-Tests aus `tests/Tests.cs` aus (eigener kleiner Test-Runner, ohne Framework, ohne Drucker
und ohne Netzwerk) und bricht ab, wenn einer fehlschlägt.

Schalter für Tests: `InkReset.exe --autoconnect`, `--page-info`, `--page-history`, `--page-help`, `--theme dark|light`.
`InkResetProbe.exe <ip>|usb`, `<ip>|usb --info` und `--discover`.

Geräte-Daten (Seriennummer, MAC, IP) erscheinen im Protokoll, in der Zwischenablage und in gespeicherten Info-Dateien. Sie verlassen den Rechner nur, wenn man sie selbst weitergibt.
`tools/screenshot.ps1` rendert nur das InkReset-Fenster (per `PrintWindow`) in eine PNG-Datei.

## Herkunft der Daten

Protokoll, Schlüssel und EEPROM-Adressen stammen aus
[epson_print_conf](https://github.com/Ircama/epson_print_conf) (EUPL-1.2).
