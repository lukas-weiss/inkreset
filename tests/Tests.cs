// InkReset: Unit-Tests ohne Framework. Jede statische Methode, deren Name mit "Test" beginnt, ist ein Test.
// Sie brauchen weder Drucker noch Netzwerk. Aufruf: InkResetTests.exe (Rueckgabewert 0 = alles gruen).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace InkReset.Tests
{
    static class Program
    {
        static int Main()
        {
            Console.OutputEncoding = new UTF8Encoding(false);   // Umlaute auch in Git Bash und WSL lesbar
            int ok = 0, failed = 0;
            foreach (var m in typeof(Program).Assembly.GetTypes().Where(t => t.Namespace == "InkReset.Tests")
                         .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                         .Where(m => m.Name.StartsWith("Test") && m.GetParameters().Length == 0).OrderBy(m => m.DeclaringType.Name + m.Name))
            {
                try { m.Invoke(null, null); ok++; Console.WriteLine("  ok    " + m.DeclaringType.Name + "." + m.Name); }
                catch (TargetInvocationException e)
                {
                    failed++;
                    Console.WriteLine("  FEHLER " + m.DeclaringType.Name + "." + m.Name + ": " + e.InnerException.Message);
                }
            }
            TempDirs.DeleteAll();
            Console.WriteLine(ok + " bestanden, " + failed + " fehlgeschlagen");
            return failed == 0 ? 0 : 1;
        }
    }

    // Temporaere Ordner der Tests, am Ende wieder geloescht
    static class TempDirs
    {
        static readonly List<string> Dirs = new List<string>();

        public static string New()
        {
            string d = Path.Combine(Path.GetTempPath(), "inkreset-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            Dirs.Add(d);
            return d;
        }

        public static void DeleteAll()
        {
            foreach (var d in Dirs)
                try { Directory.Delete(d, true); } catch (Exception) { }
        }
    }

    static class Assert
    {
        public static void True(bool cond, string msg) { if (!cond) throw new Exception(msg); }
        public static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(what + ": erwartet <" + expected + ">, war <" + actual + ">");
        }
        public static void Bytes(byte[] expected, byte[] actual, string what)
        {
            if (!expected.SequenceEqual(actual))
                throw new Exception(what + ": erwartet " + BitConverter.ToString(expected) + ", war " + BitConverter.ToString(actual));
        }
        public static void Throws<TEx>(Action a, string what) where TEx : Exception
        {
            try { a(); }
            catch (TEx) { return; }
            catch (Exception e) { throw new Exception(what + ": falsche Ausnahme " + e.GetType().Name); }
            throw new Exception(what + ": keine Ausnahme");
        }
    }

    // ------------------------------------------------------------------ SNMP / BER
    static class SnmpTests
    {
        // Minimaler BER-Encoder nur fuer Testantworten
        static byte[] Tlv(byte tag, params byte[][] parts)
        {
            var c = parts.SelectMany(x => x).ToArray();
            var b = new List<byte> { tag };
            if (c.Length < 128) b.Add((byte)c.Length); else { b.Add(0x82); b.Add((byte)(c.Length >> 8)); b.Add((byte)c.Length); }
            b.AddRange(c);
            return b.ToArray();
        }

        static byte[] Int(int v) { return Tlv(0x02, BitConverter.GetBytes(v).Reverse().ToArray()); }

        static byte[] Response(int id, byte tag, byte[] value)
        {
            var oid = Tlv(0x06, Snmp.EncodeOid(Snmp.ParseOid("1.3.6.1.2.1.25.3.2.1.3.1")));
            var pdu = Tlv(0xA2, Int(id), Int(0), Int(0), Tlv(0x30, Tlv(0x30, oid, Tlv(tag, value))));
            return Tlv(0x30, Int(0), Tlv(0x04, Encoding.ASCII.GetBytes("public")), pdu);
        }

        static void TestOidKodierung()
        {
            byte[] enc = Snmp.EncodeOid(Snmp.ParseOid("1.3.6.1.4.1.1248"));
            Assert.Bytes(new byte[] { 0x2B, 0x06, 0x01, 0x04, 0x01, 0x89, 0x60 }, enc, "1248 in Basis 128");
        }

        static void TestGetAnfrageAufbau()
        {
            byte[] req = Snmp.BuildGet("public", 0x1234, Snmp.ParseOid("1.3.6.1.2.1.1.1.0"));
            Assert.Equal((byte)0x30, req[0], "äußere SEQUENCE");
            Assert.Equal(req.Length - 2, (int)req[1], "Gesamtlänge");
            Assert.True(Encoding.ASCII.GetString(req).Contains("public"), "Community enthalten");
            Assert.True(req.Contains((byte)0xA0), "GetRequest-PDU");
            Assert.Bytes(new byte[] { 0x05, 0x00 }, req.Skip(req.Length - 2).ToArray(), "NULL-Wert am Ende");
        }

        static void TestAntwortRundreise()
        {
            byte[] resp = Response(4711, 0x04, Encoding.ASCII.GetBytes("EPSON ET-4800 Series"));
            int id; SnmpValue v;
            Assert.True(Snmp.ParseResponse(resp, out id, out v), "Antwort wird erkannt");
            Assert.Equal(4711, id, "Request-ID");
            Assert.Equal("EPSON ET-4800 Series", v.ToString(), "Wert");
        }

        static void TestAnfrageIstKeineAntwort()
        {
            byte[] req = Snmp.BuildGet("public", 1, Snmp.ParseOid("1.3.6.1.2.1.1.1.0"));
            int id; SnmpValue v;
            Assert.True(!Snmp.ParseResponse(req, out id, out v), "GetRequest wird nicht als Antwort akzeptiert");
        }

        static void TestKaputtePaketeWerfenNicht()
        {
            byte[] good = Response(99, 0x04, Encoding.ASCII.GetBytes("abc"));
            int id; SnmpValue v;
            for (int len = 0; len < good.Length; len++)   // jede Kuerzung
                Snmp.ParseResponse(good.Take(len).ToArray(), out id, out v);
            var rnd = new Random(1);
            for (int i = 0; i < 20000; i++)                // zufaellige Bitfehler und Zufallsdaten
            {
                byte[] b = (byte[])good.Clone();
                b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                Snmp.ParseResponse(b, out id, out v);
                byte[] junk = new byte[rnd.Next(1, 80)];
                rnd.NextBytes(junk);
                Snmp.ParseResponse(junk, out id, out v);
            }
            // Laengenangabe weit hinter dem Paketende
            Assert.True(!Snmp.ParseResponse(new byte[] { 0x30, 0x84, 0xFF, 0xFF, 0xFF, 0xFF }, out id, out v), "Riesenlänge abgelehnt");
        }

        static void TestLangeAntwortMitMehrbyteLaenge()
        {
            byte[] big = Encoding.ASCII.GetBytes(new string('x', 300));
            int id; SnmpValue v;
            Assert.True(Snmp.ParseResponse(Response(7, 0x04, big), out id, out v), "300-Byte-Wert");
            Assert.Equal(300, v.Data.Length, "Länge");
        }

        static void TestFehlerstatusGiltAlsFehlend()
        {
            var oid = Tlv(0x06, Snmp.EncodeOid(Snmp.ParseOid("1.3.6.1.2.1.1.1.0")));
            var pdu = Tlv(0xA2, Int(5), Int(2), Int(1), Tlv(0x30, Tlv(0x30, oid, new byte[] { 0x05, 0x00 })));
            int id; SnmpValue v;
            Assert.True(Snmp.ParseResponse(Tlv(0x30, Int(0), Tlv(0x04, Encoding.ASCII.GetBytes("public")), pdu), out id, out v), "erkannt");
            Assert.True(v.IsMissing, "noSuchName gilt als fehlend");
        }

        static void TestWerteAlsText()
        {
            Assert.Equal(1797.ToString("N0"), new SnmpValue { Tag = 0x41, Data = new byte[] { 0x07, 0x05 } }.ToString(), "Counter32");
            Assert.Equal("0 Tage 00:34:37", new SnmpValue { Tag = 0x43, Data = BitConverter.GetBytes(207700).Reverse().ToArray() }.ToString(), "TimeTicks");
            Assert.Equal("38:1A:52", new SnmpValue { Tag = 0x04, Data = new byte[] { 0x38, 0x1A, 0x52 } }.ToString(), "Binärdaten als Hex");
            Assert.Equal("(nicht vorhanden)", new SnmpValue { Tag = 0x80, Data = new byte[0] }.ToString(), "noSuchObject");
        }

        static void TestGeraetetexteOhneSteuerzeichen()
        {
            Assert.Equal("EPSON  48=0", Snmp.Clean("EPSON\r\n48=0\0\0"), "Zeilenumbrüche ersetzt, Nullbytes entfernt");
            Assert.True(Snmp.Clean(new string('A', 500)).Length <= 201, "auf 200 Zeichen gekürzt");
        }

        static void TestNurVollstaendigeIpAdressen()
        {
            Assert.Equal("192.168.178.37", new Snmp("192.168.178.37").Address.ToString(), "gültige Adresse");
            Assert.Throws<ArgumentException>(() => new Snmp("10.1"), "Kurzform 10.1");
            Assert.Throws<ArgumentException>(() => new Snmp("1"), "Kurzform 1");
            Assert.Throws<ArgumentException>(() => new Snmp("999.1.1.1"), "Oktett über 255");
            Assert.Throws<ArgumentException>(() => new Snmp("255.255.255.255"), "Broadcast");
            Assert.Throws<ArgumentException>(() => new Snmp("0.0.0.0"), "keine Adresse");
            Assert.Throws<ArgumentException>(() => new Snmp("239.1.2.3"), "Multicast");
            Assert.Throws<ArgumentException>(() => new Snmp("240.0.0.1"), "reserviert");
            Assert.Throws<ArgumentException>(() => new Snmp("192.168.178.045"), "führende Null (Oktal)");
            Assert.Throws<ArgumentException>(() => new Snmp("010.0.0.1"), "führende Null vorne");
        }
    }

    // ------------------------------------------------------------------ Epson-Befehle und Status
    static class EpsonTests
    {
        static EpsonPrinter Et4800()
        {
            var p = new EpsonPrinter("127.0.0.1");   // kein Netzverkehr: es werden nur OIDs gebaut
            p.Model = PrinterModel.Find("EPSON ET-4800 Series");
            p.Description = "EPSON ET-4800 Series";
            return p;
        }

        static uint[] Tail(uint[] oid) { return oid.Skip(15).ToArray(); }   // ohne 1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1

        static void TestModellExaktErkannt()
        {
            Assert.True(PrinterModel.Find("EPSON ET-4800 Series") != null, "volle Beschreibung");
            Assert.True(PrinterModel.Find("ET-4800") != null, "Kurzname");
            Assert.True(PrinterModel.Find("EPSON ET-4800 Series EXTRA") == null, "kein Teilstring");
            Assert.True(PrinterModel.Find("EPSON ET-48000 Series") == null, "anderes Modell");
            Assert.True(PrinterModel.Find(null) == null, "null");
        }

        static void TestEepromLesebefehl()
        {
            uint[] t = Tail(Et4800().ReadOid(47));
            Assert.Bytes(new byte[] { 124, 124, 7, 0, 74, 54, 65, 190, 160, 47, 0 }, t.Select(x => (byte)x).ToArray(), "||-Lesebefehl Adresse 47");
            uint[] hi = Tail(Et4800().ReadOid(1604));
            Assert.Equal(1604 % 256, (int)hi[9], "Adresse niederwertig");
            Assert.Equal(1604 / 256, (int)hi[10], "Adresse höherwertig");
        }

        static void TestEepromSchreibbefehlMitSchluessel()
        {
            uint[] t = Tail(Et4800().WriteOid(48, 0));
            // || Laenge 16, Lese-Schluessel, 'B' und Pruefbytes, Adresse, Wert, Schreib-Schluessel "Maribaya" je +1
            var expected = new byte[] { 124, 124, 16, 0, 74, 54, 66, 189, 33, 48, 0, 0, 78, 98, 115, 106, 99, 98, 122, 98 };
            Assert.Bytes(expected, t.Select(x => (byte)x).ToArray(), "Schreibbefehl");
        }

        static void TestTemporaererResetNutzlast()
        {
            byte[] p = Et4800().TempResetPayload("X8GT011805");
            Assert.Equal(22, p.Length, "2 Bytes Modus + 20 Bytes SHA-1");
            Assert.Equal((byte)1, p[0], "Modus 1");
            byte[] sha;
            using (var s = System.Security.Cryptography.SHA1.Create()) sha = s.ComputeHash(Encoding.ASCII.GetBytes("X8GT011805"));
            Assert.Bytes(sha, p.Skip(2).ToArray(), "SHA-1 der Seriennummer");
        }

        static byte[] StatusBlock(params byte[][] fields)
        {
            var body = fields.SelectMany(f => f).ToArray();
            var b = new List<byte> { 0 };
            b.AddRange(Encoding.ASCII.GetBytes("@BDC ST2\r\n"));
            b.Add((byte)(body.Length & 0xFF)); b.Add((byte)(body.Length >> 8));
            b.AddRange(body);
            return b.ToArray();
        }

        static void TestStatusblockWieEt4800()
        {
            byte[] serial = Encoding.ASCII.GetBytes("X8GT011805");
            var data = StatusBlock(
                new byte[] { 0x01, 0x01, 0x00 },                               // Status: Fehler
                new byte[] { 0x02, 0x01, 0x10 },                               // Fehler: Tintenkissen voll
                new byte[] { 0x0F, 0x0D, 0x03, 0x01, 0x00, 0x69, 0x05, 0x03, 0x69, 0x04, 0x02, 0x69, 0x03, 0x01, 0x69 }, // 4 Tinten
                new byte[] { 0x37, 0x05, 0x02, 0x02, 0x00, 0x00, 0x00 },       // Kissen 1 voll, Kissen 2 nicht voll
                new byte[] { 0x40, (byte)serial.Length }.Concat(serial).ToArray());
            var s = PrinterStatus.Parse(data);
            Assert.True(s.Valid, "gültig");
            Assert.Equal("Fehler", s.StatusText, "Zustand");
            Assert.Equal("Tintenkissen voll (Zähler übergelaufen)", s.ErrorName, "Fehler");
            Assert.Equal("X8GT011805", s.Serial, "Seriennummer");
            Assert.Equal(2, s.Boxes.Count, "zwei Kissen");
            Assert.Equal(2, s.Boxes[0].State, "Kissen 1 voll");
            Assert.Equal(0, s.Boxes[1].State, "Kissen 2 nicht voll");
            Assert.Equal(4, s.Inks.Count, "vier Tinten");
            Assert.Equal("Schwarz", s.Inks[0].Key, "erste Tinte");
            Assert.Equal(105, s.Inks[0].Value, "Füllstand");
        }

        static void TestStatusblockZusatzfelder()
        {
            var counts = new List<byte>();
            foreach (int v in new[] { 1797, 1800, 600, 1200, 3 }) counts.AddRange(BitConverter.GetBytes(v));
            var data = StatusBlock(
                new byte[] { 0x04, 0x02, 0x10, 0x44 },                         // Warnungen
                new byte[] { 0x36, 0x14 }.Concat(counts).ToArray(),             // Papierzaehler
                new byte[] { 0x37, 0x03, 0x01, 0x02, 0x00 },                    // Kissen mit 1 Byte je Eintrag
                new byte[] { 0x40, 0x03, 0x41, 0x42, 0x00 });                   // Seriennummer mit Nullbyte
            var s = PrinterStatus.Parse(data);
            Assert.Equal(2, s.Warnings.Count, "zwei Warnungen");
            Assert.Equal("Nur-Schwarz-Modus", s.Warnings[1], "Warnungstext");
            Assert.Equal(1797L, s.PaperCounts[0], "Blätter");
            Assert.Equal(3L, s.PaperCounts[4], "Leerseiten");
            Assert.Equal(2, s.Boxes.Count, "zwei Kissen");
            Assert.Equal(-1, s.Boxes[0].ResetCount, "ohne Zähler");
            Assert.Equal("AB\0", s.SerialRaw, "Rohwert unverändert für den Hash");
            Assert.Equal("AB", s.Serial, "Anzeige bereinigt");
        }

        static void TestStatusblockKaputtWirftNicht()
        {
            var data = StatusBlock(new byte[] { 0x37, 0x05, 0x02, 0x02, 0x00, 0x00, 0x00 }, new byte[] { 0x40, 0x0A, 0x41 });
            for (int len = 0; len <= data.Length; len++) PrinterStatus.Parse(data.Take(len).ToArray());
            var rnd = new Random(2);
            for (int i = 0; i < 20000; i++)
            {
                byte[] b = (byte[])data.Clone();
                b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                PrinterStatus.Parse(b);
            }
            Assert.True(!PrinterStatus.Parse(null).Valid, "null ist ungültig");
            Assert.True(!PrinterStatus.Parse(Encoding.ASCII.GetBytes("kein Status")).Valid, "ohne Kopf ungültig");
        }
    }

    // ------------------------------------------------------------------ Fake-Drucker
    // Antwortet auf Epson-Befehle wie ein Drucker, ohne Netzwerk. Zaehlt Aufrufe und merkt sich die Wiederholungen.
    class FakeSnmp : Snmp
    {
        public Dictionary<int, byte> Eeprom = new Dictionary<int, byte>();
        public bool Locked, IgnoreWrites, Timeout;
        public string RwAnswer = "rw:01:OK;", Serial = "X8GT011805";
        public int Calls, LastRetries = -1;
        public int AddressOffset;   // > 0: Drucker meldet eine falsche Adresse

        public override SnmpValue GetValue(uint[] oid, int retries)
        {
            Calls++; LastRetries = retries;
            if (Timeout) throw new IOException("Zeitüberschreitung");
            byte[] cmd = oid.Skip(15).Select(x => (byte)x).ToArray();
            string name = Encoding.ASCII.GetString(cmd, 0, 2);
            string answer;
            if (name == "||" && cmd[6] == 65)          // EEPROM lesen
            {
                int addr = cmd[9] | (cmd[10] << 8);
                byte v; Eeprom.TryGetValue(addr, out v);
                answer = Locked ? "||:41:NA;" : "@BDC PS\r\nEE:" + (addr + AddressOffset).ToString("X4") + v.ToString("X2") + ";";
            }
            else if (name == "||" && cmd[6] == 66)     // EEPROM schreiben
            {
                int addr = cmd[9] | (cmd[10] << 8);
                if (!Locked && !IgnoreWrites) Eeprom[addr] = cmd[11];
                answer = Locked ? "||:42:NA;" : "||:42:OK;";
            }
            else if (name == "rw") answer = RwAnswer;
            else if (name == "st")
            {
                var body = new List<byte> { 0x01, 0x01, 0x04, 0x40, (byte)Serial.Length };
                body.AddRange(Encoding.ASCII.GetBytes(Serial));
                var b = new List<byte> { 0 };
                b.AddRange(Encoding.ASCII.GetBytes("@BDC ST2\r\n"));
                b.Add((byte)body.Count); b.Add(0);
                b.AddRange(body);
                return new SnmpValue { Tag = 0x04, Data = b.ToArray() };
            }
            else answer = "";
            return new SnmpValue { Tag = 0x04, Data = Encoding.ASCII.GetBytes(answer + "\x0C") };
        }
    }

    static class PrinterTests
    {
        static void TestGeraeteantwortGekuerzt()
        {
            string p = EpsonPrinter.Printable(new string('A', 60000) + "\x01");
            Assert.True(p.Length < 260, "auf etwa 200 Zeichen gekürzt");
            Assert.True(p.Contains("60001 Zeichen"), "Länge genannt");
            Assert.Equal("\\x01", EpsonPrinter.Printable("\x01"), "Steuerzeichen sichtbar");
            Assert.Equal("(leer)", EpsonPrinter.Printable(""), "leer");
        }

        static void TestResetsEinzahlUndMehrzahl()
        {
            Assert.Equal("1 temporärer Reset", MaintenanceBox.ResetsText(1), "Einzahl");
            Assert.Equal("0 temporäre Resets", MaintenanceBox.ResetsText(0), "null");
            Assert.Equal("3 temporäre Resets", MaintenanceBox.ResetsText(3), "Mehrzahl");
        }

        static EpsonPrinter Printer(FakeSnmp f)
        {
            return new EpsonPrinter(f) { Model = PrinterModel.Find("ET-4800"), Description = "EPSON ET-4800 Series" };
        }

        static void TestZaehlerProzentHoechstesByteZuletzt()
        {
            var f = new FakeSnmp();
            f.Eeprom[48] = 0x10; f.Eeprom[49] = 0x27; f.Eeprom[47] = 0x00;   // 0x002710 = 10000
            var c = PrinterModel.Find("ET-4800").Counters[0];
            Assert.Equal(Math.Round(10000 / 63.46, 2), Printer(f).ReadPercent(c), "Prozent aus Adressen 48 (LSB), 49, 47 (MSB)");
        }

        static void TestGesperrtesEepromWirft()
        {
            var f = new FakeSnmp { Locked = true };
            Assert.Throws<IOException>(() => Printer(f).ReadByte(47), "||:41:NA;");
        }

        static void TestFalscheAdresseInAntwortWirft()
        {
            var f = new FakeSnmp { AddressOffset = 1 };
            Assert.Throws<IOException>(() => Printer(f).ReadByte(47), "Adresse weicht ab");
        }

        static void TestSchreibenWirdZurueckgelesen()
        {
            var f = new FakeSnmp();
            Printer(f).WriteByte(48, 7);
            Assert.Equal((byte)7, f.Eeprom[48], "geschrieben");
            var g = new FakeSnmp { IgnoreWrites = true };
            g.Eeprom[48] = 9;
            Assert.Throws<WriteNotAppliedException>(() => Printer(g).WriteByte(48, 0), ":OK; ohne echte Änderung wird erkannt");
        }

        static void TestTemporaererResetOhneWiederholung()
        {
            var f = new FakeSnmp();
            Printer(f).TempReset("X8GT011805");
            Assert.Equal(1, f.Calls, "genau ein Aufruf");
            Assert.Equal(0, f.LastRetries, "keine Wiederholung");
            var t = new FakeSnmp { Timeout = true };
            Assert.Throws<TempResetUnclearException>(() => Printer(t).TempReset("X8GT011805"), "Zeitüberschreitung ist unklar, nicht wiederholt");
            Assert.Equal(1, t.Calls, "auch bei Zeitüberschreitung nur ein Versuch");
            Assert.Throws<IOException>(() => Printer(new FakeSnmp { RwAnswer = "rw:01:NA;" }).TempReset("X"), "Ablehnung");
        }

        static void TestGeraetewechselWirdErkannt()
        {
            var f = new FakeSnmp();
            Printer(f).CheckSameDevice("X8GT011805");
            Assert.Throws<IOException>(() => Printer(f).CheckSameDevice("ANDERES"), "andere Seriennummer");
            Assert.Throws<IOException>(() => Printer(f).CheckSameDevice(null), "unbekannte Seriennummer");
        }
    }

    // ------------------------------------------------------------------ USB ueber Python (Ende zu Ende)
    // C# -> installiertes Python -> epson-usb aus dem Speicher (D4) -> Mock-Drucker von epson-usb. Laeuft nur, wenn
    // ein Python ab 3.9 installiert ist; sonst wird der Test uebersprungen.
    static class UsbTests
    {
        static void TestUsbUeberPythonLesenSchreibenTemporaererReset()
        {
            var python = PythonRuntime.Find();
            if (python == null) { Console.WriteLine("  (übersprungen: kein Python ab 3.9)"); return; }
            using (var b = new UsbSnmp(python, "mock"))
            {
                Assert.True(b.Device.StartsWith("EPSON", StringComparison.OrdinalIgnoreCase), "Gerätename über di");
                Assert.Equal("USB (mock)", b.Target, "Ziel heißt USB");
                var p = new EpsonPrinter(b);
                string desc = p.Connect();
                Assert.True(desc.StartsWith("EPSON", StringComparison.OrdinalIgnoreCase), "Beschreibung über hrDeviceDescr");
                var st = p.ReadStatus();
                Assert.Equal("MOCKSERIAL", st.Serial, "Statusblock über USB");
                p.CheckSameDevice(st.SerialRaw);
                p.Model = PrinterModel.Find("ET-4800");      // der Mock prüft keine Schlüssel
                p.WriteByte(48, 42);                         // schreibt und liest zurück, alles über epson-usb
                Assert.Equal((byte)42, p.ReadByte(48), "zurückgelesen");
                p.TempReset(st.SerialRaw);                   // SHA-1 aus C#, geprüft vom Mock
                Assert.True(b.GetValue(Snmp.ParseOid("1.3.6.1.2.1.1.5.0")).IsMissing, "Standard-MIB gibt es über USB nicht");
            }
        }

        static void TestUsbOhnePythonVerstaendlicheMeldung()
        {
            try { new UsbSnmp(null).Dispose(); throw new Exception("ohne Python: keine Ausnahme"); }
            catch (IOException ex) { Assert.True(ex.Message.Contains("Python ab Version 3.9"), "Meldung nennt, was fehlt"); }
        }

        static void TestUsbLibraryStecktInDerExe()
        {
            var bundle = UsbSnmp.Bundle(null);
            var modules = (Dictionary<string, object>)bundle["modules"];
            Assert.True(modules.ContainsKey("epson_usb.d4") && modules.ContainsKey("epson_usb.backends.usbprint_win"), "Module eingebettet");
            Assert.True(((List<string>)bundle["packages"]).Contains("epson_usb.backends"), "Pakete markiert");
            Assert.True(((string)bundle["host"]).Contains("MemoryImporter"), "host.py eingebettet");
        }
    }

    // ------------------------------------------------------------------ Datenordner
    static class DataFolderTests
    {
        static string Dir()
        {
            return TempDirs.New();
        }

        static void TestDatenNebenDerExeWennBeschreibbar()
        {
            string exe = Dir(), docs = Path.Combine(Dir(), "Dokumente-InkReset");
            Assert.Equal(Path.Combine(exe, "InkReset-Daten"), DataFolder.ForReading(exe, docs), "bevorzugt neben der exe");
            Assert.True(!Directory.Exists(Path.Combine(exe, "InkReset-Daten")), "Lesen legt nichts an");
            Assert.Equal(0, Directory.GetFileSystemEntries(exe).Length, "Schreibtest hinterlässt nichts");
            Assert.Equal(Path.Combine(exe, "InkReset-Daten"), DataFolder.ForWriting(exe, docs), "Schreiben neben der exe");
            Assert.True(Directory.Exists(Path.Combine(exe, "InkReset-Daten")) && !Directory.Exists(docs), "nur der eine Ordner");
        }

        static void TestAusweichenAufDokumente()
        {
            string root = Dir(), docs = Path.Combine(Dir(), "Dokumente-InkReset");
            string exe = Path.Combine(root, "datei-statt-ordner");
            File.WriteAllText(exe, "x");                     // hier kann kein Ordner entstehen
            Assert.Equal(docs, DataFolder.ForWriting(exe, docs), "weicht aus");
            Assert.True(Directory.Exists(docs), "Dokumente-Ordner angelegt");
            Assert.Equal(docs, DataFolder.ForReading(exe, docs), "liest dann auch dort");
        }

        static void TestVorhandenerDokumenteOrdnerGiltFuerLesenUndSchreiben()
        {
            string exe = Dir(), docs = Path.Combine(Dir(), "Dokumente-InkReset");
            Directory.CreateDirectory(docs);                 // z.B. von einer aelteren Version oder frueherem Ausweichen
            Assert.Equal(docs, DataFolder.ForReading(exe, docs), "liest den vorhandenen Verlauf");
            Assert.Equal(docs, DataFolder.ForWriting(exe, docs), "schreibt in denselben Ordner");
            Directory.CreateDirectory(Path.Combine(exe, "InkReset-Daten"));
            Assert.Equal(Path.Combine(exe, "InkReset-Daten"), DataFolder.ForReading(exe, docs), "portabler Ordner hat Vorrang");
            Assert.Equal(Path.Combine(exe, "InkReset-Daten"), DataFolder.ForWriting(exe, docs), "auch beim Schreiben");
        }
    }

    // ------------------------------------------------------------------ Backup-Dateien
    static class BackupTests
    {
        static string Dir()
        {
            return TempDirs.New();
        }

        static EpsonPrinter Printer(string description)
        {
            var p = new EpsonPrinter("127.0.0.1");
            p.Model = PrinterModel.Known[0];
            p.Description = description;
            return p;
        }

        static string Write(string dir, string content)
        {
            string f = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(f, content);
            return f;
        }

        static void TestVerlaufInSqlite()
        {
            string dir = Dir();
            Assert.Equal(0, History.Load(dir, 10).Count, "ohne Datenbank leer, nichts angelegt");
            Assert.True(!File.Exists(History.PathIn(dir)), "Lesen legt keine Datei an");
            History.Add(dir, "Temporärer Reset", "bestätigt", "EPSON ET-4800 Series", "192.168.178.37", "X8GT011805", "Reset-Zähler vorher 0, danach 1");
            History.Add(dir, "Temporärer Reset", "fehlgeschlagen", "Gerät\nmit\tUmbruch", "1.2.3.4", "S'); DROP TABLE verlauf; --", null);
            var all = History.Load(dir, 10);
            Assert.Equal(2, all.Count, "zwei Einträge");
            Assert.Equal("fehlgeschlagen", all[0].Result, "neueste zuerst");
            Assert.Equal("S'); DROP TABLE verlauf; --", all[0].Serial, "Werte nur gebunden, nie als SQL");
            Assert.True(all[0].Device.IndexOf('\n') < 0 && all[0].Device.IndexOf('\t') < 0, "keine Steuerzeichen aus dem Gerät");
            Assert.Equal("Reset-Zähler vorher 0, danach 1", all[1].Details, "Umlaute bleiben erhalten");
            Assert.Equal("InkReset", all[1].Program, "Programm");
            Assert.Equal(1, History.Load(dir, 1).Count, "Limit");
            Assert.True(History.TryAdd(dir, "x", "erfunden", "", "", "", "") != null, "unbekanntes Ergebnis lehnt die Datenbank ab");
            Assert.Equal(2, History.Load(dir, 10).Count, "abgelehnter Eintrag hinterlässt nichts");
            string longText = new string('x', 600) + " Datei inkreset-backup-1.txt";
            History.Add(dir, "Dauerhafter Reset", "unklar", "d", "a", "s", longText);
            Assert.Equal(longText, History.Load(dir, 1)[0].Details, "lange Details bleiben vollständig (Backup-Name am Ende)");
            History.Add(dir, "Nachtrag-Test", "erledigt", "d", "a", "s", "alt");
            using (var db = Sqlite.Open(History.PathIn(dir), false))
                db.Run("UPDATE verlauf SET zeit = '2000-01-01 00:00:00' WHERE aktion = 'Nachtrag-Test'");
            Assert.True(History.Load(dir, 10)[0].Action != "Nachtrag-Test", "sortiert nach Zeit, nicht nach Einfügen");
            Assert.True(History.TryAdd("\0ungültig", "a", "erledigt", "c", "d", "e", "f") != null, "Fehler beim Speichern wird gemeldet, nicht geworfen");
            using (var db = Sqlite.Open(History.PathIn(dir), false)) db.Exec("PRAGMA user_version = 99");
            Assert.True(History.TryAdd(dir, "a", "erledigt", "", "", "", "") != null, "neuere Datenbank wird nicht verändert");
            Directory.Delete(dir, true);
        }

        static void TestVerlaufErweitertAlteDatenbankUndSpeichertZustand()
        {
            string dir = Dir();
            // Datenbank wie aus Version 1, mit einem Eintrag
            using (var db = Sqlite.Open(History.PathIn(dir), false))
            {
                db.Exec("CREATE TABLE verlauf (id INTEGER PRIMARY KEY, zeit TEXT NOT NULL, aktion TEXT NOT NULL, ergebnis TEXT NOT NULL CHECK (ergebnis IN ('bestätigt', 'unklar', 'fehlgeschlagen', 'erledigt')), drucker TEXT NOT NULL DEFAULT '', adresse TEXT NOT NULL DEFAULT '', seriennummer TEXT NOT NULL DEFAULT '', details TEXT NOT NULL DEFAULT '', programm TEXT NOT NULL DEFAULT '')");
                db.Run("INSERT INTO verlauf (zeit, aktion, ergebnis, programm) VALUES (?, ?, ?, ?)", "2026-12-01 10:00:00", "Alt", "erledigt", "InkReset");
                db.Exec("PRAGMA user_version = 1");
            }
            var old = History.Load(dir, 10);
            Assert.Equal(1, old.Count, "Version 1 lesbar, ohne sie zu ändern");
            Assert.Equal("2026-12-01 10:00:00", old[0].Recorded, "eingetragen fällt auf die Zeit zurück");
            History.Add(dir, "Temporärer Reset", "bestätigt", "EPSON ET-4800 Series", "USB (usbprint)", "X8GT011805", "d",
                        "rw:01:OK;\nHex: 72 77", "Zustand: Fehler\r\nTintenkissen 1: voll", "Zustand: Bereit\nTintenkissen 1: nicht voll\u0007");
            var all = History.Load(dir, 10);
            Assert.Equal(2, all.Count, "alter Eintrag bleibt erhalten");
            Assert.Equal("Alt", all[1].Action, "alter Eintrag unverändert");
            Assert.Equal("2026-12-01 10:00:00", all[1].Recorded, "eingetragen für alte Einträge ergänzt");
            Assert.Equal("rw:01:OK;\nHex: 72 77", all[0].Answer, "Antwort mehrzeilig gespeichert");
            Assert.Equal("Zustand: Fehler\nTintenkissen 1: voll", all[0].Before, "Zustand vorher");
            Assert.Equal("Zustand: Bereit\nTintenkissen 1: nicht voll", all[0].After, "Steuerzeichen entfernt, Zeilen bleiben");
            Assert.True(!all[0].Backfilled && all[0].Recorded == all[0].Time, "nicht nachgetragen");
            using (var db = Sqlite.Open(History.PathIn(dir), true))
                Assert.Equal(2L, db.ScalarInt("PRAGMA user_version"), "auf Version 2 erweitert");
            Directory.Delete(dir, true);
        }

        static void TestSpeichernUndLaden()
        {
            string dir = Dir();
            var allowed = PrinterModel.Known[0].BackupAddresses();
            var values = new Dictionary<int, byte> { { 47, 3 }, { 48, 200 }, { 255, 94 } };
            string file = Backup.Save(dir, Printer("EPSON ET-4800 Series"), "X8GT011805", values, "Test");
            var d = Backup.Load(file, allowed);
            Assert.Equal("ET-4800", d.Model, "Modell");
            Assert.Equal("X8GT011805", d.Serial, "Seriennummer");
            Assert.Equal(3, d.Values.Count, "Anzahl");
            Assert.Equal((byte)200, d.Values[48], "Wert");
            Directory.Delete(dir, true);
        }

        static void TestZweiSicherungenInDerselbenSekunde()
        {
            string dir = Dir();
            var v = new Dictionary<int, byte> { { 47, 1 } };
            string a = Backup.Save(dir, Printer("x"), "S", v, "a");
            System.Threading.Thread.Sleep(5);
            string b = Backup.Save(dir, Printer("x"), "S", v, "b");
            Assert.True(a != b && File.Exists(a) && File.Exists(b), "beide Dateien bleiben erhalten");
            Directory.Delete(dir, true);
        }

        static void TestKopfzeilenKoennenKeineWerteEinschleusen()
        {
            string dir = Dir();
            var allowed = PrinterModel.Known[0].BackupAddresses();
            string file = Backup.Save(dir, Printer("EPSON\r\n48=0\r\n# Seriennummer: FREMD"), "S1", new Dictionary<int, byte> { { 47, 9 } }, "Test");
            var d = Backup.Load(file, allowed);
            Assert.Equal(1, d.Values.Count, "nur der echte Wert");
            Assert.Equal("S1", d.Serial, "Seriennummer nicht überschrieben");
            Directory.Delete(dir, true);
        }

        static void TestUngueltigeDateienAbgelehnt()
        {
            string dir = Dir();
            var allowed = PrinterModel.Known[0].BackupAddresses();
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "# Modell: ET-4800\n1000=0\n"), allowed), "fremde Adresse");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "47=1\n47=2\n"), allowed), "doppelte Adresse");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "47=300\n"), allowed), "Wert über 255");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "47\n"), allowed), "Zeile ohne =");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "# nur Kommentar\n"), allowed), "keine Werte");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "# Seriennummer: A\n# Seriennummer: B\n47=1\n"), allowed), "doppelte Kopfzeile");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, new string('#', 70 * 1024)), allowed), "zu groß");
            Directory.Delete(dir, true);
        }
    }

    // ------------------------------------------------------------------ Sprache
    static class LangTests
    {
        static void TestSpracheWahl()
        {
            Assert.True(Lang.Choose(new[] { "--lang", "en" }, "de", "de"), "--lang en gewinnt gegen gespeicherte Wahl");
            Assert.True(!Lang.Choose(new[] { "--lang", "de" }, "en", "en"), "--lang de gewinnt");
            Assert.True(Lang.Choose(new string[0], "en", "de"), "gespeicherte Wahl gewinnt gegen Windows");
            Assert.True(!Lang.Choose(new string[0], null, "de"), "deutsches Windows: Deutsch");
            Assert.True(Lang.Choose(new string[0], null, "fr"), "anderes Windows: Englisch");
            Assert.True(!Lang.Choose(new[] { "--lang", "xx" }, "kaputt", "de"), "ungültige Werte werden ignoriert");
            Assert.True(!Lang.Choose(new[] { "--lang" }, null, "de"), "--lang ohne Wert wird ignoriert");
        }

        static void TestSpracheInEinstellungsdatei()
        {
            string dir = TempDirs.New();
            string file = Path.Combine(dir, Lang.FileName);
            Assert.True(Lang.Read(file) == null, "ohne Datei keine Wahl");
            Lang.Write(file, true);
            Assert.Equal("en", Lang.Read(file), "Englisch gespeichert");
            Lang.Write(file, false);
            Assert.Equal("de", Lang.Read(file), "überschrieben mit Deutsch");
            File.WriteAllText(file, "# Kommentar\nlanguage = fr\nirgendwas");
            Assert.True(Lang.Choose(new string[0], Lang.Read(file), "de") == false, "unbekannte Sprache fällt auf Windows zurück");
        }

        static void TestKernTexteEnglisch()
        {
            Lang.English = true;
            try
            {
                Assert.Equal("1 temporary reset", MaintenanceBox.ResetsText(1), "Einzahl");
                Assert.Equal("3 temporary resets", MaintenanceBox.ResetsText(3), "Mehrzahl");
                Assert.Equal("full", new MaintenanceBox { State = 2 }.StateText, "Kissen voll");
                Assert.Equal("Ink pads full (counter overflow)", new PrinterStatus { ErrorCode = 0x10 }.ErrorName, "Fehlertext");
                Assert.Equal("Ready", new PrinterStatus { StatusCode = 4 }.StatusText, "Zustand");
                Assert.Equal("Main ink pad", PrinterModel.Known[0].Counters[0].Name, "Zählername");
                Assert.Equal("failed", History.Show(History.Failed), "Ergebnis im Verlauf");
                Assert.Equal("Temporary reset", History.Show(History.TempReset), "Aktion im Verlauf");
                Assert.Equal("etwas Eigenes", History.Show("etwas Eigenes"), "unbekannte Werte bleiben");
            }
            finally { Lang.English = false; }
            Assert.Equal("fehlgeschlagen", History.Show(History.Failed), "auf Deutsch unverändert");
            Assert.Equal("Haupt-Tintenkissen", PrinterModel.Known[0].Counters[0].Name, "Zählername wieder deutsch");
        }
    }

    // ------------------------------------------------------------------ Simulator (--fake-printer)
    static class SimulatorTests
    {
        static EpsonPrinter Connected(SimulatedPrinter sim)
        {
            var p = new EpsonPrinter(sim);
            Assert.Equal(SimulatedPrinter.Description, p.Connect(), "Gerätename");
            Assert.True(p.Model != null && p.Model.Name == "ET-4800", "als ET-4800 erkannt");
            return p;
        }

        static void TestSimulatorVerhaeltSichWieEt4800()
        {
            var sim = new SimulatedPrinter { DelayMs = 0 };
            var p = Connected(sim);
            Assert.Equal(SimulatedPrinter.Firmware, p.ReadFirmware(), "Firmware");
            var st = p.ReadStatus();
            Assert.True(st.Valid, "Statusblock gültig");
            Assert.Equal(SimulatedPrinter.SerialNumber, st.SerialRaw, "Seriennummer");
            Assert.Equal(0x10, st.ErrorCode, "Fehler: Tintenkissen voll");
            Assert.Equal(2, st.Boxes[0].State, "Kissen 1 voll");
            Assert.Equal(4, st.Inks.Count, "vier Tinten");
            Assert.True(p.ReadPercent(p.Model.Counters[0]) >= 100, "Hauptzähler über 100 %");
            Assert.True(p.CollectInfo().Count == 3, "Druckerinfos mit drei Abschnitten");
        }

        static void TestSimulatorTemporaererReset()
        {
            var sim = new SimulatedPrinter { DelayMs = 0 };
            var p = Connected(sim);
            Assert.Throws<IOException>(() => p.TempReset("FALSCH"), "falsche Seriennummer wird abgelehnt");
            p.TempReset(SimulatedPrinter.SerialNumber);
            var st = p.ReadStatus();
            Assert.Equal(0, st.Boxes[0].State, "Kissen danach nicht voll");
            Assert.Equal(1, st.Boxes[0].ResetCount, "Reset-Zähler erhöht");
            Assert.Equal(-1, st.ErrorCode, "kein Fehler mehr");
        }

        static void TestSimulatorDauerhafterResetUndSperre()
        {
            var sim = new SimulatedPrinter { DelayMs = 0 };
            var p = Connected(sim);
            foreach (var c in p.Model.Counters) foreach (int a in c.Addresses) p.WriteByte(a, 0);
            Assert.Equal(0.0, p.ReadPercent(p.Model.Counters[0]), "Zähler auf null");
            Assert.Equal(0, p.ReadStatus().Boxes[0].State, "Kissen danach nicht voll");

            var locked = Connected(new SimulatedPrinter { DelayMs = 0, Locked = true });
            Assert.Throws<IOException>(() => locked.ReadByte(48), "gesperrter Speicher wie über WLAN");
            Assert.Throws<WriteNotAppliedException>(() => locked.WriteByte(48, 0), "Schreiben abgelehnt");
            locked.TempReset(SimulatedPrinter.SerialNumber);   // geht trotz Sperre
        }

        static void TestDatenordnerFestFuerSimulator()
        {
            string dir = Path.Combine(TempDirs.New(), "sim");
            DataFolder.Override = dir;
            try
            {
                Assert.Equal(dir, DataFolder.ForReading(), "lesen im festen Ordner");
                Assert.Equal(dir, DataFolder.ForWriting(), "schreiben im festen Ordner");
                Assert.True(Directory.Exists(dir), "beim Schreiben angelegt");
            }
            finally { DataFolder.Override = null; }
        }
    }

    // ------------------------------------------------------------------ Meldungen
    static class MessagesTests
    {
        static void TestFehlermeldungenFuerLaien()
        {
            string net = Messages.Friendly(new IOException("Keine Antwort vom Drucker (192.168.178.37). Ist er eingeschaltet und im selben Netz?"));
            Assert.True(net.Contains("WLAN"), "Netzwerk: Hinweis auf WLAN");
            Assert.True(Messages.Friendly(new IOException("Keine Antwort vom Drucker über USB.")).Contains("USB-Kabel"), "USB vor Netzwerk erkannt");
            Assert.True(Messages.Friendly(new IOException("USB: no Epson printer found")).Contains("Druckerwarteschlange"), "USB: kein Drucker");
            Assert.Equal("etwas anderes", Messages.Friendly(new IOException("etwas anderes")), "sonst die Meldung selbst");
            var unclear = new TempResetUnclearException("unklar, nicht wiederholen");
            Assert.Equal("unklar, nicht wiederholen", Messages.Friendly(unclear), "unklarer Reset bleibt wörtlich");
            Lang.English = true;
            try
            {
                Assert.True(Messages.Friendly(new IOException("No reply from the printer (1.2.3.4).")).Contains("Wi-Fi"), "englische Meldung erkannt");
                Assert.True(Messages.Friendly(new IOException("No reply from the printer over USB.")).Contains("USB cable"), "englisch: USB");
            }
            finally { Lang.English = false; }
        }

        static void TestZielBeschreibungUndSperrgrund()
        {
            var p = new EpsonPrinter(new SimulatedPrinter { DelayMs = 0 });
            p.Connect();
            string t = Messages.TargetText(p, p.ReadStatus(), "XD13Q2");
            Assert.True(t.Contains(SimulatedPrinter.Description) && t.Contains(SimulatedPrinter.SerialNumber) && t.Contains("XD13Q2"), "Ziel mit Name, Seriennummer, Firmware");
            Assert.True(Messages.TargetText(p, null, null).Contains("Seriennummer: ?"), "fehlende Angaben als ?");
            Assert.True(Messages.TempResetLocked(false, false).Contains("Verbinde zuerst"), "nicht verbunden");
            Assert.True(Messages.TempResetLocked(true, true).Contains("schon einmal"), "schon versucht");
            Assert.True(Messages.TempResetLocked(true, false).Contains("Seriennummer"), "ohne Seriennummer");
            Assert.True(Messages.ActionText(true) != Messages.ActionText(false), "Text hängt vom Speicherzugriff ab");
        }
    }

    // ------------------------------------------------------------------ Haftungsausschluss und Hilfe (aus InkReset.exe)
    // Disclaimer.cs und HelpContent.cs brauchen WinForms und werden nicht mit den Tests gebaut. build.sh baut
    // InkReset.exe aber vorher in denselben Ordner, deshalb lesen diese Tests die fertige exe ueber Reflection.
    static class GuiContentTests
    {
        static Assembly gui;

        static Assembly Gui()
        {
            if (gui == null)
            {
                string exe = Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location), "InkReset.exe");
                Assert.True(File.Exists(exe), "InkReset.exe liegt nicht neben InkResetTests.exe (build.sh baut sie vorher): " + exe);
                gui = Assembly.LoadFrom(exe);
            }
            return gui;
        }

        // Statisches Feld oder statische Eigenschaft der GUI (Texte sind Eigenschaften, weil sie von der Sprache abhaengen)
        static object Value(string type, string name)
        {
            var t = Gui().GetType("InkReset." + type, true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var f = t.GetField(name, flags);
            if (f != null) return f.GetValue(null);
            var p = t.GetProperty(name, flags);
            Assert.True(p != null, type + "." + name + " fehlt");
            return p.GetValue(null);
        }

        // Fuehrt den Test in einer Sprache der GUI aus und stellt danach Deutsch wieder her
        static void InLanguage(bool english, Action test)
        {
            var english_ = Gui().GetType("InkReset.Lang", true).GetProperty("English");
            english_.SetValue(null, english);
            try { test(); }
            finally { english_.SetValue(null, false); }
        }

        static void TestHaftungsausschlussVollstaendig()
        {
            int count = 0;
            foreach (bool english in new[] { false, true })
                InLanguage(english, () =>
                {
                    string lang = english ? " (englisch)" : " (deutsch)";
                    var points = (string[][])Value("Disclaimer", "Points");
                    Assert.True(points.Length >= 5, "mindestens fünf Punkte, waren " + points.Length + lang);
                    if (count == 0) count = points.Length;
                    Assert.Equal(count, points.Length, "beide Sprachen haben gleich viele Punkte");
                    foreach (var p in points)
                    {
                        Assert.Equal(2, p.Length, "Punkt hat Stichwort und Text" + lang);
                        Assert.True(!string.IsNullOrWhiteSpace(p[0]) && p[0].EndsWith("."), "Stichwort endet mit Punkt: " + p[0]);
                        Assert.True(!string.IsNullOrWhiteSpace(p[1]) && p[1].Trim() == p[1], "Text ohne Leerraum am Rand: " + p[0]);
                    }
                    Assert.Equal(points.Length, points.Select(p => p[0]).Distinct().Count(), "Stichwörter eindeutig" + lang);

                    // Was README und Hilfe versprechen, muss im Dialog stehen
                    string all = string.Join(" ", points.Select(p => p[0] + " " + p[1]));
                    var words = english ? new[] { "brick", "guarantee", "Ink can leak", "warranty", "liable", "own risk" }
                                        : new[] { "Brick", "Garantie", "Tinte kann auslaufen", "Gewährleistung", "Haftung", "eigene Gefahr" };
                    foreach (var word in words)
                        Assert.True(all.Contains(word), "Haftungsausschluss erwähnt „" + word + "“" + lang);
                    Assert.True(((string)Value("Disclaimer", "Consent")).Contains(english ? "own risk" : "eigene Gefahr"), "Bestätigung nennt die eigene Gefahr" + lang);
                    Assert.True(((string)Value("Disclaimer", "Intro")).Contains(english ? "not come from Epson" : "nicht von Epson"), "Einleitung: nicht von Epson" + lang);
                    Assert.True(!string.IsNullOrWhiteSpace((string)Value("Disclaimer", "Title")), "Titel gesetzt" + lang);
                });
        }

        // Die Hilfe beginnt mit der Anleitung und verweist oben auf den Haftungsausschluss, der unten vollstaendig steht.
        // Prueft auch, dass Esc Umlaute und „…“ im RTF richtig kodiert.
        static void TestHilfeAnleitungZuerstHaftungsausschlussUnten()
        {
            foreach (bool english in new[] { false, true })
                InLanguage(english, () =>
                {
                    string lang = english ? " (englisch)" : " (deutsch)";
                    string text = HelpTextInSta();
                    string title = (string)Value("Disclaimer", "Title");
                    Assert.True(text.Contains((string)Value("Disclaimer", "Intro")), "Hilfe enthält die Einleitung" + lang);
                    foreach (var p in (string[][])Value("Disclaimer", "Points"))
                    {
                        Assert.True(text.Contains(p[0]), "Hilfe enthält Stichwort „" + p[0] + "“");
                        Assert.True(text.Contains(p[1]), "Hilfe enthält Text zu „" + p[0] + "“ unverfälscht");
                    }
                    int pointer = text.IndexOf(title, StringComparison.Ordinal);
                    int guide = text.IndexOf(english ? "How to proceed" : "So gehst du vor", pointer + 1, StringComparison.Ordinal);
                    int section = text.IndexOf(title + "\n" + (string)Value("Disclaimer", "Intro"), StringComparison.Ordinal);
                    Assert.True(pointer >= 0 && guide > pointer, "oben ein Verweis auf „" + title + "“, danach die Anleitung" + lang);
                    Assert.True(section > guide, "der Haftungsausschluss selbst steht nach der Anleitung" + lang);
                    // Fachbegriffe gehoeren nicht in die Hilfe fuer Laien
                    Assert.True(text.IndexOf("EEPROM", StringComparison.Ordinal) < 0, "kein „EEPROM“ in der Hilfe" + lang);
                    Assert.True(text.IndexOf("„NA“", StringComparison.Ordinal) < 0 && text.IndexOf("“NA”", StringComparison.Ordinal) < 0, "kein Rohcode „NA“" + lang);
                });
        }

        static string HelpTextInSta()
        {
            string text = null;
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try { text = HelpText(); }
                catch (Exception e) { error = e is TargetInvocationException ? e.InnerException : e; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);   // RichTextBox braucht STA
            thread.Start();
            thread.Join();
            if (error != null) throw new Exception("Hilfe bauen: " + error.GetType().Name + ": " + error.Message);
            return text;
        }

        static string HelpText()
        {
            var forms = Assembly.Load("System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            var drawing = Assembly.Load("System.Drawing, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a");
            var box = (IDisposable)Activator.CreateInstance(forms.GetType("System.Windows.Forms.RichTextBox", true));
            var font = (IDisposable)Activator.CreateInstance(drawing.GetType("System.Drawing.Font", true), "Segoe UI", 10f);
            try
            {
                var theme = Gui().GetType("InkReset.Theme", true).GetMethod("Fixed").Invoke(null, new object[] { false });
                Gui().GetType("InkReset.HelpContent", true).GetMethod("Fill").Invoke(null, new[] { box, theme, font });
                return (string)box.GetType().GetProperty("Text").GetValue(box);
            }
            finally
            {
                box.Dispose();
                font.Dispose();
            }
        }
    }
}
