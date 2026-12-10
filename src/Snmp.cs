// InkReset: SNMP v1, nur GET, selbst kodiert (BER). Dazu die Suche nach Druckern im lokalen Netz.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace InkReset
{
    // Ein SNMP-Wert mit BER-Typ. Data ist der rohe Inhalt.
    public class SnmpValue
    {
        public byte Tag;
        public byte[] Data;

        public bool IsMissing { get { return Tag == 0x05 || Tag == 0x80 || Tag == 0x81 || Tag == 0x82; } }

        public override string ToString()
        {
            if (Data == null || IsMissing) return Lang.T("(nicht vorhanden)", "(not present)");
            switch (Tag)
            {
                case 0x02:
                case 0x41:
                case 0x42:
                case 0x46:   // Integer, Counter32, Gauge32, Counter64
                    return ToLong().ToString("N0");
                case 0x43:                                      // TimeTicks (1/100 s)
                    var t = TimeSpan.FromSeconds(ToLong() / 100.0);
                    return string.Format(Lang.T("{0} Tage {1:00}:{2:00}:{3:00}", "{0} days {1:00}:{2:00}:{3:00}"), (int)t.TotalDays, t.Hours, t.Minutes, t.Seconds);
                case 0x40:                                      // IpAddress
                    return Data.Length == 4 ? new IPAddress(Data).ToString() : Hex();
                case 0x04:                                      // Octet String
                    return IsPrintable() ? Snmp.Clean(Encoding.ASCII.GetString(Data)) : Hex();
                default:
                    return Hex();
            }
        }

        public long ToLong()
        {
            long v = Data.Length > 0 && Tag == 0x02 && (Data[0] & 0x80) != 0 ? -1 : 0;
            foreach (byte b in Data) v = (v << 8) | b;
            return v;
        }

        public string Hex() { return BitConverter.ToString(Data).Replace('-', ':'); }

        bool IsPrintable()
        {
            if (Data.Length == 0) return true;
            int end = Data.Length;
            while (end > 0 && Data[end - 1] == 0) end--;
            for (int i = 0; i < end; i++) if (Data[i] < 0x20 && Data[i] != '\r' && Data[i] != '\n' && Data[i] != '\t' || Data[i] > 0x7E) return false;
            return true;
        }
    }

    public class Snmp
    {
        readonly IPEndPoint endpoint;
        readonly string community;
        int requestId = new Random().Next(1, 1 << 30);
        public int TimeoutMs = 3000;
        public int Retries = 2;

        public IPAddress Address { get { return endpoint == null ? IPAddress.None : endpoint.Address; } }

        // Wohin die Befehle gehen, fuer Anzeige, Bestaetigung und Verlauf (ueber USB: „USB (usbprint)“)
        public virtual string Target { get { return Address.ToString(); } }
        public virtual string TargetLabel { get { return Lang.T("IP-Adresse", "IP address"); } }

        // Fuer Test-Doubles, die GetValue ueberschreiben und kein Netz brauchen
        protected Snmp() { community = "public"; }

        // Broadcast-Adresse eines eigenen Netzes (z. B. 192.168.178.255 bei /24)
        static bool IsLocalBroadcast(IPAddress ip)
        {
            try
            {
                uint target = ToUInt(ip);
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        uint mask = ToUInt(ua.IPv4Mask);
                        if (mask == 0xFFFFFFFF || mask == 0) continue;
                        if ((ToUInt(ua.Address) | ~mask) == target) return true;
                    }
            }
            catch (Exception) { }
            return false;
        }

        public Snmp(string host, string community = "public")
        {
            IPAddress ip;
            host = host.Trim();
            bool dotted = System.Text.RegularExpressions.Regex.IsMatch(host, @"^\d{1,3}(\.\d{1,3}){3}$");
            // Fuehrende Nullen liest Windows als Oktalzahl (192.168.178.045 waere .37): lieber ablehnen
            if (dotted && host.Split('.').Any(o => o.Length > 1 && o[0] == '0'))
                throw new ArgumentException(Lang.T("Bitte die IP-Adresse ohne führende Nullen schreiben, z. B. 192.168.178.45 statt 192.168.178.045.", "Please write the IP address without leading zeros, e.g. 192.168.178.45 instead of 192.168.178.045."));
            if (dotted)
            {
                if (!IPAddress.TryParse(host, out ip) || host.Split('.').Any(o => int.Parse(o) > 255))
                    throw new ArgumentException(Lang.T("Ungültige IP-Adresse: ", "Invalid IP address: ") + host);
                byte first = ip.GetAddressBytes()[0];
                if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.Broadcast) || first >= 224 || IsLocalBroadcast(ip))
                    throw new ArgumentException(Lang.T("Das ist keine Geräteadresse: ", "That is not a device address: ") + host);
            }
            else if (System.Text.RegularExpressions.Regex.IsMatch(host, @"[A-Za-z]"))
            {
                ip = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ip == null) throw new ArgumentException(Lang.T("Name nicht auflösbar: ", "Name cannot be resolved: ") + host);
            }
            else throw new ArgumentException(Lang.T("Bitte eine vollständige IP-Adresse wie 192.168.178.37 angeben.", "Please enter a complete IP address such as 192.168.178.37."));
            endpoint = new IPEndPoint(ip, 161);
            this.community = community;
        }

        public SnmpValue GetValue(uint[] oid) { return GetValue(oid, Retries); }

        // retries = 0 fuer Befehle, die nicht doppelt ankommen duerfen (z.B. der temporaere Reset)
        public virtual SnmpValue GetValue(uint[] oid, int retries)
        {
            int id = ++requestId;
            byte[] request = BuildGet(community, id, oid);
            for (int attempt = 0; ; attempt++)
            {
                using (var udp = new UdpClient())
                {
                    udp.Connect(endpoint);
                    udp.Send(request, request.Length);
                    // Feste Frist pro Versuch: Fremde oder falsche Pakete verlaengern sie nicht.
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        while (clock.ElapsedMilliseconds < TimeoutMs)
                        {
                            udp.Client.ReceiveTimeout = (int)Math.Max(1, TimeoutMs - clock.ElapsedMilliseconds);
                            IPEndPoint from = null;
                            byte[] resp = udp.Receive(ref from);
                            int respId; SnmpValue value;
                            if (from.Address.Equals(endpoint.Address) && from.Port == endpoint.Port
                                && ParseResponse(resp, out respId, out value) && respId == id) return value;
                        }
                    }
                    catch (SocketException) { }
                    if (attempt >= retries)
                        throw new IOException(Lang.T("Keine Antwort vom Drucker (", "No reply from the printer (") + endpoint.Address + Lang.T("). Ist er eingeschaltet und im selben Netz?", "). Is it switched on and in the same network?"));
                }
            }
        }

        // Rohe Bytes oder null, wenn der Drucker den Wert nicht kennt.
        public byte[] Get(uint[] oid) { return Get(oid, Retries); }

        public byte[] Get(uint[] oid, int retries)
        {
            SnmpValue v = GetValue(oid, retries);
            return v == null || v.IsMissing ? null : v.Data;
        }

        public SnmpValue GetValue(string dottedOid) { return GetValue(ParseOid(dottedOid)); }

        public string GetString(string dottedOid)
        {
            byte[] v = Get(ParseOid(dottedOid));
            return v == null ? null : Clean(Encoding.ASCII.GetString(v));
        }

        // Geraetetexte sind fremde Daten: Steuerzeichen (auch Zeilenumbrueche) durch Leerzeichen ersetzen und kuerzen.
        public static string Clean(string s)
        {
            if (s == null) return null;
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s.TrimEnd('\0')) sb.Append(ch < 0x20 || ch == 0x7F ? ' ' : ch);
            string r = sb.ToString().Trim();
            return r.Length > 200 ? r.Substring(0, 200) + "…" : r;
        }

        public static uint[] ParseOid(string dotted) { return dotted.Split('.').Select(uint.Parse).ToArray(); }

        // ------------------------------------------------------------ Suche im Netz

        public class Found
        {
            public IPAddress Address;
            public string Description;
        }

        // Fragt alle Adressen der eigenen IPv4-Netze (bis /22) und deren Broadcast nach der
        // Geraetebeschreibung und sammelt die Antworten. Ein UDP-Paket pro Adresse.
        public static List<Found> Discover(int waitMs = 2500)
        {
            uint[] oid = ParseOid("1.3.6.1.2.1.25.3.2.1.3.1"); // hrDeviceDescr.1, bei Druckern das Modell
            var result = new Dictionary<string, Found>();
            using (var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
            {
                udp.EnableBroadcast = true;
                udp.Client.ReceiveTimeout = 300;
                int id = new Random().Next(1, 1 << 30);
                byte[] request = BuildGet("public", id, oid);
                var targets = LocalTargets().ToList();
                var asked = new HashSet<string>(targets.Select(a => a.ToString()));
                // Zwei Runden: In der ersten loest Windows erst per ARP auf und verwirft dabei Pakete.
                DateTime secondRound = DateTime.UtcNow, until = DateTime.UtcNow.AddMilliseconds(waitMs);
                bool firstSent = false, secondSent = false;
                while (DateTime.UtcNow < until)
                {
                    if (!firstSent || (!secondSent && DateTime.UtcNow >= secondRound))
                    {
                        foreach (IPAddress target in targets)
                        {
                            try { udp.Send(request, request.Length, new IPEndPoint(target, 161)); }
                            catch (SocketException) { }
                        }
                        if (firstSent) secondSent = true;
                        firstSent = true;
                        secondRound = DateTime.UtcNow.AddMilliseconds(700);
                        until = DateTime.UtcNow.AddMilliseconds(secondSent ? waitMs - 700 : waitMs);
                    }
                    try
                    {
                        IPEndPoint from = null;
                        byte[] resp = udp.Receive(ref from);
                        int respId; SnmpValue v;
                        if (from.Port != 161 || !asked.Contains(from.Address.ToString())) continue;
                        if (!ParseResponse(resp, out respId, out v) || respId != id || v == null || v.IsMissing) continue;
                        string desc = Clean(Encoding.ASCII.GetString(v.Data));
                        if (desc.Length == 0) continue;
                        result[from.Address.ToString()] = new Found { Address = from.Address, Description = desc };
                    }
                    catch (SocketException) { }
                }
            }
            return result.Values.OrderBy(f => f.Address.GetAddressBytes(), new BytesComparer()).ToList();
        }

        static IEnumerable<IPAddress> LocalTargets()
        {
            var seen = new HashSet<string>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    uint ip = ToUInt(ua.Address), mask = ToUInt(ua.IPv4Mask);
                    if (mask == 0 || (ip & 0xFFFF0000) == 0xA9FE0000) continue; // 169.254.x.x ueberspringen
                    if (mask < 0xFFFFFC00) mask = 0xFFFFFF00;                    // grosse Netze: nur das eigene /24
                    if (mask > 0xFFFFFFFC) continue;                             // /31 und /32: kein Netz zum Durchsuchen
                    uint net = ip & mask, bcast = net | ~mask;
                    for (uint a = net + 1; a < bcast; a++)
                        if (a != ip && seen.Add(a.ToString())) yield return FromUInt(a);
                    if (seen.Add(bcast.ToString())) yield return FromUInt(bcast);
                }
            }
        }

        static uint ToUInt(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        static IPAddress FromUInt(uint v) { return new IPAddress(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }); }

        class BytesComparer : IComparer<byte[]>
        {
            public int Compare(byte[] x, byte[] y)
            {
                for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) return x[i].CompareTo(y[i]);
                return x.Length.CompareTo(y.Length);
            }
        }

        // ------------------------------------------------------------ BER

        internal static byte[] BuildGet(string community, int id, uint[] oid)
        {
            byte[] varbind = Tlv(0x30, Concat(Tlv(0x06, EncodeOid(oid)), new byte[] { 0x05, 0x00 }));
            byte[] pdu = Tlv(0xA0, Concat(Int(id), Int(0), Int(0), Tlv(0x30, varbind)));
            return Tlv(0x30, Concat(Int(0), Tlv(0x04, Encoding.ASCII.GetBytes(community)), pdu));
        }

        internal static byte[] EncodeOid(uint[] oid)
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

        // Liest Tag und Laenge an pos und prueft, dass der Inhalt im Puffer liegt.
        static void ReadTlv(byte[] d, ref int pos, out byte tag, out int start, out int len)
        {
            if (pos + 2 > d.Length) throw new FormatException();
            tag = d[pos++];
            int l = d[pos++];
            if ((l & 0x80) != 0)
            {
                int n = l & 0x7F;
                if (n < 1 || n > 3 || pos + n > d.Length) throw new FormatException();
                l = 0;
                for (int i = 0; i < n; i++) l = (l << 8) | d[pos++];
            }
            if (l < 0 || pos + l > d.Length) throw new FormatException();
            start = pos; len = l;
        }

        static int ReadInt(byte[] d, int start, int len)
        {
            if (len < 1 || len > 4) throw new FormatException();
            int v = (d[start] & 0x80) != 0 ? -1 : 0;
            for (int i = 0; i < len; i++) v = (v << 8) | d[start + i];
            return v;
        }

        internal static bool ParseResponse(byte[] d, out int id, out SnmpValue value)
        {
            id = 0; value = null;
            try
            {
                int pos = 0; byte tag; int s, l;
                ReadTlv(d, ref pos, out tag, out s, out l);              // Message
                if (tag != 0x30) return false;
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // Version
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // Community
                ReadTlv(d, ref pos, out tag, out s, out l);              // PDU
                if (tag != 0xA2) return false;
                ReadTlv(d, ref pos, out tag, out s, out l); id = ReadInt(d, s, l); pos = s + l;
                ReadTlv(d, ref pos, out tag, out s, out l); int err = ReadInt(d, s, l); pos = s + l;
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // error index
                ReadTlv(d, ref pos, out tag, out s, out l);              // varbind list
                ReadTlv(d, ref pos, out tag, out s, out l);              // varbind
                ReadTlv(d, ref pos, out tag, out s, out l); pos = s + l; // OID
                ReadTlv(d, ref pos, out tag, out s, out l);              // Wert
                var data = new byte[l];
                Array.Copy(d, s, data, 0, l);
                value = new SnmpValue { Tag = err != 0 ? (byte)0x80 : tag, Data = data };
                return true;
            }
            catch (FormatException) { return false; }
            catch (IndexOutOfRangeException) { return false; }
        }
    }
}
