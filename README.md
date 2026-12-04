# InkReset

Kleines Windows-Programm (C# / WinForms, .NET Framework 4.x) zum Auslesen und Zurücksetzen der
Tintenkissen-Zähler von Epson-Druckern über das Netzwerk (SNMP). Getestet mit einem EcoTank ET-4800.

- **Probelauf** ist standardmäßig an: Dann wird nur gelesen und angezeigt, was gesendet würde.
- **Temporärer Reset**: Epsons eingebauter Befehl `rw` (SHA-1 der Seriennummer). Geht auch bei Firmware,
  die das EEPROM sperrt, ist aber von Epson in der Anzahl begrenzt.
- **Dauerhafter Reset**: schreibt die Zähler im EEPROM. Vorher wird ein Backup unter
  `Dokumente\InkReset` gespeichert, und jedes Byte wird nach dem Schreiben noch einmal gelesen.
  Geht nur, wenn die Firmware das EEPROM über das Netzwerk freigibt. Beim ET-4800 mit Firmware XD13Q2
  ist es gesperrt.

## Bauen

Unter WSL: `./build.sh`. Das Skript nutzt das in Windows eingebaute `csc.exe`, nötig ist kein SDK.
Ergebnis: `dist/InkReset.exe` (GUI) und `dist/InkResetProbe.exe` (Konsole, liest nur).
`InkReset.exe --autoconnect` verbindet direkt nach dem Start.

## Herkunft der Daten

Protokoll, Schlüssel und EEPROM-Adressen stammen aus
[epson_print_conf](https://github.com/Ircama/epson_print_conf) (EUPL-1.2).
