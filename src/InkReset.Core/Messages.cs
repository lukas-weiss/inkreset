// InkReset: Texte, die aus dem Zustand berechnet werden. Ohne WinForms, damit die Unit-Tests sie pruefen koennen.
using System;

namespace InkReset
{
    public static class Messages
    {
        // Erklaerung unter den Reset-Schaltflaechen, je nachdem ob der Speicher zugaenglich ist
        public static string ActionText(bool eeprom)
        {
            return eeprom
                ? Lang.T("Der temporäre Reset ist Epsons eigene Funktion. Der dauerhafte Reset schreibt direkt in den Speicher des Druckers und geht nur, wenn der Drucker das zulässt.", "The temporary reset is Epson's own function. The permanent reset writes directly to the printer's memory and only works if the printer allows it.")
                : Lang.T("Setzt den Zähler mit Epsons eingebauter Funktion zurück. Tausche vorher die Kissen oder lege einen Abfluss.", "Resets the counter with Epson's built-in function. Replace the pads or fit a drain first.");
        }

        // Warum der temporaere Reset gerade gesperrt ist
        public static string TempResetLocked(bool connected, bool alreadySent)
        {
            return !connected ? Lang.T("Verbinde zuerst deinen Drucker (oben auf „Verbinden“ klicken), dann wird die Schaltfläche frei.", "Connect your printer first (click “Connect” above), then the button becomes available.")
                : alreadySent ? Lang.T("Der temporäre Reset wurde schon einmal versucht. Klicke auf „Neu verbinden“, um den Zustand zu lesen; danach ist die Schaltfläche wieder frei.", "The temporary reset has already been tried once. Click “Reconnect” to read the state; then the button is available again.")
                : Lang.T("Der Drucker hat keine Seriennummer gemeldet. Ohne sie geht der temporäre Reset nicht. Klicke auf „Neu verbinden“.", "The printer did not report a serial number. The temporary reset does not work without it. Click “Reconnect”.");
        }

        // Beschreibung des Zielgeraets fuer Bestaetigungen
        public static string TargetText(EpsonPrinter printer, PrinterStatus status, string firmware)
        {
            return Lang.T("Drucker: ", "Printer: ") + printer.Description + "\n" + printer.Snmp.TargetLabel + ": " + printer.Snmp.Target +
                   Lang.T("\nSeriennummer: ", "\nSerial number: ") + (status != null ? status.Serial ?? "?" : "?") + "\nFirmware: " + (firmware ?? "?");
        }

        // Laienverstaendliche Fehlermeldung; die Rohmeldung steht im Protokoll
        public static string Friendly(Exception ex)
        {
            if (ex is TempResetUnclearException) return ex.Message;
            if (ex.Message.StartsWith("USB", StringComparison.Ordinal) && ex.Message.IndexOf("no Epson printer", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lang.T("Über USB wurde kein Epson-Drucker gefunden. Prüfe, ob das Kabel steckt und der Drucker eingeschaltet ist. ", "No Epson printer was found over USB. Check that the cable is plugged in and the printer is switched on. ") +
                       Lang.T("Ein hängender Druckauftrag kann den Anschluss blockieren; dann die Druckerwarteschlange leeren. Details im Protokoll.", "A stuck print job can block the port; then clear the print queue. Details in the log.");
            if (ex.Message.StartsWith("USB", StringComparison.Ordinal) || ex.Message.IndexOf("über USB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ex.Message.IndexOf("over USB", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lang.T("Der Drucker hat über das USB-Kabel nicht geantwortet. Prüfe, ob das Kabel steckt und der Drucker eingeschaltet ist, und versuche es noch einmal. Details im Protokoll.", "The printer did not answer over the USB cable. Check that the cable is plugged in and the printer is switched on, then try again. Details in the log.");
            if (ex is System.Net.Sockets.SocketException || ex.Message.StartsWith("Keine Antwort vom Drucker", StringComparison.Ordinal) ||
                ex.Message.StartsWith("No reply from the printer", StringComparison.Ordinal))
                return Lang.T("Der Drucker hat nicht geantwortet. Prüfe, ob er eingeschaltet und im selben WLAN ist, und versuche es noch einmal.", "The printer did not answer. Check that it is switched on and in the same Wi-Fi, then try again.");
            return ex.Message;
        }
    }
}
