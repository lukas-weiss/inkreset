// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Inhalt der Hilfe-Seite.
using System.Drawing;
using System.Windows.Forms;

namespace InkReset
{
    static class HelpContent
    {
        public static string LockedTitle { get { return Lang.T("Nur temporärer Reset möglich", "Only the temporary reset is possible"); } }

        public static string LockedText
        {
            get
            {
                return Lang.T("Dein Drucker lässt über WLAN nur Epsons eingebauten temporären Reset zu. Den kannst du unten ausführen. " +
                              "Einen dauerhaften Reset sperrt seine Firmware über das Netzwerk.",
                              "Over Wi-Fi your printer only allows Epson's built-in temporary reset. You can run it below. " +
                              "Its firmware blocks a permanent reset over the network.");
            }
        }

        // Baut die Hilfe als RTF, damit Abstaende und Einrueckungen sauber sind.
        public static void Fill(RichTextBox box, Theme t, Font baseFont)
        {
            box.BackColor = t.Surface;
            box.ForeColor = t.Text;
            var rtf = new System.Text.StringBuilder();
            int fs = (int)System.Math.Round(baseFont.SizeInPoints * 2);
            rtf.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0 " + baseFont.FontFamily.Name + @";}}");
            rtf.Append(@"{\colortbl;" + Rgb(t.Text) + Rgb(t.SubText) + Rgb(t.Accent) + "}");
            rtf.Append(@"\viewkind4\uc1\f0\cf1\fs" + fs + " ");

            System.Action<string> h1 = s => rtf.Append(@"\pard\sa160\b\fs" + (fs * 3 / 2) + " " + Esc(s) + @"\b0\fs" + fs + @"\par ");
            System.Action<string> h2 = s => rtf.Append(@"\pard\sb240\sa80\b\fs" + (fs * 6 / 5) + " " + Esc(s) + @"\b0\fs" + fs + @"\par ");
            System.Action<string> p = s => rtf.Append(@"\pard\sa120\sl276\slmult1 " + Esc(s) + @"\par ");
            System.Action<string> note = s => rtf.Append(@"\pard\sa120\sl276\slmult1\cf2 " + Esc(s) + @"\cf1\par ");
            // Liste mit haengendem Einzug; lead ist das fette Stichwort
            System.Action<string, string, string> item = (mark, lead, s) =>
                rtf.Append(@"\pard\li400\fi-400\sa80\sl276\slmult1\tx400 " + Esc(mark) + @"\tab\b " + Esc(lead) + @"\b0  " + Esc(s) + @"\par ");

            h1(Lang.T("Hilfe zu InkReset", "InkReset help"));
            p(Lang.T("Epson-Drucker zählen mit, wie viel Tinte beim Reinigen der Druckköpfe in die Tintenkissen läuft. " +
                     "Das sind Schwämme im Gehäuse. Erreicht der Zähler einen Grenzwert, sperrt der Drucker und meldet, " +
                     "die Nutzungsdauer der Tintenkissen sei abgelaufen. InkReset setzt diesen Zähler zurück. Das geht nur bei " +
                     "Epson-Druckern: InkReset benutzt Befehle, die andere Hersteller nicht kennen.",
                     "Epson printers count how much ink runs into the ink pads when the print heads are cleaned. " +
                     "The pads are sponges inside the case. When the counter reaches a limit, the printer locks and reports " +
                     "that the ink pads have reached the end of their service life. InkReset resets this counter. This only works " +
                     "with Epson printers: InkReset uses commands other makers do not know."));
            // Der Haftungsausschluss steht unten; oben nur der Hinweis darauf, damit die Anleitung gleich sichtbar ist
            note(Lang.T("⚠  Nutzung auf eigene Gefahr. Die Einzelheiten stehen ganz unten unter „" + Disclaimer.Title + "“.",
                        "⚠  Use at your own risk. The details are at the very bottom under “" + Disclaimer.Title + "”."));
            note(Lang.T("Auf dieser Seite: So gehst du vor · Die zwei Arten von Reset · Über das USB-Kabel · Druckerinfos und Verlauf · Netzwerk und Daten",
                        "On this page: How to proceed · The two kinds of reset · Over the USB cable · Printer info and history · Network and data"));

            h2(Lang.T("So gehst du vor", "How to proceed"));
            item("1.", Lang.T("Drucker wählen:", "Choose the printer:"),
                 Lang.T("InkReset übernimmt die in Windows eingerichteten Epson-Drucker. „Im Netz suchen“ findet auch andere. Du kannst die IP-Adresse auch eintippen.",
                        "InkReset picks up the Epson printers set up in Windows. “Search network” finds others too. You can also type the IP address."));
            item("2.", Lang.T("Verbinden:", "Connect:"),
                 Lang.T("Liest den Zustand der Tintenkissen aus. Dabei wird nichts verändert.", "Reads the state of the ink pads. Nothing is changed."));
            item("3.", Lang.T("Probelauf:", "Dry run:"),
                 Lang.T("Mit Haken bei „Probelauf“ zeigt jede Schaltfläche nur im Protokoll, was sie senden würde. Ohne bestandenen Probelauf " +
                        "bleiben die echten Schaltflächen gesperrt. Er gibt die Aktion für 5 Minuten und genau einmal frei; direkt vor dem Schreiben " +
                        "liest InkReset alles noch einmal und schreibt nichts, wenn sich etwas geändert hat.",
                        "With “Dry run” ticked, every button only shows in the log what it would send. Without a passed dry run the real buttons " +
                        "stay locked. It unlocks the action for 5 minutes and exactly once; right before writing InkReset reads everything again " +
                        "and writes nothing if anything has changed."));
            item("4.", Lang.T("Ausführen:", "Run:"),
                 Lang.T("Haken entfernen, Schaltfläche erneut drücken und bestätigen. Die Schaltfläche ist dann rot.",
                        "Untick, press the button again and confirm. The button is red then."));
            item("5.", Lang.T("Danach:", "Afterwards:"),
                 Lang.T("Nach einem dauerhaften Reset den Drucker aus- und wieder einschalten. Nach dem temporären Reset besser nicht: Laut epson_print_conf gilt er nur bis zum nächsten Ausschalten.",
                        "After a permanent reset, switch the printer off and on again. Better not after the temporary reset: according to epson_print_conf it only lasts until the printer is next switched off."));

            h2(Lang.T("Die zwei Arten von Reset", "The two kinds of reset"));
            item("•", Lang.T("Temporärer Reset:", "Temporary reset:"),
                 Lang.T("Eine Funktion, die Epson selbst in die Firmware eingebaut hat. Sie braucht nur die Seriennummer " +
                        "und funktioniert auch, wenn der Speicher gesperrt ist. Sie ändert den Zähler im Speicher nicht, sondern hebt die Sperre auf, " +
                        "laut epson_print_conf bis der Drucker das nächste Mal ausgeschaltet wird. Danach sperrt er wieder und der Reset lässt sich wiederholen. " +
                        "An einem getesteten ET-4800 hielt er auch nach dem Aus- und Einschalten; das ist aber nur eine Beobachtung an einem Gerät. Wie oft er schon ausgeführt wurde, meldet der Drucker selbst; " +
                        "InkReset zeigt das als „bisher N temporäre Resets“. Der Befehl wird genau einmal gesendet und nie automatisch wiederholt. " +
                        "Es gibt ihn nur, solange ein Kissen „voll“ meldet; so wird er nie doppelt gesendet.",
                        "A function Epson built into the firmware itself. It only needs the serial number " +
                        "and works even when the memory is locked. It does not change the counter in memory but lifts the lock " +
                        "according to epson_print_conf until the printer is next switched off. Then it locks again and the reset can be repeated. " +
                        "On one tested ET-4800 it still held after switching off and on; that is only an observation on one printer. The printer itself reports how often it has run; " +
                        "InkReset shows that as “so far N temporary resets”. The command is sent exactly once and never repeated automatically. " +
                        "It is only available while a pad reports “full”; this way it is never sent twice."));
            item("•", Lang.T("Dauerhafter Reset:", "Permanent reset:"),
                 Lang.T("Setzt die Zähler direkt im Speicher des Druckers auf null. Vorher speichert " +
                        "InkReset ein Backup und liest es zurück, und jedes geschriebene Byte wird zur Kontrolle noch einmal gelesen. " +
                        "Geschrieben werden die Zähler und die Bytes, die der Drucker braucht, damit sie nach dem Ausschalten auf null bleiben (an einem echten Gerät gemessen). Geht nur bei getesteten Modellen mit getesteter Firmware " +
                        "und nur, wenn der Drucker den Speicher freigibt (beim ET-4800 über USB).",
                        "Sets the counters directly in the printer's memory to zero. First " +
                        "InkReset saves a backup and reads it back, and every byte written is read again as a check. " +
                        "Written are the counters and the bytes the printer needs to keep them at zero after switching off (measured on one real printer). Only for tested models with tested firmware " +
                        "and only if the printer allows access to its memory (for the ET-4800 over USB)."));

            h2(Lang.T("Warum geht bei meinem Drucker nur der temporäre Reset?", "Why does only the temporary reset work on my printer?"));
            p(Lang.T("Neuere Epson-Firmware lehnt Lese- und Schreibbefehle für den Speicher über das Netzwerk ab. " +
                     "Das ist auch beim ET-4800 mit neuerer Firmware so.",
                     "Newer Epson firmware rejects read and write commands for the memory over the network. " +
                     "This is also the case for the ET-4800 with newer firmware."));
            p(Lang.T("Kommerzielle Werkzeuge wie WIC Reset oder Epsons Adjustment Program arbeiten deshalb über ein USB-Kabel. " +
                     "Über USB nimmt manche Firmware dieselben Befehle noch an. Ob das für deine Firmware gilt, ist nicht belegt. " +
                     "InkReset kann das auch, siehe „Über das USB-Kabel verbinden“.",
                     "That is why commercial tools such as WIC Reset or Epson's Adjustment Program work over a USB cable. " +
                     "Over USB some firmware still accepts the same commands. Whether that applies to your firmware is not known. " +
                     "InkReset can do this too, see “Connecting over the USB cable”."));

            h2(Lang.T("Über das USB-Kabel verbinden", "Connecting over the USB cable"));
            p(Lang.T("Am Drucker muss die Verbindung zum PC über USB eingeschaltet sein (im Handbuch: Settings > Printer Setup > " +
                     "PC Connection via USB), sonst erkennt Windows ihn am Kabel gar nicht. Dann den Drucker per USB anschließen und " +
                     "InkReset neu starten: In der Druckerauswahl erscheint „Drucker am USB-Kabel“ (oder „usb“ eintippen). Verbinden und " +
                     "zuerst schauen, ob der Speicher lesbar ist. Alle Schutzregeln gelten genauso: Probelauf, Bestätigung, Backup, " +
                     "Prüfung der Seriennummer und Zurücklesen.",
                     "The printer must allow the connection to a PC via USB (in the manual: Settings > Printer Setup > PC Connection " +
                     "via USB), otherwise Windows does not detect it on the cable at all. Then connect the printer by USB and restart " +
                     "InkReset: the printer list shows “Printer on the USB cable” (or type “usb”). Click Connect and first check whether " +
                     "the memory is readable. All safety rules apply the same way: dry run, confirmation, backup, serial number check " +
                     "and read-back."));
            p(Lang.T("Beim ET-4800 spricht InkReset den Drucker über eine Schnittstelle an, die Windows selbst bereitstellt (WinUSB). " +
                     "Es wird nichts installiert. Andere Modelle haben die vielleicht nicht; dann geht nur das WLAN.",
                     "For the ET-4800 InkReset talks to the printer through an interface Windows provides itself (WinUSB). Nothing is " +
                     "installed. Other models may not have it; then only Wi-Fi works."));

            h2(Lang.T("Wichtig: Der Reset leert die Kissen nicht", "Important: the reset does not empty the pads"));
            p(Lang.T("Der Zähler schützt vor auslaufender Tinte. Nach einem Reset sind die Schwämme genauso voll wie vorher. " +
                     "Tausche sie aus (Ersatz-Kits gibt es im Handel) oder leite das Abwasser über einen Schlauch in eine " +
                     "externe Flasche. Sonst kann Tinte aus dem Drucker laufen.",
                     "The counter protects against leaking ink. After a reset the sponges are just as full as before. " +
                     "Replace them (replacement kits are sold) or route the waste ink through a tube into an " +
                     "external bottle. Otherwise ink can run out of the printer."));

            h2(Lang.T("Druckerinfos", "Printer info"));
            p(Lang.T("Die Seite „Druckerinfos“ zeigt, was der Drucker über sich meldet: Modell, Firmware, Seriennummer, Laufzeit, " +
                     "gedruckte Seiten, Papierzähler, Warnungen, Zustand, Fehler und Tintenkissen. Dabei wird nur gelesen. Die Tintenstände sind Schätzungen " +
                     "des Druckers. EcoTank-Modelle messen den Füllstand nicht.",
                     "The “Printer info” page shows what the printer reports about itself: model, firmware, serial number, uptime, " +
                     "printed pages, paper counters, warnings, state, errors and ink pads. This only reads. Ink levels are the printer's " +
                     "estimates. EcoTank models do not measure the fill level."));

            h2(Lang.T("Verlauf", "History"));
            p(Lang.T("Unter „Verlauf“ steht jeder echte Reset und jede Wiederherstellung, auch fehlgeschlagene. Probeläufe nicht. " +
                     "Doppelklick auf einen Eintrag zeigt den Zustand vorher und nachher und die Antwort des Druckers. Einträge mit " +
                     "„nachgetragen“ wurden später von Hand ergänzt, nicht während der Aktion aufgezeichnet.",
                     "“History” lists every real reset and restore, including failed ones. Dry runs are not listed. " +
                     "Double-click an entry to see the state before and after and the printer's reply. Entries marked " +
                     "“added later” were added by hand afterwards, not recorded during the action."));

            h2(Lang.T("Netzwerk und Daten", "Network and data"));
            p(Lang.T("InkReset spricht nur mit deinem Drucker: im eigenen Netz per SNMP (UDP-Port 161, Community „public“) oder über das USB-Kabel. " +
                     "Es verbindet sich nicht mit dem Internet. Backups und Verlauf landen im Ordner InkReset-Daten neben InkReset.exe, " +
                     "oder unter Dokumente\\InkReset, wenn dort nicht geschrieben werden darf. Der Verlauf enthält Seriennummer und Adresse " +
                     "des Druckers; gib den Ordner also nur weiter, wenn das in Ordnung ist.",
                     "InkReset only talks to your printer: in your own network via SNMP (UDP port 161, community “public”) or over the USB cable. " +
                     "It does not connect to the internet. Backups and history go to the folder InkReset-Daten next to InkReset.exe, " +
                     "or to Documents\\InkReset if writing there is not allowed. The history contains the printer's serial number and address; " +
                     "so only pass the folder on if that is fine with you."));
            p(Lang.T("Schaltest du die Sprache um, merkt sich InkReset das in der Datei einstellungen.txt im selben Ordner. Sonst " +
                     "schreibt InkReset nichts auf die Platte, auch nicht in die Windows-Registrierung.",
                     "If you switch the language, InkReset remembers it in the file einstellungen.txt in the same folder. Apart from that " +
                     "InkReset writes nothing to disk, not to the Windows registry either."));

            h2(Disclaimer.Title);
            p(Disclaimer.Intro);
            foreach (var d in Disclaimer.Points) item("•", d[0], d[1]);

            h2(Lang.T("Herkunft", "Origin"));
            note(Lang.T("Protokoll, Schlüssel und Speicheradressen stammen aus dem freien Projekt epson_print_conf von Ircama " +
                        "(EUPL-1.2), die USB-Anbindung (D4) aus epson-usb von Onur Kesim und Ircama (MIT). InkReset ist kein Produkt von Epson.",
                        "Protocol, keys and memory addresses come from the free project epson_print_conf by Ircama " +
                        "(EUPL-1.2), the USB link (D4) from epson-usb by Onur Kesim and Ircama (MIT). InkReset is not an Epson product."));
            note(Lang.T("InkReset ist freie Software unter der European Union Public Licence 1.2 (EUPL-1.2), © 2026 Lukas Weiß. " +
                        "Du darfst es nutzen, weitergeben und ändern; geänderte Fassungen müssen unter derselben Lizenz bleiben. " +
                        "Wie die Lizenz selbst sagt: ohne Gewährleistung. Der Lizenztext liegt als LICENSE.txt neben InkReset.exe, die Lizenzen der übernommenen Teile in THIRD-PARTY-NOTICES.txt.",
                        "InkReset is free software under the European Union Public Licence 1.2 (EUPL-1.2), © 2026 Lukas Weiß. " +
                        "You may use, share and change it; changed versions must stay under the same licence. " +
                        "As the licence itself says: without warranty. The licence text is in LICENSE.txt next to InkReset.exe, the licences of the third-party parts in THIRD-PARTY-NOTICES.txt."));
            note(Lang.T("Diese Version: InkReset ", "This version: InkReset ") + AppVersion.Display +
                 Lang.T(" (steht auch in der Titelleiste und bei neuen Einträgen im Verlauf).", " (also shown in the title bar and with new entries in the history)."));

            rtf.Append("}");
            box.Rtf = rtf.ToString();
            box.SelectionStart = 0;
            box.ScrollToCaret();
        }

        static string Rgb(Color c) { return @"\red" + c.R + @"\green" + c.G + @"\blue" + c.B + ";"; }

        // RTF-Sonderzeichen maskieren, Nicht-ASCII als \uN?
        static string Esc(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s)
            {
                if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
                else if (ch > 127) sb.Append(@"\u" + (int)(short)ch + "?");
                else sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
