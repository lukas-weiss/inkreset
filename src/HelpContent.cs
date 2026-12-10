// InkReset: Inhalt der Hilfe-Seite.
using System.Drawing;
using System.Windows.Forms;

namespace InkReset
{
    static class HelpContent
    {
        public const string LockedTitle = "Nur temporärer Reset möglich";
        public const string LockedText =
            "Dein Drucker lässt über WLAN nur Epsons eingebauten temporären Reset zu. Den kannst du unten ausführen. " +
            "Einen dauerhaften Reset sperrt seine Firmware über das Netzwerk.";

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

            h1("Hilfe zu InkReset");
            p("Epson-Drucker zählen mit, wie viel Tinte beim Reinigen der Druckköpfe in die Tintenkissen läuft. " +
              "Das sind Schwämme im Gehäuse. Erreicht der Zähler einen Grenzwert, sperrt der Drucker und meldet, " +
              "die Nutzungsdauer der Tintenkissen sei abgelaufen. InkReset setzt diesen Zähler zurück.");

            h2(Disclaimer.Title);
            p(Disclaimer.Intro);
            foreach (var d in Disclaimer.Points) item("•", d[0], d[1]);

            h2("So gehst du vor");
            item("1.", "Drucker wählen:", "InkReset übernimmt die in Windows eingerichteten Epson-Drucker. „Im Netz suchen“ findet auch andere. Du kannst die IP-Adresse auch eintippen.");
            item("2.", "Verbinden:", "Liest den Zustand der Tintenkissen aus. Dabei wird nichts verändert.");
            item("3.", "Probelauf:", "Mit Haken bei „Probelauf“ zeigt jede Schaltfläche nur im Protokoll, was er senden würde.");
            item("4.", "Ausführen:", "Haken entfernen, Schaltfläche erneut drücken und bestätigen.");
            item("5.", "Danach:", "Nach einem dauerhaften Reset den Drucker aus- und wieder einschalten. Nach dem temporären Reset nicht: Er gilt nur bis zum nächsten Ausschalten.");

            h2("Die zwei Arten von Reset");
            item("•", "Temporärer Reset:", "Eine Funktion, die Epson selbst in die Firmware eingebaut hat. Sie braucht nur die Seriennummer " +
                 "und funktioniert auch, wenn der Speicher gesperrt ist. Sie ändert den Zähler im Speicher nicht, sondern hebt die Sperre auf, " +
                 "bis der Drucker das nächste Mal ausgeschaltet wird. Danach sperrt er wieder und der Reset lässt sich wiederholen. Wie oft er schon ausgeführt wurde, meldet der Drucker selbst; " +
                 "InkReset zeigt das als „bisher N temporäre Resets“. Der Befehl wird genau einmal gesendet und nie automatisch wiederholt.");
            item("•", "Dauerhafter Reset:", "Schreibt die Zähler direkt im Speicher des Druckers (EEPROM) auf null. Vorher speichert " +
                 "InkReset ein Backup, und jedes geschriebene Byte wird zur Kontrolle noch einmal gelesen. " +
                 "Geht nur, wenn die Firmware den Speicher über das Netzwerk freigibt.");

            h2("Warum geht bei meinem Drucker nur der temporäre Reset?");
            p("Neuere Epson-Firmware lehnt Lese- und Schreibbefehle für den Speicher über das Netzwerk ab. Der Drucker " +
              "antwortet dann mit „NA“ (nicht erlaubt). Das ist auch beim ET-4800 mit neuerer Firmware so.");
            p("Kommerzielle Werkzeuge wie WIC Reset oder Epsons Adjustment Program arbeiten deshalb über ein USB-Kabel. " +
              "Über USB nimmt manche Firmware dieselben Befehle noch an. Ob das für deine Firmware gilt, ist nicht belegt. " +
              "InkReset kann das auch, siehe „Über das USB-Kabel verbinden“.");

            h2("Über das USB-Kabel verbinden");
            p("Ist Python ab Version 3.9 installiert (z.B. aus dem Microsoft Store), erscheint in der Druckerauswahl " +
              "„Drucker am USB-Kabel“ (oder „usb“ eintippen). Drucker per USB anschließen, verbinden und zuerst schauen, ob der " +
              "Speicher lesbar ist. Alle Schutzregeln gelten genauso: Probelauf, Bestätigung, Backup, Prüfung der Seriennummer und " +
              "Zurücklesen.");
            p("Dafür nutzt InkReset ein kleines freies Zusatzprogramm (epson-usb), das schon in InkReset.exe steckt. Es wird nichts " +
              "zusätzlich installiert. Der normale Windows-Druckertreiber reicht.");

            h2("Wichtig: Der Reset leert die Kissen nicht");
            p("Der Zähler schützt vor auslaufender Tinte. Nach einem Reset sind die Schwämme genauso voll wie vorher. " +
              "Tausche sie aus (Ersatz-Kits gibt es im Handel) oder leite das Abwasser über einen Schlauch in eine " +
              "externe Flasche. Sonst kann Tinte aus dem Drucker laufen.");

            h2("Druckerinfos");
            p("Die Seite „Druckerinfos“ zeigt, was der Drucker über sich meldet: Modell, Firmware, Seriennummer, Laufzeit, " +
              "gedruckte Seiten, Papierzähler, Warnungen, Zustand, Fehler und Tintenkissen. Dabei wird nur gelesen. Die Tintenstände sind Schätzungen " +
              "des Druckers. EcoTank-Modelle messen den Füllstand nicht.");

            h2("Verlauf");
            p("Unter „Verlauf“ steht jeder echte Reset und jede Wiederherstellung, auch fehlgeschlagene. Probeläufe nicht. " +
              "Doppelklick auf einen Eintrag zeigt den Zustand vorher und nachher und die Antwort des Druckers. Einträge mit " +
              "„nachgetragen“ wurden später von Hand ergänzt, nicht während der Aktion aufgezeichnet.");

            h2("Netzwerk und Daten");
            p("InkReset spricht nur mit deinem Drucker: im eigenen Netz per SNMP (UDP-Port 161, Community „public“) oder über das USB-Kabel. " +
              "Es verbindet sich nicht mit dem Internet. Backups und Verlauf landen im Ordner InkReset-Daten neben InkReset.exe, " +
              "oder unter Dokumente\\InkReset, wenn dort nicht geschrieben werden darf. Der Verlauf enthält Seriennummer und Adresse " +
              "des Druckers; gib den Ordner also nur weiter, wenn das in Ordnung ist.");

            h2("Herkunft");
            note("Protokoll, Schlüssel und Speicheradressen stammen aus dem freien Projekt epson_print_conf von Ircama " +
                 "(EUPL-1.2). InkReset ist kein Produkt von Epson. Zur Haftung siehe „" + Disclaimer.Title + "“ oben.");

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
