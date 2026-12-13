// InkReset: Kern ohne GUI. SNMP v1 (selbst kodiert) und Epson-EEPROM-Befehle ("Remote Mode").
// Protokoll und Modellwerte stammen aus dem Projekt epson_print_conf von Ircama (EUPL-1.2):
// https://github.com/Ircama/epson_print_conf
// Geschrieben fuer C# 5 / .NET Framework 4.x, damit das in Windows eingebaute csc.exe reicht.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace InkReset
{
    public class WasteCounter
    {
        readonly string[] name;   // Deutsch, Englisch
        public int[] Addresses;   // niederwertigstes Byte zuerst
        public double Divider;    // Rohwert / Divider = Prozent
        public WasteCounter(string nameDe, string nameEn, int[] addresses, double divider)
        {
            name = new[] { nameDe, nameEn }; Addresses = addresses; Divider = divider;
        }

        public string Name { get { return Lang.T(name); } }
    }

    public class PrinterModel
    {
        public string Name;
        // Nur getestete Modelle (PrinterModel.Known) duerfen schreiben; Eintraege aus ModelCatalog nie
        public bool Tested;
        public byte[] ReadKey;
        public string WriteKey;
        public WasteCounter[] Counters;
        // Adresse -> Wert, in dieser Reihenfolge schreiben
        public List<KeyValuePair<int, byte>> ResetValues;
        // Haertung (ADR-020): fest im Code, unabhaengig von jeder Datendatei. Nur diese Adressen darf InkReset schreiben.
        public int[] WritableAddresses = new int[0];
        // Kennbytes: werden nie geschrieben, nur gelesen. Liegt ein Wert ausserhalb der erlaubten Menge, passt das Modell
        // nicht zum Geraet (oder die Firmware ist anders) und es wird nichts geschrieben.
        public Dictionary<int, byte[]> Signature = new Dictionary<int, byte[]>();
        // Firmware-Staende, mit denen das Modell am echten Geraet geprueft wurde. Andere: nur lesen und temporaerer Reset.
        public string[] TestedFirmware = new string[0];
        // Zaehler ueber diesem Wert gelten als unplausibel (falsches Modell oder falsche Adressen)
        public double MaxPlausiblePercent = 150;

        public static readonly PrinterModel[] Known = new PrinterModel[]
        {
            new PrinterModel
            {
                Name = "ET-4800",
                Tested = true,
                ReadKey = new byte[] { 74, 54 },
                WriteKey = "Maribaya",
                // Zaehler mit 2 Byte. epson_print_conf nimmt 47 bzw. 254 als hoechstes Byte dazu; am echten ET-4800
                // (XD13Q2, ueber USB gelesen am 12.12.2026) standen dort 01, bei 48/49 = D0 18 (6352 = 100,1 %).
                // Als drittes Byte waeren das 1132 %. 47 und 254 sind also eher Merker als Zaehler.
                // Geschrieben werden nur die sechs Zaehler-Bytes (ADR-020). epson_print_conf setzt ausserdem 47, 52, 53,
                // 254 und 28 auf 0 und 54, 55, 255 auf 94; was diese Bytes bedeuten, ist nicht belegt, deshalb bleiben
                // sie unangetastet. Ob der Drucker mit genullten Zaehlern allein wieder druckt, ist am echten Geraet
                // noch nicht geprueft.
                Counters = new[]
                {
                    new WasteCounter("Haupt-Tintenkissen", "Main ink pad", new[] { 48, 49 }, 63.46),
                    new WasteCounter("Randlos-Tintenkissen", "Borderless ink pad", new[] { 50, 51 }, 34.16),
                    new WasteCounter("Drittes Tintenkissen", "Third ink pad", new[] { 252, 253 }, 13.0),
                },
                ResetValues = new List<KeyValuePair<int, byte>>
                {
                    P(48, 0), P(49, 0), P(50, 0), P(51, 0), P(252, 0), P(253, 0),
                },
                WritableAddresses = new[] { 48, 49, 50, 51, 252, 253 },
                Signature = new Dictionary<int, byte[]> { { 47, new byte[] { 0, 1 } }, { 254, new byte[] { 0, 1 } } },
                TestedFirmware = new[] { "XD13Q2" },
            },
        };

        static KeyValuePair<int, byte> P(int a, byte v) { return new KeyValuePair<int, byte>(a, v); }

        // Exakter Vergleich mit den bekannten Beschreibungen, kein Teilstring: "EPSON ET-4800 Series" oder "ET-4800".
        public static PrinterModel Find(string description)
        {
            if (description == null) return null;
            string d = description.Trim();
            foreach (var m in Known)
                if (Matches(m.Name, d)) return m;
            return null;
        }

        internal static bool Matches(string name, string description)
        {
            return description.Equals("EPSON " + name + " Series", StringComparison.OrdinalIgnoreCase) ||
                   description.Equals("EPSON " + name, StringComparison.OrdinalIgnoreCase) ||
                   description.Equals(name, StringComparison.OrdinalIgnoreCase);
        }

        // Alle Adressen, die gesichert werden muessen, bevor geschrieben wird: genau die schreibbaren.
        public int[] BackupAddresses()
        {
            return new SortedSet<int>(WritableAddresses).ToArray();
        }

        public bool CanWriteTo(int addr)
        {
            return Tested && addr >= 0 && addr <= 0xFFFF && WritableAddresses.Contains(addr);
        }

        // Prueft die eigenen Werte: Reset-Werte und Zaehler nur auf schreibbaren Adressen, Kennbytes nie schreibbar,
        // Schreibschluessel druckbares ASCII (sonst laeuft b + 1 ueber). null = in Ordnung.
        public string Problem()
        {
            if (!Tested) return null;
            if (ReadKey == null || ReadKey.Length != 2) return "ReadKey";
            if (string.IsNullOrEmpty(WriteKey) || WriteKey.Any(c => c < 0x20 || c > 0x7E)) return "WriteKey";
            if (WritableAddresses.Any(a => a < 0 || a > 0xFFFF) || WritableAddresses.Distinct().Count() != WritableAddresses.Length) return "WritableAddresses";
            if (ResetValues.Any(p => !WritableAddresses.Contains(p.Key))) return "ResetValues ausserhalb";
            if (ResetValues.Select(p => p.Key).Distinct().Count() != ResetValues.Count) return "ResetValues doppelt";
            if (Counters.Any(c => c.Addresses.Any(a => !WritableAddresses.Contains(a)))) return "Counters ausserhalb";
            if (Signature.Keys.Any(a => WritableAddresses.Contains(a))) return "Signature schreibbar";
            if (TestedFirmware.Length == 0) return "TestedFirmware";
            return null;
        }
    }

    // ---------------------------------------------------------------- Epson-Befehle
    public class EpsonPrinter
    {
        const string OidModel = "1.3.6.1.2.1.25.3.2.1.3.1";
        static readonly uint[] EpsonCtrl = { 1, 3, 6, 1, 4, 1, 1248, 1, 2, 2, 44, 1, 1, 2, 1 };

        public readonly Snmp Snmp;
        public PrinterModel Model;
        public string Description;

        public EpsonPrinter(string host) { Snmp = new Snmp(host); }
        public EpsonPrinter(Snmp snmp) { Snmp = snmp; }

        public string Connect()
        {
            Description = Snmp.FixedDescription ?? Snmp.GetString(OidModel);
            if (string.IsNullOrEmpty(Description))
                Description = Snmp.GetString("1.3.6.1.2.1.1.1.0");
            // Erst die getesteten Modelle, sonst die Community-Liste (nur lesen, ADR-019)
            Model = Snmp.FixedModel ?? PrinterModel.Find(Description) ?? ModelCatalog.Find(Description);
            return Description;
        }

        static uint[] CtrlOid(string cmd, byte[] payload)
        {
            var parts = new List<uint>(EpsonCtrl);
            parts.Add(cmd[0]); parts.Add(cmd[1]);
            parts.Add((uint)(payload.Length & 0xFF)); parts.Add((uint)(payload.Length >> 8));
            parts.AddRange(payload.Select(b => (uint)b));
            return parts.ToArray();
        }

        public uint[] ReadOid(int addr)
        {
            return CtrlOid("||", new byte[] { Model.ReadKey[0], Model.ReadKey[1], 65, 190, 160, (byte)(addr & 0xFF), (byte)(addr >> 8) });
        }

        public uint[] WriteOid(int addr, byte value)
        {
            var p = new List<byte> { Model.ReadKey[0], Model.ReadKey[1], 66, 189, 33, (byte)(addr & 0xFF), (byte)(addr >> 8), value };
            p.AddRange(Encoding.ASCII.GetBytes(Model.WriteKey).Select(b => (byte)(b == 0 ? 0 : b + 1)));
            return CtrlOid("||", p.ToArray());
        }

        public byte ReadByte(int addr)
        {
            byte[] r = Snmp.Get(ReadOid(addr));
            string txt = r == null ? "" : Encoding.ASCII.GetString(r);
            Match m = Regex.Match(txt, "EE:([0-9A-Fa-f]{4})([0-9A-Fa-f]{2})");
            if (!m.Success)
                throw new IOException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" nicht lesbar (Antwort: ", " not readable (reply: ") + Printable(txt) + Lang.T("). Falscher Schlüssel oder gesperrte Firmware?", "). Wrong key or locked firmware?"));
            if (Convert.ToInt32(m.Groups[1].Value, 16) != addr)
                throw new IOException(Lang.T("Drucker meldet andere Adresse als angefragt (", "Printer reports a different address than requested (") + Convert.ToInt32(m.Groups[1].Value, 16) + Lang.T(" statt ", " instead of ") + addr + ").");
            return Convert.ToByte(m.Groups[2].Value, 16);
        }

        // Schreibt ein Byte und prueft es durch erneutes Lesen.
        // Rohantwort des Druckers auf den letzten temporaeren Reset oder Schreibbefehl, fuer den Verlauf
        public string LastReply;

        static string Reply(byte[] r)
        {
            if (r == null) return Lang.T("(keine Daten)", "(no data)");
            string hex = BitConverter.ToString(r.Take(300).ToArray()).Replace("-", " ") + (r.Length > 300 ? " …" : "");
            return Printable(Encoding.ASCII.GetString(r)) + "\nHex: " + hex;
        }

        public void WriteByte(int addr, byte value)
        {
            // Letzte Sperre vor der Leitung: nie ein ungetestetes Modell, nie eine Adresse ausserhalb der festen Liste
            if (Model == null || !Model.CanWriteTo(addr) || Model.Problem() != null)
                throw new WriteRefusedException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" darf bei diesem Modell nicht geschrieben werden. Es wurde nichts gesendet.", " must not be written for this model. Nothing was sent."));
            byte[] r;
            // Kein automatisches Wiederholen: eine verlorene Antwort ist „unklar“, nicht „nochmal senden“
            r = Snmp.Get(WriteOid(addr, value), 0);
            LastReply = Reply(r);
            string txt = r == null ? "" : Encoding.ASCII.GetString(r);
            if (!Regex.IsMatch(txt, @"\|\|:42:OK;"))
                throw new WriteNotAppliedException(Lang.T("Schreiben an Adresse ", "Write to address ") + addr + Lang.T(" abgelehnt (Antwort: ", " rejected (reply: ") + Printable(txt) + ").");
            byte back = ReadByte(addr);
            if (back != value)
                throw new WriteNotAppliedException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" zeigt nach dem Schreiben ", " shows ") + back + Lang.T(" statt ", " instead of ") + value + Lang.T(". Die Firmware hat den Wert verworfen.", " after writing. The firmware discarded the value."));
        }

        public double ReadPercent(WasteCounter c)
        {
            long raw = 0;
            for (int i = c.Addresses.Length - 1; i >= 0; i--) raw = (raw << 8) | ReadByte(c.Addresses[i]);
            return Math.Round(raw / c.Divider, 2);
        }

        // ---- Befehle ohne EEPROM-Schluessel (funktionieren auch bei gesperrter Firmware)

        // Firmware-Version, z.B. "XF26P8".
        public string ReadFirmware()
        {
            byte[] r = Snmp.Get(CtrlOid("vi", new byte[] { 0 }));
            string txt = r == null ? "" : Encoding.GetEncoding("ISO-8859-1").GetString(r);
            Match m = Regex.Match(txt, "vi:00:([^;]{6})");
            return m.Success ? Snmp.Clean(m.Groups[1].Value) : null;
        }

        public PrinterStatus ReadStatus()
        {
            byte[] r = Snmp.Get(CtrlOid("st", new byte[] { 1 }));
            return PrinterStatus.Parse(r);
        }

        // Prueft vor dem Schreiben, ob unter der IP noch dasselbe Geraet antwortet (Seriennummer).
        public void CheckSameDevice(string expectedSerial)
        {
            if (string.IsNullOrEmpty(expectedSerial)) throw new IOException(Lang.T("Die Seriennummer des Druckers ist unbekannt. Bitte neu verbinden.", "The printer's serial number is unknown. Please reconnect."));
            PrinterStatus now = ReadStatus();
            if (now.SerialRaw != expectedSerial)
                throw new IOException(Lang.T("Unter ", "At ") + Snmp.Target + Lang.T(" antwortet jetzt ein anderes Gerät (Seriennummer ", " a different device now answers (serial number ") + (now.Serial ?? "?") +
                                      Lang.T(" statt ", " instead of ") + expectedSerial + Lang.T("). Abgebrochen, bitte neu verbinden.", "). Cancelled, please reconnect."));
        }

        // Epsons eingebauter "temporaerer Reset" (rw). Braucht nur die Seriennummer, kein
        // EEPROM-Schluessel. Die Anzahl ist begrenzt; der Statusblock zaehlt die bereits ausgefuehrten (MaintenanceBox.ResetCount).
        // Die Seriennummer muss genau so gehasht werden, wie der Drucker sie meldet (PrinterStatus.SerialRaw).
        public byte[] TempResetPayload(string serial)
        {
            byte[] hash;
            using (var sha = System.Security.Cryptography.SHA1.Create())
                hash = sha.ComputeHash(Encoding.ASCII.GetBytes(serial));
            var payload = new List<byte> { 1, 0 };
            payload.AddRange(hash);
            return payload.ToArray();
        }

        public void TempReset(string serial)
        {
            byte[] r;
            LastReply = null;
            // Kein automatisches Wiederholen: Ging nur die Antwort verloren, wuerde ein zweiter Reset verbraucht.
            try { r = Snmp.Get(CtrlOid("rw", TempResetPayload(serial)), 0); }
            catch (NotSentException ex)
            {
                LastReply = Lang.T("(nicht gesendet)", "(not sent)");
                throw new IOException(Lang.T("Der temporäre Reset wurde nicht gesendet: ", "The temporary reset was not sent: ") + ex.Message + Lang.T(" Du kannst es nach „Neu verbinden“ erneut versuchen.", " You can try again after “Reconnect”."));
            }
            catch (IOException)
            {
                LastReply = Lang.T("(keine Antwort)", "(no reply)");
                throw new TempResetUnclearException(Lang.T("Der Drucker hat auf den temporären Reset nicht geantwortet. Ob er angekommen ist, ist unklar. ", "The printer did not answer the temporary reset. It is unclear whether it arrived. ") +
                    Lang.T("Bitte nicht sofort wiederholen und den Drucker nicht ausschalten: Klicke auf „Neu verbinden“ und sieh nach, ob das Kissen jetzt „nicht voll“ meldet und sich der Reset-Zähler erhöht hat.", "Do not repeat it right away and do not switch the printer off: click “Reconnect” and check whether the pad now reports “not full” and the reset counter has gone up."));
            }
            LastReply = Reply(r);
            string txt = r == null ? "" : Encoding.ASCII.GetString(r);
            if (!(txt.Contains("rw:") && txt.Contains(":OK;")))
                throw new IOException(Lang.T("Der Drucker hat den temporären Reset nicht bestätigt (Antwort: ", "The printer did not confirm the temporary reset (reply: ") + Printable(txt) + ").");
        }

        // ---- Alles, was der Drucker ueber sich verraet (nur lesend)

        public List<InfoSection> CollectInfo()
        {
            var list = new List<InfoSection>();
            var dev = new InfoSection(Lang.T("Gerät", "Device"));
            dev.Add(Snmp.TargetLabel, Snmp.Target);
            dev.AddOid(Snmp, Lang.T("Modell", "Model"), "1.3.6.1.2.1.25.3.2.1.3.1");
            dev.AddOid(Snmp, Lang.T("Systembeschreibung", "System description"), "1.3.6.1.2.1.1.1.0");
            dev.AddOid(Snmp, Lang.T("Gerätename im Netz", "Network name"), "1.3.6.1.2.1.1.5.0");
            dev.AddOid(Snmp, Lang.T("Epson-Druckername", "Epson printer name"), "1.3.6.1.4.1.1248.1.2.2.1.1.1.2.1");
            dev.AddOid(Snmp, Lang.T("MAC-Adresse", "MAC address"), "1.3.6.1.2.1.2.2.1.6.1");
            dev.AddOid(Snmp, Lang.T("Laufzeit seit Einschalten", "Uptime since power on"), "1.3.6.1.2.1.1.3.0");
            dev.AddOid(Snmp, Lang.T("Gedruckte Seiten gesamt", "Total printed pages"), "1.3.6.1.2.1.43.10.2.1.4.1.1");
            dev.Add("Firmware", Try(() => ReadFirmware()));
            dev.AddOid(Snmp, Lang.T("IEEE-1284-Geräte-ID", "IEEE 1284 device ID"), "1.3.6.1.4.1.11.2.3.9.1.1.7.0");
            list.Add(dev);

            var st = new InfoSection(Lang.T("Status (Statusblock des Druckers)", "Status (printer status block)"));
            PrinterStatus status = null;
            try { status = ReadStatus(); } catch (Exception e) { st.Add(Lang.T("Statusblock", "Status block"), Lang.T("Fehler: ", "Error: ") + e.Message); }
            if (status != null && status.Valid)
            {
                st.Add(Lang.T("Zustand", "State"), status.StatusText);
                st.Add(Lang.T("Fehler", "Error"), status.ErrorText);
                st.Add(Lang.T("Seriennummer", "Serial number"), status.Serial ?? Lang.T("(nicht gemeldet)", "(not reported)"));
                foreach (var ink in status.Inks) st.Add(Lang.T("Tinte ", "Ink ") + ink.Key, ink.Value + " %");
                st.Add(Lang.T("Warnungen", "Warnings"), status.Warnings.Count == 0 ? Lang.T("keine", "none") : string.Join(", ", status.Warnings));
                foreach (var b in status.Boxes)
                    st.Add(Lang.T("Tintenkissen ", "Ink pad ") + b.Index, b.StateText + (b.ResetCount >= 0 ? Lang.T(", bisher ", ", so far ") + MaintenanceBox.ResetsText(b.ResetCount) : ""));
                if (status.PaperCounts != null)
                {
                    st.Add(Lang.T("Blätter gesamt", "Total sheets"), status.PaperCounts[0].ToString("N0"));
                    st.Add(Lang.T("Seiten gesamt", "Total pages"), status.PaperCounts[1].ToString("N0"));
                    st.Add(Lang.T("Seiten farbig / schwarzweiß", "Pages colour / black and white"), status.PaperCounts[2].ToString("N0") + " / " + status.PaperCounts[3].ToString("N0"));
                    st.Add(Lang.T("Leerseiten", "Blank pages"), status.PaperCounts[4].ToString("N0"));
                }
                if (status.CleaningTime != int.MinValue) st.Add(Lang.T("Reinigungszeit (Rohwert)", "Cleaning time (raw value)"), status.CleaningTime.ToString());
                if (status.InkReplacements != null)
                    st.Add(Lang.T("Tintenwechsel S/C/M/Y (unbestätigt)", "Ink changes K/C/M/Y (unconfirmed)"), string.Join(" / ", status.InkReplacements));
                if (status.MaintenanceBoxReplacements >= 0)
                    st.Add(Lang.T("Wartungsbox-Wechsel (unbestätigt)", "Maintenance box changes (unconfirmed)"), status.MaintenanceBoxReplacements.ToString());
            }
            else if (status != null) st.Add(Lang.T("Statusblock", "Status block"), Lang.T("keine gültige Antwort", "no valid reply"));
            list.Add(st);

            var acc = new InfoSection(Lang.T("Zugriff für InkReset", "Access for InkReset"));
            acc.Add(Lang.T("Modell bekannt", "Model known"), Model != null ? Lang.T("ja (", "yes (") + Model.Name + ")" : Lang.T("nein", "no"));
            if (Model != null)
            {
                string via = Snmp is IUsbLink ? Lang.T("EEPROM über USB", "EEPROM over USB") : Lang.T("EEPROM über Netzwerk", "EEPROM over the network");
                try
                {
                    foreach (var c in Model.Counters) acc.Add(c.Name + " (EEPROM)", ReadPercent(c).ToString("0.00") + " %");
                    acc.Add(via, Lang.T("lesbar", "readable"));
                }
                catch (Exception e) { acc.Add(via, Lang.T("gesperrt (", "locked (") + e.Message + ")"); }
            }
            list.Add(acc);
            return list;
        }

        static string Try(Func<string> f)
        {
            try { return f() ?? Lang.T("(keine Antwort)", "(no reply)"); }
            catch (Exception e) { return Lang.T("Fehler: ", "Error: ") + e.Message; }
        }

        // Geraeteantwort fuer Meldungen: nur druckbar und gekuerzt, eine riesige Antwort darf das Protokoll nicht fluten
        public static string Printable(string s)
        {
            const int max = 200;
            var sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (sb.Length >= max) { sb.Append(" … (" + s.Length + Lang.T(" Zeichen)", " characters)")); break; }
                sb.Append(ch >= 32 && ch < 127 ? ch.ToString() : "\\x" + ((int)ch).ToString("X2"));
            }
            return sb.Length == 0 ? "(leer)" : sb.ToString();
        }
    }

    // InkReset hat den Schreibbefehl nicht gesendet, weil eine Schutzregel greift (ADR-020)
    public class WriteRefusedException : NotSentException
    {
        public WriteRefusedException(string message) : base(message) { }
    }

    // Der Drucker hat das Byte nachweislich nicht uebernommen (abgelehnt oder beim Zuruecklesen anders)
    public class WriteNotAppliedException : IOException
    {
        public WriteNotAppliedException(string message) : base(message) { }
    }

    public class TempResetUnclearException : IOException
    {
        public TempResetUnclearException(string message) : base(message) { }
    }

    public class InfoSection
    {
        public string Title;
        public List<KeyValuePair<string, string>> Items = new List<KeyValuePair<string, string>>();
        public InfoSection(string title) { Title = title; }
        public void Add(string key, string value) { Items.Add(new KeyValuePair<string, string>(key, value)); }

        public void AddOid(Snmp snmp, string key, string oid)
        {
            string v;
            try
            {
                SnmpValue sv = snmp.GetValue(oid);
                v = sv == null ? Lang.T("(keine Antwort)", "(no reply)") : sv.ToString();
            }
            catch (Exception e) { v = Lang.T("Fehler: ", "Error: ") + e.Message; }
            Add(key, v);
        }

        public static string ToText(IEnumerable<InfoSection> sections)
        {
            var sb = new StringBuilder();
            foreach (var sec in sections)
            {
                sb.AppendLine("[" + sec.Title + "]");
                foreach (var kv in sec.Items) sb.AppendLine("  " + kv.Key + ": " + kv.Value);
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    // ---------------------------------------------------------------- Statusblock "@BDC ST2"
    public class MaintenanceBox
    {
        public static string ResetsText(int n) { return n == 1 ? Lang.T("1 temporärer Reset", "1 temporary reset") : n + Lang.T(" temporäre Resets", " temporary resets"); }

        public int Index;
        public int State;        // 0 nicht voll, 1 fast voll, 2 voll
        public int ResetCount;   // -1 = unbekannt; sonst Zahl der bereits ausgefuehrten temporaeren Resets (laut epson_print_conf)
        public string StateText
        {
            get
            {
                switch (State)
                {
                    case 0: return Lang.T("nicht voll", "not full");
                    case 1: return Lang.T("fast voll", "nearly full");
                    case 2: return Lang.T("voll", "full");
                    default: return Lang.T("unbekannt (", "unknown (") + State + ")";
                }
            }
        }
    }

    // Schreiben abgebrochen, ohne dass klar ist, ob das letzte Byte noch ankam (keine Antwort, Zuruecklesen gescheitert)
    public class WriteUnclearException : IOException
    {
        public WriteUnclearException(string message, Exception inner) : base(message, inner) { }
    }

    public class PrinterStatus
    {
        // Kurzbeschreibung fuer den Verlauf: Zustand, Kissen, Tinte, Seiten und (falls lesbar) die Zaehlerstaende
        public string Summary(IList<Tuple<string, double>> levels)
        {
            var lines = new List<string>();
            if (Valid) lines.Add(Lang.T("Zustand: ", "State: ") + StatusText + Lang.T("; Fehler: ", "; error: ") + ErrorText);
            foreach (var b in Boxes)
                lines.Add(Lang.T("Tintenkissen ", "Ink pad ") + b.Index + ": " + b.StateText + (b.ResetCount >= 0 ? Lang.T(", bisher ", ", so far ") + MaintenanceBox.ResetsText(b.ResetCount) : ""));
            if (Inks.Count > 0) lines.Add(Lang.T("Tinte: ", "Ink: ") + string.Join(", ", Inks.Select(i => i.Key + " " + i.Value + " %")));
            if (PaperCounts != null) lines.Add(Lang.T("Seiten gesamt: ", "Total pages: ") + PaperCounts[1].ToString("N0"));
            if (levels != null && levels.Count > 0)
                lines.Add(Lang.T("Zähler: ", "Counters: ") + string.Join(", ", levels.Select(l => l.Item1 + " " + l.Item2.ToString("0.00") + " %")));
            return string.Join("\n", lines);
        }

        public int StatusCode = -1;
        public int ErrorCode = -1;
        public string Serial;       // zur Anzeige (getrimmt)
        public string SerialRaw;    // genau wie gemeldet, fuer den rw-Hash und den Geraetevergleich
        public List<string> Warnings = new List<string>();
        public long[] PaperCounts;  // normal, Seiten, Farbe, Schwarzweiss, leer (Feld 0x36)
        public int CleaningTime = int.MinValue;
        public int[] InkReplacements;   // Feld 0x45, Deutung laut Original unbestaetigt
        public int MaintenanceBoxReplacements = -1; // Feld 0x46, Deutung laut Original unbestaetigt
        public List<MaintenanceBox> Boxes = new List<MaintenanceBox>();
        public List<KeyValuePair<string, int>> Inks = new List<KeyValuePair<string, int>>();
        public bool Valid;

        static readonly Dictionary<int, string[]> ErrorTexts = new Dictionary<int, string[]>
        {
            { 0x00, new[] { "Schwerer Fehler", "Fatal error" } }, { 0x01, new[] { "Andere Schnittstelle aktiv", "Other interface in use" } }, { 0x02, new[] { "Abdeckung offen", "Cover open" } },
            { 0x04, new[] { "Papierstau", "Paper jam" } }, { 0x05, new[] { "Tinte leer", "Ink out" } }, { 0x06, new[] { "Papier leer", "Paper out" } },
            { 0x0C, new[] { "Papierformat, Papiertyp oder Papierweg falsch", "Wrong paper size, type or path" } },
            { 0x10, new[] { "Tintenkissen voll (Zähler übergelaufen)", "Ink pads full (counter overflow)" } }, { 0x12, new[] { "Doppeleinzug", "Double feed" } },
            { 0x22, new[] { "Wartungsbox fehlt", "Maintenance box missing" } }, { 0x37, new[] { "Scanner oder Frontabdeckung offen", "Scanner or front cover open" } },
            { 0x41, new[] { "Wartung erforderlich", "Service required" } }, { 0x47, new[] { "Drucken gesperrt", "Printing locked" } }, { 0x4A, new[] { "Wartungsbox fast voll", "Maintenance box nearly full" } },
            { 0x11, new[] { "Warte auf Rückkehr aus der Abreißposition", "Waiting to return from tear-off position" } }, { 0x1A, new[] { "Tintenabdeckung offen", "Ink cover open" } },
            { 0x1C, new[] { "Schneidefehler", "Cutter error" } }, { 0x1D, new[] { "Papierstau im Schneidwerk", "Cutter jam" } }, { 0x25, new[] { "Rückwärtige Abdeckung offen", "Rear cover open" } },
            { 0x29, new[] { "CD-Fach nicht eingesetzt", "CD tray not inserted" } }, { 0x2A, new[] { "Fehler beim Lesen der Speicherkarte", "Memory card read error" } }, { 0x2B, new[] { "Fachabdeckung offen", "Tray cover open" } },
            { 0x2C, new[] { "Tintenpatronen-Überlauf", "Ink cartridge overflow" } }, { 0x2F, new[] { "Akkuspannung fehlerhaft", "Battery voltage error" } }, { 0x30, new[] { "Akkutemperatur fehlerhaft", "Battery temperature error" } },
            { 0x31, new[] { "Akku leer", "Battery empty" } }, { 0x33, new[] { "Erstbefüllung nicht möglich", "Initial ink fill not possible" } }, { 0x36, new[] { "Abdeckung der Wartungsbox offen", "Maintenance box cover open" } },
            { 0x4B, new[] { "Treiber passt nicht", "Driver mismatch" } },
        };

        static readonly Dictionary<int, string[]> WarningTexts = new Dictionary<int, string[]>
        {
            { 0x10, new[] { "Tinte niedrig (Schwarz oder Gelb)", "Ink low (black or yellow)" } }, { 0x11, new[] { "Tinte niedrig (Magenta)", "Ink low (magenta)" } }, { 0x12, new[] { "Tinte niedrig (Gelb oder Cyan)", "Ink low (yellow or cyan)" } },
            { 0x13, new[] { "Tinte niedrig (Cyan oder Mattschwarz)", "Ink low (cyan or matte black)" } }, { 0x14, new[] { "Tinte niedrig (Fotoschwarz)", "Ink low (photo black)" } }, { 0x15, new[] { "Tinte niedrig (Rot)", "Ink low (red)" } },
            { 0x16, new[] { "Tinte niedrig (Blau)", "Ink low (blue)" } }, { 0x17, new[] { "Tinte niedrig (Glanzoptimierer)", "Ink low (gloss optimizer)" } }, { 0x44, new[] { "Nur-Schwarz-Modus", "Black-only mode" } },
            { 0x51, new[] { "Reinigung gesperrt (Cyan)", "Cleaning disabled (cyan)" } }, { 0x52, new[] { "Reinigung gesperrt (Magenta)", "Cleaning disabled (magenta)" } }, { 0x53, new[] { "Reinigung gesperrt (Gelb)", "Cleaning disabled (yellow)" } },
            { 0x54, new[] { "Reinigung gesperrt (Schwarz)", "Cleaning disabled (black)" } },
        };

        static readonly Dictionary<int, string[]> InkNames = new Dictionary<int, string[]>
        {
            { 0x01, new[] { "Schwarz", "Black" } }, { 0x03, new[] { "Cyan", "Cyan" } }, { 0x04, new[] { "Magenta", "Magenta" } }, { 0x05, new[] { "Gelb", "Yellow" } },
            { 0x06, new[] { "Hell-Cyan", "Light cyan" } }, { 0x07, new[] { "Hell-Magenta", "Light magenta" } }, { 0x0A, new[] { "Hellschwarz", "Light black" } }, { 0x0B, new[] { "Mattschwarz", "Matte black" } },
            { 0x0F, new[] { "Hell-Hellschwarz", "Light light black" } }, { 0x10, new[] { "Orange", "Orange" } }, { 0x11, new[] { "Grün", "Green" } },
        };

        // Fehlertext ohne Code, z.B. "Tintenkissen voll (Zähler übergelaufen)"
        public string ErrorName
        {
            get
            {
                if (ErrorCode < 0) return Lang.T("kein Fehler", "no error");
                string[] t;
                return ErrorTexts.TryGetValue(ErrorCode, out t) ? Lang.T(t) : Lang.T("unbekannter Fehler", "unknown error");
            }
        }

        public string ErrorText
        {
            get
            {
                if (ErrorCode < 0) return Lang.T("keiner", "none");
                string[] t;
                return (ErrorTexts.TryGetValue(ErrorCode, out t) ? Lang.T(t) : Lang.T("unbekannt", "unknown")) + " (Code 0x" + ErrorCode.ToString("X2") + ")";
            }
        }

        public string StatusText
        {
            get
            {
                switch (StatusCode)
                {
                    case 0: return Lang.T("Fehler", "Error");
                    case 1: return Lang.T("Druckt Testseite", "Printing test page");
                    case 2: return Lang.T("Beschäftigt", "Busy");
                    case 3: return Lang.T("Wartet", "Waiting");
                    case 4: return Lang.T("Bereit", "Ready");
                    case 5: return Lang.T("Pausiert", "Paused");
                    case 7: return Lang.T("Reinigung", "Cleaning");
                    case 8: return Lang.T("Auslieferungszustand (nicht eingerichtet)", "Factory state (not set up)");
                    case 10: return Lang.T("Fährt herunter", "Shutting down");
                    case 15: return Lang.T("Düsentest", "Nozzle check");
                    case 17: return Lang.T("Lädt", "Charging");
                    default: return StatusCode < 0 ? Lang.T("unbekannt", "unknown") : "Code " + StatusCode;
                }
            }
        }

        public static PrinterStatus Parse(byte[] d)
        {
            var s = new PrinterStatus();
            if (d == null) return s;
            byte[] marker = Encoding.ASCII.GetBytes("BDC ST2\r\n");
            int start = IndexOf(d, marker);
            if (start < 0) return s;
            int p = start + marker.Length;
            if (p + 2 > d.Length) return s;
            int len = d[p] | (d[p + 1] << 8);
            p += 2;
            int end = Math.Min(d.Length, p + len);
            s.Valid = true;
            while (p + 2 <= end)
            {
                int type = d[p], l = d[p + 1];
                p += 2;
                if (p + l > end) break;
                if (type == 0x01 && l >= 1) s.StatusCode = d[p];
                else if (type == 0x02 && l >= 1) s.ErrorCode = d[p];
                else if (type == 0x0F && l >= 1 && d[p] >= 3)
                {
                    int step = d[p];
                    for (int i = 1; i + 2 < l; i += step)
                    {
                        string[] name;
                        s.Inks.Add(new KeyValuePair<string, int>(InkNames.TryGetValue(d[p + i], out name) ? Lang.T(name)
                            : Lang.T("Farbe 0x", "Colour 0x") + d[p + i].ToString("X2"), d[p + i + 2]));
                    }
                }
                else if (type == 0x40)
                {
                    s.SerialRaw = Encoding.ASCII.GetString(d, p, l);
                    s.Serial = Snmp.Clean(s.SerialRaw);
                }
                else if (type == 0x04)
                    for (int i = 0; i < l; i++)
                    {
                        string[] w;
                        s.Warnings.Add(WarningTexts.TryGetValue(d[p + i], out w) ? Lang.T(w) : Lang.T("unbekannte Warnung 0x", "unknown warning 0x") + d[p + i].ToString("X2"));
                    }
                else if (type == 0x36 && l == 20)
                {
                    s.PaperCounts = new long[5];
                    for (int i = 0; i < 5; i++) s.PaperCounts[i] = BitConverter.ToInt32(d, p + 4 * i);
                }
                else if (type == 0x0C && l >= 1 && l <= 4)
                {
                    int v = 0;
                    for (int i = l - 1; i >= 0; i--) v = (v << 8) | d[p + i];
                    if ((d[p + l - 1] & 0x80) != 0 && l < 4) v -= 1 << (8 * l);
                    s.CleaningTime = v;
                }
                else if (type == 0x45 && l == 4) s.InkReplacements = new int[] { d[p], d[p + 1], d[p + 2], d[p + 3] };
                else if (type == 0x46 && l == 1) s.MaintenanceBoxReplacements = d[p];
                else if (type == 0x37 && l >= 1)
                {
                    int n = d[p];
                    if (n == 1 || n == 2)
                    {
                        int j = 1;
                        for (int i = 1; i + n - 1 < l; i += n)
                            s.Boxes.Add(new MaintenanceBox { Index = j++, State = d[p + i], ResetCount = n > 1 ? d[p + i + 1] : -1 });
                    }
                }
                p += l;
            }
            return s;
        }

        static int IndexOf(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int k = 0;
                while (k < needle.Length && hay[i + k] == needle[k]) k++;
                if (k == needle.Length) return i;
            }
            return -1;
        }
    }

    // ---------------------------------------------------------------- Backup-Datei
    // Dauerhafter Verlauf aller echten Aktionen (keine Probelaeufe), eine Zeile je Aktion
    public static class Backup
    {
        const long MaxSize = 64 * 1024;

        public class Data
        {
            public string Model, Serial, Device;
            public Dictionary<int, byte> Values = new Dictionary<int, byte>();
        }

        // Format: Kopfzeilen mit "#", danach "adresse=wert" (dezimal).
        public static string Save(string folder, EpsonPrinter p, string serial, Dictionary<int, byte> values, string reason)
        {
            Directory.CreateDirectory(folder);
            var sb = new StringBuilder();
            sb.AppendLine("# InkReset EEPROM-Backup");
            sb.AppendLine("# Anlass: " + Header(reason));
            sb.AppendLine("# Drucker: " + Header(p.Description));
            sb.AppendLine("# Modell: " + Header(p.Model.Name));
            sb.AppendLine("# Seriennummer: " + Header(serial));
            sb.AppendLine("# Zeit: " + DateTime.Now.ToString("s"));
            foreach (var kv in values) sb.AppendLine(kv.Key + "=" + kv.Value);
            // Two backups within the same millisecond: append a counter instead of failing. Never overwrite a file.
            string stamp = "inkreset-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string file = null;
            FileStream fs = null;
            for (int n = 0; fs == null; n++)
            {
                file = Path.Combine(folder, stamp + (n == 0 ? "" : "-" + n) + ".txt");
                try { fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write); }
                catch (IOException) when (n < 99 && File.Exists(file)) { }
            }
            using (fs)
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
                w.Write(sb.ToString());
            return file;
        }

        // Kopfwerte stammen teils vom Geraet: keine Steuerzeichen, damit sie keine Datenzeilen erzeugen koennen.
        static string Header(string s) { return Snmp.Clean(s ?? "?"); }

        static string Once(string old, string value, string what)
        {
            if (old != null) throw new FormatException(Lang.T("Die Kopfzeile „", "The header line “") + what + Lang.T("“ steht mehrfach in der Datei.", "” appears more than once in the file."));
            return value;
        }

        // allowed: nur diese Adressen duerfen in der Datei stehen (Schutz vor beliebigen EEPROM-Schreibzugriffen).
        public static Data Load(string file, ICollection<int> allowed)
        {
            if (new FileInfo(file).Length > MaxSize) throw new FormatException(Lang.T("Die Datei ist zu groß für ein InkReset-Backup.", "The file is too large for an InkReset backup."));
            var d = new Data();
            foreach (string line in File.ReadAllLines(file))
            {
                string t = line.Trim();
                if (t.StartsWith("# Modell: ", StringComparison.Ordinal)) d.Model = Once(d.Model, t.Substring(10).Trim(), "Modell");
                else if (t.StartsWith("# Seriennummer: ", StringComparison.Ordinal)) d.Serial = Once(d.Serial, t.Substring(16).Trim(), "Seriennummer");
                else if (t.StartsWith("# Drucker: ", StringComparison.Ordinal)) d.Device = Once(d.Device, t.Substring(11).Trim(), "Drucker");
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] kv = t.Split('=');
                int addr; byte val;
                if (kv.Length != 2 || !int.TryParse(kv[0], out addr) || !byte.TryParse(kv[1], out val))
                    throw new FormatException(Lang.T("Ungültige Zeile in der Backup-Datei: ", "Invalid line in the backup file: ") + Snmp.Clean(t));
                if (!allowed.Contains(addr))
                    throw new FormatException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" gehört nicht zu den Tintenkissen-Zählern dieses Modells. Die Datei wird nicht verwendet.", " does not belong to this model's ink pad counters. The file is not used."));
                if (d.Values.ContainsKey(addr)) throw new FormatException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" steht doppelt in der Datei.", " appears twice in the file."));
                d.Values[addr] = val;
            }
            if (d.Values.Count == 0) throw new FormatException(Lang.T("Die Datei enthält keine Werte.", "The file contains no values."));
            return d;
        }
    }
}
