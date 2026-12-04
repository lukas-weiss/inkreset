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

        public static PrinterModel Find(string description)
        {
            if (description == null) return null;
            foreach (var m in Known)
                if (description.IndexOf(m.Name, StringComparison.OrdinalIgnoreCase) >= 0) return m;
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

    // ---------------------------------------------------------------- SNMP v1, nur GET
    public class Snmp
    {
        readonly IPEndPoint endpoint;
        readonly string community;
        int requestId = new Random().Next(1, 1 << 30);
        public int TimeoutMs = 3000;
        public int Retries = 2;

        public Snmp(string host, string community = "public")
        {
            IPAddress ip;
            if (!IPAddress.TryParse(host.Trim(), out ip))
                ip = Dns.GetHostAddresses(host.Trim()).First(a => a.AddressFamily == AddressFamily.InterNetwork);
            endpoint = new IPEndPoint(ip, 161);
            this.community = community;
        }

        public byte[] Get(uint[] oid)
        {
            int id = ++requestId;
            byte[] request = BuildGet(id, oid);
            for (int attempt = 0; ; attempt++)
            {
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = TimeoutMs;
                    udp.Connect(endpoint);
                    udp.Send(request, request.Length);
                    try
                    {
                        while (true)
                        {
                            IPEndPoint from = null;
                            byte[] resp = udp.Receive(ref from);
                            byte[] value;
                            if (ParseResponse(resp, id, out value)) return value;
                        }
                    }
                    catch (SocketException)
                    {
                        if (attempt >= Retries)
                            throw new IOException("Keine Antwort vom Drucker (" + endpoint.Address + "). Ist er an und im selben Netz?");
                    }
                }
            }
        }

        public string GetString(string dottedOid)
        {
            byte[] v = Get(dottedOid.Split('.').Select(uint.Parse).ToArray());
            return v == null ? null : Encoding.ASCII.GetString(v);
        }

        byte[] BuildGet(int id, uint[] oid)
        {
            byte[] varbind = Tlv(0x30, Concat(Tlv(0x06, EncodeOid(oid)), new byte[] { 0x05, 0x00 }));
            byte[] pdu = Tlv(0xA0, Concat(Int(id), Int(0), Int(0), Tlv(0x30, varbind)));
            return Tlv(0x30, Concat(Int(0), Tlv(0x04, Encoding.ASCII.GetBytes(community)), pdu));
        }

        static byte[] EncodeOid(uint[] oid)
        {
            var b = new List<byte> { (byte)(oid[0] * 40 + oid[1]) };
            for (int i = 2; i < oid.Length; i++)
            {
                uint v = oid[i];
                var tmp = new Stack<byte>();
                tmp.Push((byte)(v & 0x7F));
                v >>= 7;
                while (v > 0) { tmp.Push((byte)(0x80 | (v & 0x7F))); v >>= 7; }
                b.AddRange(tmp);
            }
            return b.ToArray();
        }

        static byte[] Int(int v)
        {
            var bytes = BitConverter.GetBytes(v).Reverse().ToList();
            while (bytes.Count > 1 && ((bytes[0] == 0 && (bytes[1] & 0x80) == 0) || (bytes[0] == 0xFF && (bytes[1] & 0x80) != 0)))
                bytes.RemoveAt(0);
            return Tlv(0x02, bytes.ToArray());
        }

        static byte[] Tlv(byte tag, byte[] content)
        {
            var b = new List<byte> { tag };
            int n = content.Length;
            if (n < 128) b.Add((byte)n);
            else if (n < 256) { b.Add(0x81); b.Add((byte)n); }
            else { b.Add(0x82); b.Add((byte)(n >> 8)); b.Add((byte)n); }
            b.AddRange(content);
            return b.ToArray();
        }

        static byte[] Concat(params byte[][] parts) { return parts.SelectMany(p => p).ToArray(); }

        // Liest Tag/Laenge an pos, gibt Inhaltsbeginn und -laenge zurueck.
        static void ReadTlv(byte[] d, ref int pos, out byte tag, out int start, out int len)
        {
            tag = d[pos++];
            int l = d[pos++];
            if ((l & 0x80) != 0)
            {
                int n = l & 0x7F; l = 0;
                for (int i = 0; i < n; i++) l = (l << 8) | d[pos++];
            }
            start = pos; len = l;
        }

        static int ReadInt(byte[] d, int start, int len)
        {
            int v = (d[start] & 0x80) != 0 ? -1 : 0;
            for (int i = 0; i < len; i++) v = (v << 8) | d[start + i];
            return v;
        }

        static bool ParseResponse(byte[] d, int expectedId, out byte[] value)
        {
            value = null;
            try
            {
                int pos = 0; byte tag; int s, l;
                ReadTlv(d, ref pos, out tag, out s, out l);          // Message
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // Version
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // Community
                ReadTlv(d, ref pos, out tag, out s, out l);          // PDU
                if (tag != 0xA2) return false;
                ReadTlv(d, ref pos, out tag, out s, out l); int id = ReadInt(d, s, l); pos = s + l;
                if (id != expectedId) return false;
                ReadTlv(d, ref pos, out tag, out s, out l); int err = ReadInt(d, s, l); pos = s + l;
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // error index
                ReadTlv(d, ref pos, out tag, out s, out l);          // varbind list
                ReadTlv(d, ref pos, out tag, out s, out l);          // varbind
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // OID
                ReadTlv(d, ref pos, out tag, out s, out l);          // Wert
                if (err != 0 || tag == 0x05 || tag == 0x80 || tag == 0x81) { value = null; return true; }
                value = new byte[l];
                Array.Copy(d, s, value, 0, l);
                return true;
            }
            catch (IndexOutOfRangeException) { return false; }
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
                throw new IOException("Adresse " + addr + " nicht lesbar (Antwort: " + Printable(txt) + "). Falscher Schluessel oder gesperrte Firmware?");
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
                throw new IOException("Der Drucker hat den temporaeren Reset nicht bestaetigt (Antwort: " + Printable(txt) + ").");
        }

        public static string Printable(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s) sb.Append(ch >= 32 && ch < 127 ? ch.ToString() : "\\x" + ((int)ch).ToString("X2"));
            return sb.Length == 0 ? "(leer)" : sb.ToString();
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

        public string StatusText
        {
            get
            {
                switch (StatusCode)
                {
                    case 0: return "Fehler";
                    case 1: return "Druckt Testseite";
                    case 2: return "Beschaeftigt";
                    case 3: return "Wartet";
                    case 4: return "Bereit";
                    case 5: return "Pausiert";
                    case 7: return "Reinigung";
                    case 10: return "Faehrt herunter";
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
            while (p + 2 <= end)
            {
                int type = d[p], l = d[p + 1];
                p += 2;
                if (p + l > end) break;
                if (type == 0x01 && l >= 1) s.StatusCode = d[p];
                else if (type == 0x02 && l >= 1) s.ErrorCode = d[p];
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
        // Format: Kopfzeilen mit "#", danach "adresse=wert" (dezimal).
        public static string Save(string folder, EpsonPrinter p, Dictionary<int, byte> values)
        {
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "inkreset-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            var sb = new StringBuilder();
            sb.AppendLine("# InkReset EEPROM-Backup");
            sb.AppendLine("# Drucker: " + p.Description);
            sb.AppendLine("# Modell: " + p.Model.Name);
            sb.AppendLine("# Zeit: " + DateTime.Now.ToString("s"));
            foreach (var kv in values) sb.AppendLine(kv.Key + "=" + kv.Value);
            File.WriteAllText(file, sb.ToString());
            return file;
        }

        public static Dictionary<int, byte> Load(string file, out string model)
        {
            model = null;
            var d = new Dictionary<int, byte>();
            foreach (string line in File.ReadAllLines(file))
            {
                string t = line.Trim();
                if (t.StartsWith("# Modell: ")) model = t.Substring(10).Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                string[] kv = t.Split('=');
                if (kv.Length != 2) throw new FormatException("Ungueltige Zeile in der Backup-Datei: " + t);
                d[int.Parse(kv[0])] = byte.Parse(kv[1]);
            }
            return d;
        }
    }
}
