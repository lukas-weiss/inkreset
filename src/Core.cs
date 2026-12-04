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
        public string Name;
        public int[] Addresses;   // niederwertigstes Byte zuerst
        public double Divider;    // Rohwert / Divider = Prozent
        public WasteCounter(string name, int[] addresses, double divider)
        {
            Name = name; Addresses = addresses; Divider = divider;
        }
    }

    public class PrinterModel
    {
        public string Name;
        public byte[] ReadKey;
        public string WriteKey;
        public WasteCounter[] Counters;
        // Adresse -> Wert, in dieser Reihenfolge schreiben
        public List<KeyValuePair<int, byte>> ResetValues;

        public static readonly PrinterModel[] Known = new PrinterModel[]
        {
            new PrinterModel
            {
                Name = "ET-4800",
                ReadKey = new byte[] { 74, 54 },
                WriteKey = "Maribaya",
                Counters = new[]
                {
                    new WasteCounter("Haupt-Tintenkissen", new[] { 48, 49, 47 }, 63.46),
                    new WasteCounter("Randlos-Tintenkissen", new[] { 50, 51, 47 }, 34.16),
                    new WasteCounter("Drittes Tintenkissen", new[] { 252, 253, 254 }, 13.0),
                },
                ResetValues = new List<KeyValuePair<int, byte>>
                {
                    P(48, 0), P(49, 0), P(47, 0), P(52, 0), P(53, 0), P(54, 94), P(50, 0),
                    P(51, 0), P(55, 94), P(28, 0), P(252, 0), P(253, 0), P(254, 0), P(255, 94),
                },
            },
        };

        static KeyValuePair<int, byte> P(int a, byte v) { return new KeyValuePair<int, byte>(a, v); }

        // Exakter Vergleich mit den bekannten Beschreibungen, kein Teilstring: "EPSON ET-4800 Series" oder "ET-4800".
        public static PrinterModel Find(string description)
        {
            if (description == null) return null;
            string d = description.Trim();
            foreach (var m in Known)
                if (d.Equals("EPSON " + m.Name + " Series", StringComparison.OrdinalIgnoreCase) ||
                    d.Equals("EPSON " + m.Name, StringComparison.OrdinalIgnoreCase) ||
                    d.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) return m;
            return null;
        }

        // Alle Adressen, die gesichert werden muessen, bevor geschrieben wird.
        public int[] BackupAddresses()
        {
            var set = new SortedSet<int>(ResetValues.Select(p => p.Key));
            foreach (var c in Counters) foreach (var a in c.Addresses) set.Add(a);
            return set.ToArray();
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

        public string Connect()
        {
            Description = Snmp.GetString(OidModel);
            if (string.IsNullOrEmpty(Description))
                Description = Snmp.GetString("1.3.6.1.2.1.1.1.0");
            Model = PrinterModel.Find(Description);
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
                throw new IOException("Adresse " + addr + " nicht lesbar (Antwort: " + Printable(txt) + "). Falscher Schlüssel oder gesperrte Firmware?");
            if (Convert.ToInt32(m.Groups[1].Value, 16) != addr)
                throw new IOException("Drucker meldet andere Adresse als angefragt (" + m.Groups[1].Value + " statt " + addr + ").");
            return Convert.ToByte(m.Groups[2].Value, 16);
        }

        // Schreibt ein Byte und prueft es durch erneutes Lesen.
        public void WriteByte(int addr, byte value)
        {
            byte[] r = Snmp.Get(WriteOid(addr, value));
            string txt = r == null ? "" : Encoding.ASCII.GetString(r);
            if (!txt.Contains(":OK;"))
                throw new IOException("Schreiben an Adresse " + addr + " abgelehnt (Antwort: " + Printable(txt) + ").");
            byte back = ReadByte(addr);
            if (back != value)
                throw new IOException("Adresse " + addr + " zeigt nach dem Schreiben " + back + " statt " + value + ". Die Firmware hat den Wert verworfen.");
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
            return m.Success ? m.Groups[1].Value : null;
        }

        public PrinterStatus ReadStatus()
        {
            byte[] r = Snmp.Get(CtrlOid("st", new byte[] { 1 }));
            return PrinterStatus.Parse(r);
        }

        // Prueft vor dem Schreiben, ob unter der IP noch dasselbe Geraet antwortet (Seriennummer).
        public void CheckSameDevice(string expectedSerial)
        {
            if (string.IsNullOrEmpty(expectedSerial)) throw new IOException("Die Seriennummer des Druckers ist unbekannt. Bitte neu verbinden.");
            PrinterStatus now = ReadStatus();
            if (now.Serial != expectedSerial)
                throw new IOException("Unter " + Snmp.Address + " antwortet jetzt ein anderes Gerät (Seriennummer " + (now.Serial ?? "?") +
                                      " statt " + expectedSerial + "). Abgebrochen, bitte neu verbinden.");
        }

        // Epsons eingebauter "temporaerer Reset" (rw). Braucht nur die Seriennummer, kein
        // EEPROM-Schluessel. Die Anzahl ist pro Kissen begrenzt (siehe MaintenanceBoxes).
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
            byte[] r = Snmp.Get(CtrlOid("rw", TempResetPayload(serial)));
            string txt = r == null ? "" : Encoding.ASCII.GetString(r);
            if (!(txt.Contains("rw:") && txt.Contains(":OK;")))
                throw new IOException("Der Drucker hat den temporären Reset nicht bestätigt (Antwort: " + Printable(txt) + ").");
        }

        // ---- Alles, was der Drucker ueber sich verraet (nur lesend)

        public List<InfoSection> CollectInfo()
        {
            var list = new List<InfoSection>();
            var dev = new InfoSection("Gerät");
            dev.Add("IP-Adresse", Snmp.Address.ToString());
            dev.AddOid(Snmp, "Modell", "1.3.6.1.2.1.25.3.2.1.3.1");
            dev.AddOid(Snmp, "Systembeschreibung", "1.3.6.1.2.1.1.1.0");
            dev.AddOid(Snmp, "Gerätename im Netz", "1.3.6.1.2.1.1.5.0");
            dev.AddOid(Snmp, "Epson-Druckername", "1.3.6.1.4.1.1248.1.2.2.1.1.1.2.1");
            dev.AddOid(Snmp, "MAC-Adresse", "1.3.6.1.2.1.2.2.1.6.1");
            dev.AddOid(Snmp, "Laufzeit seit Einschalten", "1.3.6.1.2.1.1.3.0");
            dev.AddOid(Snmp, "Gedruckte Seiten gesamt", "1.3.6.1.2.1.43.10.2.1.4.1.1");
            dev.Add("Firmware", Try(() => ReadFirmware()));
            dev.AddOid(Snmp, "IEEE-1284-Geräte-ID", "1.3.6.1.4.1.11.2.3.9.1.1.7.0");
            list.Add(dev);

            var st = new InfoSection("Status (Statusblock des Druckers)");
            PrinterStatus status = null;
            try { status = ReadStatus(); } catch (Exception e) { st.Add("Statusblock", "Fehler: " + e.Message); }
            if (status != null && status.Valid)
            {
                st.Add("Zustand", status.StatusText);
                st.Add("Fehler", status.ErrorText);
                st.Add("Seriennummer", status.Serial ?? "(nicht gemeldet)");
                foreach (var ink in status.Inks) st.Add("Tinte " + ink.Key, ink.Value + " %");
                foreach (var b in status.Boxes)
                    st.Add("Tintenkissen " + b.Index, b.StateText + (b.ResetCount >= 0 ? ", Epson-Reset-Zähler " + b.ResetCount : ""));
            }
            else if (status != null) st.Add("Statusblock", "keine gültige Antwort");
            list.Add(st);

            var acc = new InfoSection("Zugriff für InkReset");
            acc.Add("Modell bekannt", Model != null ? "ja (" + Model.Name + ")" : "nein");
            if (Model != null)
            {
                try
                {
                    foreach (var c in Model.Counters) acc.Add(c.Name + " (EEPROM)", ReadPercent(c).ToString("0.00") + " %");
                    acc.Add("EEPROM über Netzwerk", "lesbar");
                }
                catch (Exception e) { acc.Add("EEPROM über Netzwerk", "gesperrt (" + e.Message + ")"); }
            }
            list.Add(acc);
            return list;
        }

        static string Try(Func<string> f)
        {
            try { return f() ?? "(keine Antwort)"; }
            catch (Exception e) { return "Fehler: " + e.Message; }
        }

        public static string Printable(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s) sb.Append(ch >= 32 && ch < 127 ? ch.ToString() : "\\x" + ((int)ch).ToString("X2"));
            return sb.Length == 0 ? "(leer)" : sb.ToString();
        }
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
                v = sv == null ? "(keine Antwort)" : sv.ToString();
            }
            catch (Exception e) { v = "Fehler: " + e.Message; }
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
        public int Index;
        public int State;        // 0 nicht voll, 1 fast voll, 2 voll
        public int ResetCount;   // -1 = unbekannt; sonst verbleibende/erfolgte temporaere Resets laut Drucker
        public string StateText
        {
            get
            {
                switch (State)
                {
                    case 0: return "nicht voll";
                    case 1: return "fast voll";
                    case 2: return "voll";
                    default: return "unbekannt (" + State + ")";
                }
            }
        }
    }

    public class PrinterStatus
    {
        public int StatusCode = -1;
        public int ErrorCode = -1;
        public string Serial;
        public List<MaintenanceBox> Boxes = new List<MaintenanceBox>();
        public List<KeyValuePair<string, int>> Inks = new List<KeyValuePair<string, int>>();
        public bool Valid;

        static readonly Dictionary<int, string> ErrorTexts = new Dictionary<int, string>
        {
            { 0x00, "Schwerer Fehler" }, { 0x01, "Andere Schnittstelle aktiv" }, { 0x02, "Abdeckung offen" },
            { 0x04, "Papierstau" }, { 0x05, "Tinte leer" }, { 0x06, "Papier leer" },
            { 0x0C, "Papierformat, Papiertyp oder Papierweg falsch" },
            { 0x10, "Tintenkissen voll (Zähler übergelaufen)" }, { 0x12, "Doppeleinzug" },
            { 0x22, "Wartungsbox fehlt" }, { 0x37, "Scanner oder Frontabdeckung offen" },
            { 0x41, "Wartung erforderlich" }, { 0x47, "Drucken gesperrt" }, { 0x4A, "Wartungsbox fast voll" },
        };

        static readonly Dictionary<int, string> InkNames = new Dictionary<int, string>
        {
            { 0x01, "Schwarz" }, { 0x03, "Cyan" }, { 0x04, "Magenta" }, { 0x05, "Gelb" },
            { 0x06, "Hell-Cyan" }, { 0x07, "Hell-Magenta" }, { 0x0A, "Hellschwarz" }, { 0x0B, "Mattschwarz" },
        };

        // Fehlertext ohne Code, z.B. "Tintenkissen voll (Zähler übergelaufen)"
        public string ErrorName
        {
            get
            {
                if (ErrorCode < 0) return "kein Fehler";
                string t;
                return ErrorTexts.TryGetValue(ErrorCode, out t) ? t : "unbekannter Fehler";
            }
        }

        public string ErrorText
        {
            get
            {
                if (ErrorCode < 0) return "keiner";
                string t;
                return (ErrorTexts.TryGetValue(ErrorCode, out t) ? t : "unbekannt") + " (Code 0x" + ErrorCode.ToString("X2") + ")";
            }
        }

        public string StatusText
        {
            get
            {
                switch (StatusCode)
                {
                    case 0: return "Fehler";
                    case 1: return "Druckt Testseite";
                    case 2: return "Beschäftigt";
                    case 3: return "Wartet";
                    case 4: return "Bereit";
                    case 5: return "Pausiert";
                    case 7: return "Reinigung";
                    case 10: return "Fährt herunter";
                    default: return StatusCode < 0 ? "unbekannt" : "Code " + StatusCode;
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
                        string name;
                        if (!InkNames.TryGetValue(d[p + i], out name)) name = "Farbe 0x" + d[p + i].ToString("X2");
                        s.Inks.Add(new KeyValuePair<string, int>(name, d[p + i + 2]));
                    }
                }
                else if (type == 0x40) s.Serial = Encoding.ASCII.GetString(d, p, l).Trim('\0', ' ');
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
            string file = Path.Combine(folder, "inkreset-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".txt");
            var sb = new StringBuilder();
            sb.AppendLine("# InkReset EEPROM-Backup");
            sb.AppendLine("# Anlass: " + Header(reason));
            sb.AppendLine("# Drucker: " + Header(p.Description));
            sb.AppendLine("# Modell: " + Header(p.Model.Name));
            sb.AppendLine("# Seriennummer: " + Header(serial));
            sb.AppendLine("# Zeit: " + DateTime.Now.ToString("s"));
            foreach (var kv in values) sb.AppendLine(kv.Key + "=" + kv.Value);
            using (var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
                w.Write(sb.ToString());
            return file;
        }

        // Kopfwerte stammen teils vom Geraet: keine Steuerzeichen, damit sie keine Datenzeilen erzeugen koennen.
        static string Header(string s) { return Snmp.Clean(s ?? "?"); }

        // allowed: nur diese Adressen duerfen in der Datei stehen (Schutz vor beliebigen EEPROM-Schreibzugriffen).
        public static Data Load(string file, ICollection<int> allowed)
        {
            if (new FileInfo(file).Length > MaxSize) throw new FormatException("Die Datei ist zu groß für ein InkReset-Backup.");
            var d = new Data();
            foreach (string line in File.ReadAllLines(file))
            {
                string t = line.Trim();
                if (t.StartsWith("# Modell: ")) d.Model = t.Substring(10).Trim();
                else if (t.StartsWith("# Seriennummer: ")) d.Serial = t.Substring(16).Trim();
                else if (t.StartsWith("# Drucker: ")) d.Device = t.Substring(11).Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                string[] kv = t.Split('=');
                int addr; byte val;
                if (kv.Length != 2 || !int.TryParse(kv[0], out addr) || !byte.TryParse(kv[1], out val))
                    throw new FormatException("Ungültige Zeile in der Backup-Datei: " + Snmp.Clean(t));
                if (!allowed.Contains(addr))
                    throw new FormatException("Adresse " + addr + " gehört nicht zu den Tintenkissen-Zählern dieses Modells. Die Datei wird nicht verwendet.");
                if (d.Values.ContainsKey(addr)) throw new FormatException("Adresse " + addr + " steht doppelt in der Datei.");
                d.Values[addr] = val;
            }
            if (d.Values.Count == 0) throw new FormatException("Die Datei enthält keine Werte.");
            return d;
        }
    }
}
