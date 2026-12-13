// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Tests fuer USB ueber WinUSB (D4-Sitzung und WinUsbSnmp) gegen einen nachgebauten D4-Drucker.
// Laufen ohne Drucker und ohne Windows; die Antworten folgen dem, was der echte ET-4800 (XD13Q2) am 12.12.2026
// ueber USB geschickt hat.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace InkReset.Tests
{
    // Ein Drucker hinter einer USB-Leitung: versteht D4 auf Kanal 0 und EPSON-CTRL auf Kanal 2
    class FakeD4Printer : IUsbPipe
    {
        public byte Revision = 0x10;
        public bool AnswerD4 = true;
        public Func<byte[], byte[]> Handler;      // EPSON-CTRL-Frame → Antwort (null = keine Antwort)
        public List<string> Commands = new List<string>();
        public bool Disposed;
        readonly Queue<byte[]> outbox = new Queue<byte[]>();
        byte[] inbox = new byte[0];

        public void Write(byte[] data, int timeoutMs)
        {
            inbox = inbox.Concat(data).ToArray();
            byte[] rest;
            D4Packet p;
            while ((p = D4Session.ParsePacket(inbox, out rest)) != null) { inbox = rest; Handle(p); }
        }

        void Reply(byte socket, byte[] payload) { outbox.Enqueue(D4Session.BuildPacket(socket, socket, payload, 1)); }

        void Handle(D4Packet p)
        {
            if (!AnswerD4) return;
            if (p.Psid == 0)
            {
                switch (p.Payload.Length > 0 ? p.Payload[0] : 0xFF)
                {
                    case 0x45: Reply(0, new byte[] { 0xC5, 0x00 }); break;   // Einstieg, im D4-Modus als Befehl 0x45 gelesen
                    case 0x00:
                        Reply(0, p.Payload[1] == Revision ? new byte[] { 0x80, 0x00, Revision } : new byte[] { 0x80, 0x02, Revision });
                        break;
                    case 0x01: Reply(0, new byte[] { 0x81, 0x00, 0x02, 0x02, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00 }); break;
                    case 0x04: Reply(0, new byte[] { 0x84, 0x00, 0x02, 0x02 }); break;
                    case 0x03: Reply(0, new byte[] { 0x83, 0x00, 0x02, 0x02 }); break;
                }
            }
            else if (p.Psid == D4Session.CtrlSocket)
            {
                Commands.Add(Encoding.ASCII.GetString(p.Payload, 0, 2));
                byte[] r = Handler(p.Payload);
                if (r != null) Reply(D4Session.CtrlSocket, r);
            }
        }

        public byte[] Read(int maxLength, int timeoutMs) { return outbox.Count > 0 ? outbox.Dequeue() : new byte[0]; }

        // Fuer Stoerungen: ein Paket, das zu keiner Anfrage gehoert, oder rohe Bytes (z.B. ein halber Kopf)
        public void Inject(byte socket, byte[] payload) { Reply(socket, payload); }
        public void InjectRaw(byte[] raw) { outbox.Enqueue(raw); }
        public void Dispose() { Disposed = true; }

        // Ein ET-4800 mit den am 12.12.2026 ueber USB gelesenen Zellen
        public static FakeD4Printer Et4800()
        {
            var cells = new Dictionary<int, byte> { [47] = 0x01, [48] = 0xD0, [49] = 0x18, [50] = 0, [51] = 0, [252] = 0x2C, [253] = 0x01, [254] = 0x01 };
            var f = new FakeD4Printer();
            f.Handler = frame =>
            {
                string name = Encoding.ASCII.GetString(frame, 0, 2);
                if (name == "di") return Encoding.ASCII.GetBytes("@EJL ID\r\nMFG:EPSON;CMD:ESCPL2,BDC,D4,D4PX;MDL:ET-4800 Series;CLS:PRINTER;\f");
                if (name == "||")
                {
                    if (frame[4] != 74 || frame[5] != 54) return Encoding.ASCII.GetBytes("\0||:41:NA;\f");
                    int addr = frame[9] | frame[10] << 8;
                    byte v;
                    cells.TryGetValue(addr, out v);
                    return Encoding.ASCII.GetBytes("@BDC PS\r\nEE:" + addr.ToString("X4") + v.ToString("X2") + ";\f");
                }
                return null;
            };
            return f;
        }
    }

    public class WinUsbTests
    {
        static D4Timeouts Fast { get { return D4Timeouts.Scale(0.01); } }

        [Fact]
        public static void TestD4PaketKopf()
        {
            Assert.Bytes(new byte[] { 2, 2, 0, 8, 8, 0, 1, 2 }, D4Session.BuildPacket(2, 2, new byte[] { 1, 2 }, 8), "Kopf: Kanäle, Länge big endian, Credit");
            byte[] rest;
            Assert.True(D4Session.ParsePacket(new byte[] { 0, 0, 0, 9, 1, 0, 0x80 }, out rest) == null, "unvollständiges Paket: noch nicht lesbar");
            var p = D4Session.ParsePacket(new byte[] { 0, 0, 0, 9, 1, 0, 0x80, 0x00, 0x10, 0xAA }, out rest);
            Assert.Bytes(new byte[] { 0x80, 0x00, 0x10 }, p.Payload, "Nutzlast");
            Assert.Bytes(new byte[] { 0xAA }, rest, "Rest bleibt im Puffer");
        }

        [Fact]
        public static void TestEinstiegIstImD4ModusEinPaket()
        {
            // Darum antwortet ein Drucker, der schon D4 spricht, auf den Einstieg mit c5 00 (Antwort auf Befehl 0x45)
            byte[] rest;
            var p = D4Session.ParsePacket(D4Session.EnterSequence, out rest);
            Assert.Equal(27, D4Session.EnterSequence.Length, "Länge des Einstiegs");
            Assert.Equal((byte)0x45, p.Payload[0], "erstes Byte der Nutzlast ist 'E'");
            Assert.Equal(0, rest.Length, "genau ein Paket");
        }

        [Fact]
        public static void TestD4AufbauMitRevision10()
        {
            var f = FakeD4Printer.Et4800();
            var s = new D4Session(f, Fast);
            Assert.Equal((byte)0x10, s.Connect(), "Revision vom Drucker übernommen (erst 0x20 angeboten)");
            Assert.True(s.Connected, "verbunden");
        }

        [Fact]
        public static void TestD4OhneAntwort()
        {
            var f = FakeD4Printer.Et4800();
            f.AnswerD4 = false;
            Assert.Throws<D4Exception>(() => new D4Session(f, Fast).Connect(), "Drucker schweigt: D4-Fehler");
        }

        [Fact]
        public static void TestLeerePaketeZaehlenNichtAlsAntwort()
        {
            int calls = 0;
            byte[] r = WinUsbPipe.ReadSkippingEmpty(left => ++calls <= 1600 ? new byte[0] : new byte[] { 1, 2 }, 10000);
            Assert.Bytes(new byte[] { 1, 2 }, r, "Daten nach 1600 leeren Paketen");
            Assert.Equal(0, WinUsbPipe.ReadSkippingEmpty(left => null, 10000).Length, "Zeitüberschreitung: leer");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(0, WinUsbPipe.ReadSkippingEmpty(left => new byte[0], 50).Length, "nur leere Pakete: leer");
            Assert.True(watch.ElapsedMilliseconds < 5000, "hört nach der Wartezeit auf");
        }

        [Fact]
        public static void TestWinUsbSnmpLiestWieUeberDasNetz()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                Assert.Equal("EPSON ET-4800 Series", b.Device, "Gerätename aus di");
                Assert.Equal("USB (WinUSB)", b.Target, "Ziel");
                var p = new EpsonPrinter(b);
                Assert.Equal("EPSON ET-4800 Series", p.Connect(), "Beschreibung über hrDeviceDescr");
                Assert.True(p.Model != null, "Modell erkannt");
                Assert.Equal((byte)0x01, p.ReadByte(47), "Adresse 47 über USB lesbar");
                Assert.Equal(Math.Round(6352 / 63.46, 2), p.ReadPercent(p.Model.Counters[0]), "Hauptkissen 100,1 %");
                Assert.True(b.GetValue(Snmp.ParseOid("1.3.6.1.2.1.1.5.0")).IsMissing, "Standard-MIB gibt es über USB nicht");
                string info = InfoSection.ToText(p.CollectInfo());   // Sprache egal: andere Tests schalten sie um
                Assert.True((info.Contains("EEPROM über USB") || info.Contains("EEPROM over USB")) &&
                            !info.Contains("EEPROM über Netzwerk") && !info.Contains("EEPROM over the network"), "Druckerinfos nennen USB");
            }
            Assert.True(f.Disposed, "Leitung geschlossen");
        }

        [Fact]
        public static void TestWinUsbSnmpFalscherSchluesselWieGesperrt()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                var p = new EpsonPrinter(b) { Model = new PrinterModel { Name = "X", ReadKey = new byte[] { 1, 2 } } };
                Assert.Throws<IOException>(() => p.ReadByte(47), "NA-Antwort: nicht lesbar");
            }
        }

        [Fact]
        public static void TestWinUsbSnmpOhneAntwortUndNachDemSchliessen()
        {
            var f = FakeD4Printer.Et4800();
            var b = new WinUsbSnmp(f, Fast);
            Assert.Throws<IOException>(() => b.GetValue(Snmp.ParseOid("1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.115.116.1.0.1")), "keine Antwort auf st");
            Assert.True(f.Commands.Contains("st"), "Befehl kam an");
            Assert.Throws<IOException>(() => b.GetValue(Snmp.ParseOid("1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.115.116.5.0.1")), "Länge passt nicht: ungültig");
            b.Dispose();
            Assert.Throws<NotSentException>(() => b.GetValue(Snmp.ParseOid("1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.115.116.1.0.1")), "geschlossen: nicht gesendet");
        }

        // A device that never stops sending: reading until the line is quiet must stop (Serena Security S1)
        sealed class EndlessPipe : IUsbPipe
        {
            public void Write(byte[] data, int timeoutMs) { }
            public byte[] Read(int maxLength, int timeoutMs) { return new byte[maxLength]; }
            public void Dispose() { }
        }

        [Fact]
        public static void TestUsbDauerfeuerHaengtNicht()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Throws<D4Exception>(() => new D4Session(new EndlessPipe(), Fast).Connect(), "ununterbrochene Daten: Abbruch");
            Assert.True(watch.ElapsedMilliseconds < Fast.IdleMs + 2000, "mit Grenze, nicht endlos");
        }

        // Quiet until asked, then a packet header that announces a long payload, then one byte per read (reviews of PR #4)
        sealed class SlowPipe : IUsbPipe
        {
            bool asked;
            int reads;
            public void Write(byte[] data, int timeoutMs) { asked = true; }
            public byte[] Read(int maxLength, int timeoutMs)
            {
                if (!asked) return new byte[0];
                System.Threading.Thread.Sleep(5);
                return reads++ == 0 ? D4Session.BuildPacket(0, 0, new byte[4000], 1).Take(6).ToArray() : new byte[1];
            }
            public void Dispose() { }
        }

        [Fact]
        public static void TestUsbLangsamesPaketHaengtNicht()
        {
            var t = Fast;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Throws<D4Exception>(() => new D4Session(new SlowPipe(), t).Connect(), "ein Byte pro Lesen: Abbruch");
            Assert.True(watch.ElapsedMilliseconds < t.EnterMs + t.IdleMs + 2000, "nach Wartezeit und Grenze, nicht nach Minuten");
        }

        [Fact]
        public static void TestUsbJederFehlerSperrtDieSitzung()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                var st = Snmp.ParseOid("1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1.115.116.1.0.1");
                f.Handler = frame => throw new InvalidOperationException("Pipe kaputt");
                Assert.Throws<IOException>(() => b.GetValue(st), "fremde Ausnahme: als Störung gemeldet");
                f.Handler = frame => Encoding.ASCII.GetBytes("st:01:00;");
                Assert.Throws<NotSentException>(() => b.GetValue(st), "danach gesperrt, nichts mehr gesendet");
            }
        }

        [Fact]
        public static void TestWinUsbSnmpOhneGeraetenameSchliesst()
        {
            var f = FakeD4Printer.Et4800();
            f.Handler = frame => Encoding.ASCII.GetBytes("@EJL ID\r\nMFG:EPSON;\f");
            Assert.Throws<IOException>(() => new WinUsbSnmp(f, Fast), "ohne MDL kein Gerät");
            Assert.True(f.Disposed, "Leitung bei Fehler geschlossen");
        }

        [Fact]
        public static void TestGeraetenameAusDi()
        {
            Assert.Equal("EPSON ET-4800 Series", WinUsbSnmp.DeviceName(Encoding.ASCII.GetBytes("MDL:ET-4800 Series;")), "EPSON davor");
            Assert.Equal("EPSON L3250 Series", WinUsbSnmp.DeviceName(Encoding.ASCII.GetBytes("MDL:EPSON L3250 Series;")), "nicht doppelt");
            Assert.True(WinUsbSnmp.DeviceName(Encoding.ASCII.GetBytes("MFG:EPSON;")) == null, "ohne MDL: null");
        }

        [Fact]
        public static void TestWinUsbOhneWindowsKeineGeraete()
        {
            Xunit.Assert.SkipWhen(OperatingSystem.IsWindows(), "nur außerhalb von Windows");
            Assert.Equal(0, WinUsbPipe.FindEpson().Count, "keine Registrierung, keine Geräte");
        }
    }
}
