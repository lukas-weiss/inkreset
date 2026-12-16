// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Unit-Tests des Kerns (xUnit v3). Sie brauchen weder Drucker noch Netzwerk.
// Aufruf: dotnet test. Asserts kommen aus TestSupport.cs (mit deutschen Meldungen), nicht aus xUnit.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace InkReset.Tests
{
    // ------------------------------------------------------------------ SNMP / BER
    public class SnmpTests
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

        [Fact]
        public static void TestOidKodierung()
        {
            byte[] enc = Snmp.EncodeOid(Snmp.ParseOid("1.3.6.1.4.1.1248"));
            Assert.Bytes(new byte[] { 0x2B, 0x06, 0x01, 0x04, 0x01, 0x89, 0x60 }, enc, "1248 in Basis 128");
        }

        [Fact]
        public static void TestGetAnfrageAufbau()
        {
            byte[] req = Snmp.BuildGet("public", 0x1234, Snmp.ParseOid("1.3.6.1.2.1.1.1.0"));
            Assert.Equal((byte)0x30, req[0], "äußere SEQUENCE");
            Assert.Equal(req.Length - 2, (int)req[1], "Gesamtlänge");
            Assert.True(Encoding.ASCII.GetString(req).Contains("public"), "Community enthalten");
            Assert.True(req.Contains((byte)0xA0), "GetRequest-PDU");
            Assert.Bytes(new byte[] { 0x05, 0x00 }, req.Skip(req.Length - 2).ToArray(), "NULL-Wert am Ende");
        }

        // Die Bytes der GET-Anfragen sind festgeschrieben, wie sie der eigene BER-Code bis Dezember 2026 erzeugt hat.
        // Ein Wechsel der SNMP-Library darf nichts an dem ändern, was zum Drucker geht (ADR-016).
        [Fact]
        public static void TestGetAnfrageBytesUnveraendert()
        {
            void Check(int id, string oid, string hex)
            {
                Assert.Equal(hex, Convert.ToHexString(Snmp.BuildGet("public", id, Snmp.ParseOid(oid))), "Anfrage für " + oid + " mit ID " + id);
            }
            Check(1, "1.3.6.1.2.1.25.3.2.1.3.1",
                  "302902010004067075626C6963A01C0201010201000201003011300F060B2B060102011903020103010500");
            Check(127, "1.3.6.1.2.1.1.1.0",
                  "302602010004067075626C6963A01902017F020100020100300E300C06082B060102010101000500");
            Check(128, "1.3.6.1.2.1.1.1.0",
                  "302702010004067075626C6963A01A02020080020100020100300E300C06082B060102010101000500");
            Check(4660, "1.3.6.1.2.1.1.1.0",
                  "302702010004067075626C6963A01A02021234020100020100300E300C06082B060102010101000500");
            Check(32767, "1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.115.116.1.0.1",
                  "303302010004067075626C6963A02602027FFF020100020100301A301806142B0601040189600102022C010102017374" +
                  "0100010500");
            Check(1073741829, "1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.124.124.16.0.74.54.66.189.33.48.0.7.78.98.115.106.99.98.122.98",
                  "304502010004067075626C6963A038020440000005020100020100302A302806242B0601040189600102022C01010201" +
                  "7C7C10004A3642813D213000074E62736A63627A620500");
            Check(999999, "1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.124.124.7.0.74.54.65.190.160.48.0",
                  "303C02010004067075626C6963A02F02030F423F02010002010030223020061C2B0601040189600102022C010102017C" +
                  "7C07004A3641813E812030000500");
            Check(42, "1.3.6.1.4.1.4294967295.16383.16384",
                  "302D02010004067075626C6963A02002012A02010002010030153013060F2B060104018FFFFFFF7FFF7F8180000500");
            Check(7, "1.3.6.1.4.1.1248" + string.Concat(Enumerable.Repeat(".200", 120)),
                  "3082011A02010004067075626C6963A082010B0201070201000201003081FF3081FC0681F72B06010401896081488148" +
                  "814881488148814881488148814881488148814881488148814881488148814881488148814881488148814881488148" +
                  "814881488148814881488148814881488148814881488148814881488148814881488148814881488148814881488148" +
                  "814881488148814881488148814881488148814881488148814881488148814881488148814881488148814881488148" +
                  "814881488148814881488148814881488148814881488148814881488148814881488148814881488148814881488148" +
                  "81488148814881488148814881488148814881488148814881488148814881488148814881488148814881480500");
        }

        [Fact]
        public static void TestAntwortRundreise()
        {
            byte[] resp = Response(4711, 0x04, Encoding.ASCII.GetBytes("EPSON ET-4800 Series"));
            int id; SnmpValue v;
            Assert.True(Snmp.ParseResponse(resp, out id, out v), "Antwort wird erkannt");
            Assert.Equal(4711, id, "Request-ID");
            Assert.Equal("EPSON ET-4800 Series", v.ToString(), "Wert");
        }

        [Fact]
        public static void TestAnfrageIstKeineAntwort()
        {
            byte[] req = Snmp.BuildGet("public", 1, Snmp.ParseOid("1.3.6.1.2.1.1.1.0"));
            int id; SnmpValue v;
            Assert.True(!Snmp.ParseResponse(req, out id, out v), "GetRequest wird nicht als Antwort akzeptiert");
        }

        [Fact]
        public static void TestKaputtePaketeWerfenNicht()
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

        [Fact]
        public static void TestLangeAntwortMitMehrbyteLaenge()
        {
            byte[] big = Encoding.ASCII.GetBytes(new string('x', 300));
            int id; SnmpValue v;
            Assert.True(Snmp.ParseResponse(Response(7, 0x04, big), out id, out v), "300-Byte-Wert");
            Assert.Equal(300, v.Data.Length, "Länge");
        }

        [Fact]
        public static void TestFehlerstatusGiltAlsFehlend()
        {
            var oid = Tlv(0x06, Snmp.EncodeOid(Snmp.ParseOid("1.3.6.1.2.1.1.1.0")));
            var pdu = Tlv(0xA2, Int(5), Int(2), Int(1), Tlv(0x30, Tlv(0x30, oid, new byte[] { 0x05, 0x00 })));
            int id; SnmpValue v;
            Assert.True(Snmp.ParseResponse(Tlv(0x30, Int(0), Tlv(0x04, Encoding.ASCII.GetBytes("public")), pdu), out id, out v), "erkannt");
            Assert.True(v.IsMissing, "noSuchName gilt als fehlend");
        }

        [Fact]
        public static void TestWerteAlsText()
        {
            Assert.Equal(1797.ToString("N0"), new SnmpValue { Tag = 0x41, Data = new byte[] { 0x07, 0x05 } }.ToString(), "Counter32");
            Assert.Equal("0 Tage 00:34:37", new SnmpValue { Tag = 0x43, Data = BitConverter.GetBytes(207700).Reverse().ToArray() }.ToString(), "TimeTicks");
            Assert.Equal("38:1A:52", new SnmpValue { Tag = 0x04, Data = new byte[] { 0x38, 0x1A, 0x52 } }.ToString(), "Binärdaten als Hex");
            Assert.Equal("(nicht vorhanden)", new SnmpValue { Tag = 0x80, Data = new byte[0] }.ToString(), "noSuchObject");
        }

        [Fact]
        public static void TestGeraetetexteOhneSteuerzeichen()
        {
            Assert.Equal("EPSON  48=0", Snmp.Clean("EPSON\r\n48=0\0\0"), "Zeilenumbrüche ersetzt, Nullbytes entfernt");
            Assert.True(Snmp.Clean(new string('A', 500)).Length <= 201, "auf 200 Zeichen gekürzt");
        }

        [Fact]
        public static void TestNurVollstaendigeIpAdressen()
        {
            Assert.Equal("192.168.178.50", new Snmp("192.168.178.50").Address.ToString(), "gültige Adresse");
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
    public class EpsonTests
    {
        static EpsonPrinter Et4800()
        {
            var p = new EpsonPrinter("127.0.0.1");   // kein Netzverkehr: es werden nur OIDs gebaut
            p.Model = PrinterModel.Find("EPSON ET-4800 Series");
            p.Description = "EPSON ET-4800 Series";
            return p;
        }

        static uint[] Tail(uint[] oid) { return oid.Skip(15).ToArray(); }   // ohne 1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1

        [Fact]
        public static void TestModellExaktErkannt()
        {
            Assert.True(PrinterModel.Find("EPSON ET-4800 Series") != null, "volle Beschreibung");
            Assert.True(PrinterModel.Find("ET-4800") != null, "Kurzname");
            Assert.True(PrinterModel.Find("EPSON ET-4800 Series EXTRA") == null, "kein Teilstring");
            Assert.True(PrinterModel.Find("EPSON ET-48000 Series") == null, "anderes Modell");
            Assert.True(PrinterModel.Find(null) == null, "null");
        }

        [Fact]
        public static void TestEepromLesebefehl()
        {
            uint[] t = Tail(Et4800().ReadOid(47));
            Assert.Bytes(new byte[] { 124, 124, 7, 0, 74, 54, 65, 190, 160, 47, 0 }, t.Select(x => (byte)x).ToArray(), "||-Lesebefehl Adresse 47");
            uint[] hi = Tail(Et4800().ReadOid(1604));
            Assert.Equal(1604 % 256, (int)hi[9], "Adresse niederwertig");
            Assert.Equal(1604 / 256, (int)hi[10], "Adresse höherwertig");
        }

        [Fact]
        public static void TestEepromSchreibbefehlMitSchluessel()
        {
            uint[] t = Tail(Et4800().WriteOid(48, 0));
            // || Laenge 16, Lese-Schluessel, 'B' und Pruefbytes, Adresse, Wert, Schreib-Schluessel "Maribaya" je +1
            var expected = new byte[] { 124, 124, 16, 0, 74, 54, 66, 189, 33, 48, 0, 0, 78, 98, 115, 106, 99, 98, 122, 98 };
            Assert.Bytes(expected, t.Select(x => (byte)x).ToArray(), "Schreibbefehl");
        }

        [Fact]
        public static void TestTemporaererResetNutzlast()
        {
            byte[] p = Et4800().TempResetPayload("TEST000001");
            Assert.Equal(22, p.Length, "2 Bytes Modus + 20 Bytes SHA-1");
            Assert.Equal((byte)1, p[0], "Modus 1");
            byte[] sha;
            using (var s = System.Security.Cryptography.SHA1.Create()) sha = s.ComputeHash(Encoding.ASCII.GetBytes("TEST000001"));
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

        [Fact]
        public static void TestStatusblockWieEt4800()
        {
            byte[] serial = Encoding.ASCII.GetBytes("TEST000001");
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
            Assert.Equal("TEST000001", s.Serial, "Seriennummer");
            Assert.Equal(2, s.Boxes.Count, "zwei Kissen");
            Assert.Equal(2, s.Boxes[0].State, "Kissen 1 voll");
            Assert.Equal(0, s.Boxes[1].State, "Kissen 2 nicht voll");
            Assert.Equal(4, s.Inks.Count, "vier Tinten");
            Assert.Equal("Schwarz", s.Inks[0].Key, "erste Tinte");
            Assert.Equal(105, s.Inks[0].Value, "Füllstand");
        }

        [Fact]
        public static void TestStatusblockZusatzfelder()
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

        [Fact]
        public static void TestStatusblockKaputtWirftNicht()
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
        public string RwAnswer = "rw:01:OK;", Serial = "TEST000001";
        public int Calls, LastRetries = -1, Writes, WriteRetries = -1;
        public string WriteAnswer;   // null: wie der Drucker (||:42:OK;)
        public string Firmware = "XD13Q2";
        public int AddressOffset;   // > 0: Drucker meldet eine falsche Adresse

        internal override SnmpValue GetValue(uint[] oid, int retries)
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
                Writes++; WriteRetries = retries;
                if (!Locked && !IgnoreWrites) Eeprom[addr] = cmd[11];
                answer = WriteAnswer ?? (Locked ? "||:42:NA;" : "||:42:OK;");
            }
            else if (name == "rw") answer = RwAnswer;
            else if (name == "vi") answer = "vi:00:" + Firmware + ";";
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

    public class PrinterTests
    {
        [Fact]
        public static void TestGeraeteantwortGekuerzt()
        {
            string p = EpsonPrinter.Printable(new string('A', 60000) + "\x01");
            Assert.True(p.Length < 260, "auf etwa 200 Zeichen gekürzt");
            Assert.True(p.Contains("60001 Zeichen"), "Länge genannt");
            Assert.Equal("\\x01", EpsonPrinter.Printable("\x01"), "Steuerzeichen sichtbar");
            Assert.Equal("(leer)", EpsonPrinter.Printable(""), "leer");
        }

        [Fact]
        public static void TestResetsEinzahlUndMehrzahl()
        {
            Assert.Equal("1 temporärer Reset", MaintenanceBox.ResetsText(1), "Einzahl");
            Assert.Equal("0 temporäre Resets", MaintenanceBox.ResetsText(0), "null");
            Assert.Equal("3 temporäre Resets", MaintenanceBox.ResetsText(3), "Mehrzahl");
        }

        static EpsonPrinter Printer(FakeSnmp f)
        {
            return new EpsonPrinter(f) { Model = PrinterModel.Find("ET-4800"), Description = "EPSON ET-4800 Series" };
        }

        [Fact]
        public static void TestZaehlerProzentHoechstesByteZuletzt()
        {
            var f = new FakeSnmp();
            f.Eeprom[48] = 0x10; f.Eeprom[49] = 0x27; f.Eeprom[47] = 0x00;   // 0x2710 = 10000
            var c = PrinterModel.Find("ET-4800").Counters[0];
            Assert.Equal(Math.Round(10000 / 63.46, 2), Printer(f).ReadPercent(c), "Prozent aus Adressen 48 (LSB), 49 (MSB)");
        }

        [Fact]
        public static void TestZaehlerProzentOhneMerkerByte()
        {
            // Werte wie am echten ET-4800 (XD13Q2) ueber USB gelesen: 47 und 254 stehen auf 01
            var f = new FakeSnmp();
            f.Eeprom[48] = 0xD0; f.Eeprom[49] = 0x18; f.Eeprom[47] = 0x01;
            f.Eeprom[50] = 0x00; f.Eeprom[51] = 0x00;
            f.Eeprom[252] = 0x2C; f.Eeprom[253] = 0x01; f.Eeprom[254] = 0x01;
            var p = Printer(f);
            var c = PrinterModel.Find("ET-4800").Counters;
            Assert.Equal(Math.Round(6352 / 63.46, 2), p.ReadPercent(c[0]), "Hauptkissen 100,1 %, nicht 1132 %");
            Assert.Equal(0.0, p.ReadPercent(c[1]), "Randloskissen 0 %");
            Assert.Equal(Math.Round(300 / 13.0, 2), p.ReadPercent(c[2]), "drittes Kissen 23,1 %");
        }

        [Fact]
        public static void TestGesperrtesEepromWirft()
        {
            var f = new FakeSnmp { Locked = true };
            Assert.Throws<IOException>(() => Printer(f).ReadByte(47), "||:41:NA;");
        }

        [Fact]
        public static void TestFalscheAdresseInAntwortWirft()
        {
            var f = new FakeSnmp { AddressOffset = 1 };
            Assert.Throws<IOException>(() => Printer(f).ReadByte(47), "Adresse weicht ab");
        }

        [Fact]
        public static void TestSchreibenWirdZurueckgelesen()
        {
            var f = new FakeSnmp();
            Printer(f).WriteByte(48, 7);
            Assert.Equal((byte)7, f.Eeprom[48], "geschrieben");
            var g = new FakeSnmp { IgnoreWrites = true };
            g.Eeprom[48] = 9;
            Assert.Throws<WriteNotAppliedException>(() => Printer(g).WriteByte(48, 0), ":OK; ohne echte Änderung wird erkannt");
        }

        [Fact]
        public static void TestTemporaererResetOhneWiederholung()
        {
            var f = new FakeSnmp();
            Printer(f).TempReset("TEST000001");
            Assert.Equal(1, f.Calls, "genau ein Aufruf");
            Assert.Equal(0, f.LastRetries, "keine Wiederholung");
            var t = new FakeSnmp { Timeout = true };
            Assert.Throws<TempResetUnclearException>(() => Printer(t).TempReset("TEST000001"), "Zeitüberschreitung ist unklar, nicht wiederholt");
            Assert.Equal(1, t.Calls, "auch bei Zeitüberschreitung nur ein Versuch");
            Assert.Throws<IOException>(() => Printer(new FakeSnmp { RwAnswer = "rw:01:NA;" }).TempReset("X"), "Ablehnung");
        }

        [Fact]
        public static void TestGeraetewechselWirdErkannt()
        {
            var f = new FakeSnmp();
            Printer(f).CheckSameDevice("TEST000001");
            Assert.Throws<IOException>(() => Printer(f).CheckSameDevice("ANDERES"), "andere Seriennummer");
            Assert.Throws<IOException>(() => Printer(f).CheckSameDevice(null), "unbekannte Seriennummer");
        }
    }

    // ------------------------------------------------------------------ Lizenzen
    public class LicenseTests
    {
        [Fact]
        public static void TestLizenzVonEpsonUsbStecktInDerExe()
        {
            using (var s = typeof(WinUsbSnmp).Assembly.GetManifestResourceStream("Licenses/epson-usb.txt"))
            {
                Assert.True(s != null, "Lizenztext eingebettet");
                string text = new StreamReader(s).ReadToEnd();
                Assert.True(text.Contains("MIT License") && text.Contains("Onur Kesim") && text.Contains("Ircama"), "MIT mit beiden Urhebern");
            }
            // Jede Lizenz liegt im Modul, das den Code oder die Daten enthält: Transport (D4) und Printers (Modell-Liste)
            using (var s = typeof(PrinterModel).Assembly.GetManifestResourceStream("Licenses/epson_print_conf.txt"))
            {
                Assert.True(s != null && new StreamReader(s).ReadToEnd().Contains("EUPL-1.2"), "EUPL der Modell-Liste eingebettet");
            }
        }
    }

    // ------------------------------------------------------------------ Modell-Liste aus epson_print_conf
    public class ModelCatalogTests
    {
        [Fact]
        public static void TestKatalogLaedtUndIstNieGetestet()
        {
            var all = ModelCatalog.All;
            Assert.True(all.Count >= 100, "über 100 Modellnamen inklusive Aliase");
            Assert.True(all.All(m => !m.Tested), "kein Eintrag aus der Community-Liste gilt als getestet");
            Assert.True(all.All(m => m.Counters != null && m.ResetValues != null), "nie halb gefüllt");
            Assert.True(PrinterModel.Known.All(m => m.Tested), "eigene Modelle sind getestet");
        }

        [Fact]
        public static void TestKatalogFindetAliasUndExakt()
        {
            var m = ModelCatalog.Find("EPSON ET-2720 Series");
            Assert.True(m != null && m.Name == "ET-2720", "über Beschreibung");
            Assert.True(ModelCatalog.Find("EPSON ET-2721 Series") != null, "Alias aufgelöst");
            Assert.True(ModelCatalog.Find("EPSON ET-27") == null, "kein Teilstring");
            Assert.True(ModelCatalog.Find(null) == null, "null");
        }

        [Fact]
        public static void TestKatalogEt4800ZeigtDieAbweichung()
        {
            // Die Community-Liste nimmt 47 als drittes Byte; die getestete Fassung nicht. Der Test haelt das fest.
            var community = ModelCatalog.Find("ET-4800");
            Assert.True(community.Counters[0].Addresses.SequenceEqual(new[] { 48, 49, 47 }), "Community: drei Bytes");
            Assert.True(PrinterModel.Find("ET-4800").Counters[0].Addresses.SequenceEqual(new[] { 48, 49 }), "getestet: zwei Bytes");
        }

        [Fact]
        public static void TestKatalogVerwirftUngueltigeEintraege()
        {
            string json = "{\"models\":[" +
                "{\"name\":\"OK\",\"readKey\":[1,2],\"writeKey\":\"abc\",\"counters\":[{\"addresses\":[1,2],\"divider\":1.5,\"kind\":\"main\"}],\"resetValues\":[[1,0]]}," +
                "{\"name\":\"Schluessel\",\"readKey\":[1,2,3]}," +
                "{\"name\":\"Byte\",\"resetValues\":[[1,300]]}," +
                "{\"name\":\"Adresse\",\"counters\":[{\"addresses\":[-1],\"divider\":1}]}," +
                "{\"name\":\"Teiler\",\"counters\":[{\"addresses\":[1],\"divider\":0}]}," +
                "{\"name\":\"\"}]}";
            var list = ModelCatalog.Parse(json);
            Assert.Equal(1, list.Count, "nur der gültige Eintrag");
            Assert.Equal("OK", list[0].Name, "Name");
        }
    }

    // ------------------------------------------------------------------ Datenordner
    public class DataFolderTests
    {
        static string Dir()
        {
            return TempDirs.New();
        }

        [Fact]
        public static void TestDatenNebenDerExeWennBeschreibbar()
        {
            string exe = Dir(), docs = Path.Combine(Dir(), "Dokumente-InkReset");
            Assert.Equal(Path.Combine(exe, "InkReset-Daten"), DataFolder.ForReading(exe, docs), "bevorzugt neben der exe");
            Assert.True(!Directory.Exists(Path.Combine(exe, "InkReset-Daten")), "Lesen legt nichts an");
            Assert.Equal(0, Directory.GetFileSystemEntries(exe).Length, "Schreibtest hinterlässt nichts");
            Assert.Equal(Path.Combine(exe, "InkReset-Daten"), DataFolder.ForWriting(exe, docs), "Schreiben neben der exe");
            Assert.True(Directory.Exists(Path.Combine(exe, "InkReset-Daten")) && !Directory.Exists(docs), "nur der eine Ordner");
        }

        [Fact]
        public static void TestAusweichenAufDokumente()
        {
            string root = Dir(), docs = Path.Combine(Dir(), "Dokumente-InkReset");
            string exe = Path.Combine(root, "datei-statt-ordner");
            File.WriteAllText(exe, "x");                     // hier kann kein Ordner entstehen
            Assert.Equal(docs, DataFolder.ForWriting(exe, docs), "weicht aus");
            Assert.True(Directory.Exists(docs), "Dokumente-Ordner angelegt");
            Assert.Equal(docs, DataFolder.ForReading(exe, docs), "liest dann auch dort");
        }

        [Fact]
        public static void TestVorhandenerDokumenteOrdnerGiltFuerLesenUndSchreiben()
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
    public class BackupTests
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

        [Fact]
        public static void TestVerlaufInSqlite()
        {
            string dir = Dir();
            Assert.Equal(0, HistoryLog.Load(dir, 10).Count, "ohne Datenbank leer, nichts angelegt");
            Assert.True(!File.Exists(HistoryLog.PathIn(dir)), "Lesen legt keine Datei an");
            HistoryLog.Add(dir, "Temporärer Reset", "bestätigt", "EPSON ET-4800 Series", "192.168.178.50", "TEST000001", "Reset-Zähler vorher 0, danach 1");
            HistoryLog.Add(dir, "Temporärer Reset", "fehlgeschlagen", "Gerät\nmit\tUmbruch", "1.2.3.4", "S'); DROP TABLE verlauf; --", null);
            var all = HistoryLog.Load(dir, 10);
            Assert.Equal(2, all.Count, "zwei Einträge");
            Assert.Equal("fehlgeschlagen", all[0].Result, "neueste zuerst");
            Assert.Equal("S'); DROP TABLE verlauf; --", all[0].Serial, "Werte nur gebunden, nie als SQL");
            Assert.True(all[0].Device.IndexOf('\n') < 0 && all[0].Device.IndexOf('\t') < 0, "keine Steuerzeichen aus dem Gerät");
            Assert.Equal("Reset-Zähler vorher 0, danach 1", all[1].Details, "Umlaute bleiben erhalten");
            Assert.Equal(AppVersion.Program, all[1].Program, "Programm mit Version");
            Assert.Equal(1, HistoryLog.Load(dir, 1).Count, "Limit");
            Assert.True(HistoryLog.TryAdd(dir, "x", "erfunden", "", "", "", "") != null, "unbekanntes Ergebnis lehnt die Datenbank ab");
            Assert.Equal(2, HistoryLog.Load(dir, 10).Count, "abgelehnter Eintrag hinterlässt nichts");
            string longText = new string('x', 600) + " Datei inkreset-backup-1.txt";
            HistoryLog.Add(dir, "Dauerhafter Reset", "unklar", "d", "a", "s", longText);
            Assert.Equal(longText, HistoryLog.Load(dir, 1)[0].Details, "lange Details bleiben vollständig (Backup-Name am Ende)");
            HistoryLog.Add(dir, "Nachtrag-Test", "erledigt", "d", "a", "s", "alt");
            using (var db = Sqlite.Open(HistoryLog.PathIn(dir), false))
                db.Run("UPDATE verlauf SET zeit = '2000-01-01 00:00:00' WHERE aktion = 'Nachtrag-Test'");
            Assert.True(HistoryLog.Load(dir, 10)[0].Action != "Nachtrag-Test", "sortiert nach Zeit, nicht nach Einfügen");
            Assert.True(HistoryLog.TryAdd("\0ungültig", "a", "erledigt", "c", "d", "e", "f") != null, "Fehler beim Speichern wird gemeldet, nicht geworfen");
            using (var db = Sqlite.Open(HistoryLog.PathIn(dir), false)) db.Exec("PRAGMA user_version = 99");
            Assert.True(HistoryLog.TryAdd(dir, "a", "erledigt", "", "", "", "") != null, "neuere Datenbank wird nicht verändert");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestSqliteUnterWindowsNurAusSystem32()
        {
            Xunit.Assert.SkipUnless(OperatingSystem.IsWindows(), "winsqlite3.dll gibt es nur unter Windows");
            string dir = Dir();
            HistoryLog.Add(dir, "Temporärer Reset", "bestätigt", "d", "a", "s", "x");
            Assert.Equal("winsqlite3", SQLitePCL.raw.GetNativeLibraryName(), "SQLite aus Windows, nicht das mitgelieferte e_sqlite3");
            string loaded = null;
            foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                if (string.Equals(m.ModuleName, "winsqlite3.dll", StringComparison.OrdinalIgnoreCase)) loaded = m.FileName;
            Assert.True(loaded != null && string.Equals(Path.GetDirectoryName(loaded), Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase),
                        "winsqlite3.dll aus System32 geladen: " + loaded);
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestVerlaufErweitertAlteDatenbankUndSpeichertZustand()
        {
            string dir = Dir();
            // Datenbank wie aus Version 1, mit einem Eintrag
            using (var db = Sqlite.Open(HistoryLog.PathIn(dir), false))
            {
                db.Exec("CREATE TABLE verlauf (id INTEGER PRIMARY KEY, zeit TEXT NOT NULL, aktion TEXT NOT NULL, ergebnis TEXT NOT NULL CHECK (ergebnis IN ('bestätigt', 'unklar', 'fehlgeschlagen', 'erledigt')), drucker TEXT NOT NULL DEFAULT '', adresse TEXT NOT NULL DEFAULT '', seriennummer TEXT NOT NULL DEFAULT '', details TEXT NOT NULL DEFAULT '', programm TEXT NOT NULL DEFAULT '')");
                db.Run("INSERT INTO verlauf (zeit, aktion, ergebnis, programm) VALUES ($1, $2, $3, $4)", "2026-12-01 10:00:00", "Alt", "erledigt", "InkReset");
                db.Exec("PRAGMA user_version = 1");
            }
            var old = HistoryLog.Load(dir, 10);
            Assert.Equal(1, old.Count, "Version 1 lesbar, ohne sie zu ändern");
            Assert.Equal("2026-12-01 10:00:00", old[0].Recorded, "eingetragen fällt auf die Zeit zurück");
            HistoryLog.Add(dir, "Temporärer Reset", "bestätigt", "EPSON ET-4800 Series", "USB (usbprint)", "TEST000001", "d",
                        "rw:01:OK;\nHex: 72 77", "Zustand: Fehler\r\nTintenkissen 1: voll", "Zustand: Bereit\nTintenkissen 1: nicht voll\u0007");
            var all = HistoryLog.Load(dir, 10);
            Assert.Equal(2, all.Count, "alter Eintrag bleibt erhalten");
            Assert.Equal("Alt", all[1].Action, "alter Eintrag unverändert");
            Assert.Equal("2026-12-01 10:00:00", all[1].Recorded, "eingetragen für alte Einträge ergänzt");
            Assert.Equal("rw:01:OK;\nHex: 72 77", all[0].Answer, "Antwort mehrzeilig gespeichert");
            Assert.Equal("Zustand: Fehler\nTintenkissen 1: voll", all[0].Before, "Zustand vorher");
            Assert.Equal("Zustand: Bereit\nTintenkissen 1: nicht voll", all[0].After, "Steuerzeichen entfernt, Zeilen bleiben");
            Assert.True(!all[0].Backfilled && all[0].Recorded == all[0].Time, "nicht nachgetragen");
            using (var db = Sqlite.Open(HistoryLog.PathIn(dir), true))
                Assert.Equal(2L, db.ScalarInt("PRAGMA user_version"), "auf Version 2 erweitert");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestSpeichernUndLaden()
        {
            string dir = Dir();
            var allowed = PrinterModel.Known[0].BackupAddresses();
            var values = new Dictionary<int, byte> { { 49, 3 }, { 48, 200 }, { 253, 94 } };
            string file = Backup.Save(dir, Printer("EPSON ET-4800 Series"), "TEST000001", values, "Test");
            Assert.True(File.ReadAllText(file).Contains("# Version: " + AppVersion.Display + Environment.NewLine), "Backup nennt die Version");
            var d = Backup.Load(file, allowed);
            Assert.Equal("ET-4800", d.Model, "Modell");
            Assert.Equal("TEST000001", d.Serial, "Seriennummer");
            Assert.Equal(3, d.Values.Count, "Anzahl");
            Assert.Equal((byte)200, d.Values[48], "Wert");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestZweiSicherungenInDerselbenSekunde()
        {
            string dir = Dir();
            var v = new Dictionary<int, byte> { { 47, 1 } };
            string a = Backup.Save(dir, Printer("x"), "S", v, "a");
            System.Threading.Thread.Sleep(5);
            string b = Backup.Save(dir, Printer("x"), "S", v, "b");
            Assert.True(a != b && File.Exists(a) && File.Exists(b), "beide Dateien bleiben erhalten");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestKopfzeilenKoennenKeineWerteEinschleusen()
        {
            string dir = Dir();
            var allowed = PrinterModel.Known[0].BackupAddresses();
            string file = Backup.Save(dir, Printer("EPSON\r\n48=0\r\n# Seriennummer: FREMD"), "S1", new Dictionary<int, byte> { { 49, 9 } }, "Test");
            var d = Backup.Load(file, allowed);
            Assert.Equal(1, d.Values.Count, "nur der echte Wert");
            Assert.Equal("S1", d.Serial, "Seriennummer nicht überschrieben");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestUngueltigeDateienAbgelehnt()
        {
            string dir = Dir();
            var allowed = PrinterModel.Known[0].BackupAddresses();
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "# Modell: ET-4800\n1000=0\n"), allowed), "fremde Adresse");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "48=1\n48=2\n"), allowed), "doppelte Adresse");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "48=300\n"), allowed), "Wert über 255");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "48\n"), allowed), "Zeile ohne =");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "47=0\n"), allowed), "Kennbyte 47 ist nie schreibbar");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "# nur Kommentar\n"), allowed), "keine Werte");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, "# Seriennummer: A\n# Seriennummer: B\n47=1\n"), allowed), "doppelte Kopfzeile");
            Assert.Throws<FormatException>(() => Backup.Load(Write(dir, new string('#', 70 * 1024)), allowed), "zu groß");
            Directory.Delete(dir, true);
        }
    }

    // ------------------------------------------------------------------ Sprache
    public class LangTests
    {
        [Fact]
        public static void TestSpracheWahl()
        {
            Assert.True(Lang.Choose(new[] { "--lang", "en" }, "de", "de"), "--lang en gewinnt gegen gespeicherte Wahl");
            Assert.True(!Lang.Choose(new[] { "--lang", "de" }, "en", "en"), "--lang de gewinnt");
            Assert.True(Lang.Choose(new string[0], "en", "de"), "gespeicherte Wahl gewinnt gegen Windows");
            Assert.True(!Lang.Choose(new string[0], null, "de"), "deutsches Windows: Deutsch");
            Assert.True(Lang.Choose(new string[0], null, "fr"), "anderes Windows: Englisch");
            Assert.True(!Lang.Choose(new[] { "--lang", "xx" }, "kaputt", "de"), "ungültige Werte werden ignoriert");
            Assert.True(!Lang.Choose(new[] { "--lang" }, null, "de"), "--lang ohne Wert wird ignoriert");
        }

        [Fact]
        public static void TestSpracheInEinstellungsdatei()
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

        [Fact]
        public static void TestKernTexteEnglisch()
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
                Assert.Equal("failed", HistoryLog.Show(HistoryLog.Failed), "Ergebnis im Verlauf");
                Assert.Equal("Temporary reset", HistoryLog.Show(HistoryLog.TempReset), "Aktion im Verlauf");
                Assert.Equal("etwas Eigenes", HistoryLog.Show("etwas Eigenes"), "unbekannte Werte bleiben");
            }
            finally { Lang.English = false; }
            Assert.Equal("fehlgeschlagen", HistoryLog.Show(HistoryLog.Failed), "auf Deutsch unverändert");
            Assert.Equal("Haupt-Tintenkissen", PrinterModel.Known[0].Counters[0].Name, "Zählername wieder deutsch");
        }
    }

    // ------------------------------------------------------------------ Simulator (--fake-printer)
    public class SimulatorTests
    {
        static EpsonPrinter Connected(SimulatedPrinter sim)
        {
            var p = new EpsonPrinter(sim);
            Assert.Equal(SimulatedPrinter.Description, p.Connect(), "Gerätename");
            Assert.True(p.Model != null && p.Model.Name == "ET-4800", "als ET-4800 erkannt");
            return p;
        }

        [Fact]
        public static void TestSimulatorNenntSichNirgendsEpson()
        {
            var p = Connected(new SimulatedPrinter { DelayMs = 0 });
            Assert.True(PrinterModel.Find(SimulatedPrinter.Description) == null, "kein Name, den echte Drucker melden");
            var values = p.CollectInfo().SelectMany(s => s.Items).Select(i => i.Value).ToList();
            values.Add(p.Description);
            values.Add(p.Snmp.Target);
            foreach (string v in values)
                Assert.True(v == null || v.IndexOf("epson", StringComparison.OrdinalIgnoreCase) < 0, "kein Epson in: " + v);
        }

        [Fact]
        public static void TestSimulatorVerhaeltSichWieEt4800()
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

        [Fact]
        public static void TestSimulatorTemporaererReset()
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

        [Fact]
        public static void TestSimulatorDauerhafterResetUndSperre()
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

        [Fact]
        public static void TestDatenordnerFestFuerSimulator()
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
    public class MessagesTests
    {
        [Fact]
        public static void TestFehlermeldungenFuerLaien()
        {
            string net = Messages.Friendly(new IOException("Keine Antwort vom Drucker (192.168.178.50). Ist er eingeschaltet und im selben Netz?"));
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

        [Fact]
        public static void TestZielBeschreibungUndSperrgrund()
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
}
