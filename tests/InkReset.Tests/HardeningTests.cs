// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Tests der Haertung gegen einen kaputten Drucker (ADR-020): feste Schreibadressen, Pflicht-Probelauf mit
// Freigabe, Pruefungen vor dem ersten Byte, zurueckgelesenes Backup, Sperre gegen eine zweite Instanz, strenge USB-Leitung.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Xunit;

namespace InkReset.Tests
{
    public class HardeningTests
    {
        static readonly int[] Counters = { 48, 49, 50, 51, 252, 253 };

        static EpsonPrinter OnFake(FakeSnmp f)
        {
            return new EpsonPrinter(f) { Model = PrinterModel.Find("ET-4800"), Description = "EPSON ET-4800 Series" };
        }

        // Ein ET-4800 wie am 12.12.2026 gelesen: Haupt 100,1 %, Randlos 0 %, Drittes 23,1 %, Kennbytes 01
        static FakeSnmp Et4800()
        {
            var f = new FakeSnmp();
            foreach (var kv in new Dictionary<int, byte> { [47] = 1, [48] = 0xD0, [49] = 0x18, [50] = 0, [51] = 0, [52] = 58, [53] = 40, [54] = 104, [55] = 94, [252] = 0x2C, [253] = 0x01, [254] = 1, [255] = 104 })
                f.Eeprom[kv.Key] = kv.Value;
            return f;
        }

        static Dictionary<int, byte> Zero() { return PrinterModel.Find("ET-4800").ResetValues.ToDictionary(kv => kv.Key, kv => kv.Value); }

        static PrinterModel CopyOfEt4800()
        {
            var m = PrinterModel.Find("ET-4800");
            return new PrinterModel
            {
                Name = m.Name, Tested = true, ReadKey = m.ReadKey, WriteKey = m.WriteKey, Counters = m.Counters, ResetValues = m.ResetValues,
                WritableAddresses = m.WritableAddresses, Signature = m.Signature, TestedFirmware = m.TestedFirmware,
            };
        }

        // ---------------------------------------------------------------- Modellwerte und Schreibsperre

        [Fact]
        public static void TestEt4800SchreibtNurDieGemessenenBytes()
        {
            var m = PrinterModel.Find("ET-4800");
            Assert.True(m.Tested && m.Problem() == null, "Modellwerte stimmig");
            // ADR-022: exactly the bytes that kept the counter at 0 through a power cycle on the real printer
            var expected = new Dictionary<int, byte> { [48] = 0, [49] = 0, [50] = 0, [51] = 0, [52] = 0, [53] = 0, [54] = 94, [55] = 94, [252] = 0, [253] = 0, [255] = 94 };
            Assert.True(m.ResetValues.Count == expected.Count && m.ResetValues.All(kv => expected.TryGetValue(kv.Key, out byte v) && v == kv.Value), "Reset-Werte wie gemessen");
            foreach (int a in new[] { 47, 254 }) Assert.True(!m.CanWriteTo(a), "Kennbyte " + a + " bleibt unangetastet");
            Assert.True(m.CanWriteTo(28) && m.ResetValues.All(kv => kv.Key != 28), "28 nur für Backups aus der Eingrenzung");
            Assert.True(PrinterModel.Known.All(k => k.Problem() == null), "jedes getestete Modell stimmig");
        }

        [Fact]
        public static void TestProblemErkenntFehlerhafteModellwerte()
        {
            var m = CopyOfEt4800();
            m.ResetValues = new List<KeyValuePair<int, byte>> { new KeyValuePair<int, byte>(47, 0) };
            Assert.True(m.Problem() != null, "Reset-Wert außerhalb der schreibbaren Adressen");
            m = CopyOfEt4800(); m.WriteKey = "Mariÿbaya";
            Assert.True(m.Problem() != null, "Schlüssel mit 0xFF liefe über");
            m = CopyOfEt4800(); m.Signature = new Dictionary<int, byte[]> { [48] = new byte[] { 0 } };
            Assert.True(m.Problem() != null, "Kennbyte darf nicht schreibbar sein");
            m = CopyOfEt4800(); m.WritableAddresses = new[] { 48, 70000 };
            Assert.True(m.Problem() != null, "Adresse über 0xFFFF");
        }

        [Fact]
        public static void TestFremdeAdresseWirdNieGesendet()
        {
            var f = Et4800();
            var p = OnFake(f);
            foreach (int a in new[] { 47, 254, 0, 100, 256, -1, 0x10030 })
                Assert.Throws<WriteRefusedException>(() => p.WriteByte(a, 0), "Adresse " + a + " abgelehnt");
            Assert.Equal(0, f.Writes, "kein Schreibbefehl an den Drucker");
            Assert.Equal((byte)1, f.Eeprom[47], "Kennbyte unverändert");
        }

        [Fact]
        public static void TestUngetestetesModellSchreibtNie()
        {
            var f = Et4800();
            var p = OnFake(f);
            p.Model = ModelCatalog.Find("ET-4800");   // dieselben Adressen, aber aus der Community-Liste
            Assert.True(p.Model != null && !p.Model.Tested, "Eintrag aus der Liste");
            Assert.Throws<WriteRefusedException>(() => p.WriteByte(48, 0), "nie schreiben");
            Assert.Throws<WriteRefusedException>(() => WriteGuard.DryRun(p, WriteKind.FullReset, Zero()), "kein Probelauf für ungetestete Modelle");
            Assert.Equal(0, f.Writes, "nichts gesendet");
        }

        [Fact]
        public static void TestVerbindenNimmtUngetestetesModellAusDerListe()
        {
            var f = new FakeSnmp();
            var p = new EpsonPrinter(f);
            Assert.True(p.Model == null, "vorher nichts");
            p.Description = "EPSON ET-2720 Series";
            p.Model = PrinterModel.Find(p.Description) ?? ModelCatalog.Find(p.Description);
            Assert.True(p.Model != null && !p.Model.Tested && p.Model.Name == "ET-2720", "aus der Liste, ungetestet");
        }

        [Fact]
        public static void TestSchreibenOhneWiederholungUndMitPassenderAntwort()
        {
            var f = Et4800();
            OnFake(f).WriteByte(48, 7);
            Assert.Equal(0, f.WriteRetries, "Schreibbefehl ohne automatisches Wiederholen");
            var g = Et4800();
            g.WriteAnswer = "rw:01:OK;";   // eine fremde OK-Antwort bestätigt kein Schreiben
            Assert.Throws<WriteNotAppliedException>(() => OnFake(g).WriteByte(48, 7), "Antwort muss zum Schreibbefehl gehören");
        }

        // ---------------------------------------------------------------- Pflicht-Probelauf und Freigabe

        [Fact]
        public static void TestProbelaufGibtFreigabeUndSchreibtNichts()
        {
            var f = Et4800();
            var p = OnFake(f);
            var c = WriteGuard.DryRun(p, WriteKind.FullReset, Zero());
            Assert.Equal(0, f.Writes, "Probelauf sendet keinen Schreibbefehl");
            Assert.True(c.Plan.Select(w => w.Item1).SequenceEqual(new[] { 48, 49, 52, 53, 54, 252, 253, 255 }), "nur was sich ändert (50/51 und 55 stimmen schon)");
            Assert.Equal(12, c.Current.Count, "alle schreibbaren Adressen gelesen");
            Assert.Equal((byte)1, c.SignatureValues[47], "Kennbyte festgehalten");
            Assert.Equal("XD13Q2", c.Firmware, "Firmware festgehalten");
            Assert.True(c.Matches(p, WriteKind.FullReset, null, DateTime.UtcNow), "passt zu dieser Verbindung");
            Assert.True(!c.Matches(p, WriteKind.Restore, null, DateTime.UtcNow), "nicht für eine andere Aktion");

            WriteGuard.Redeem(p, c, WriteKind.FullReset, null, DateTime.UtcNow);
            foreach (var w in c.Plan) p.WriteByte(w.Item1, w.Item2);
            Assert.True(Counters.All(a => f.Eeprom[a] == 0), "Zähler auf null");
            Assert.True(f.Eeprom[47] == 1 && f.Eeprom[254] == 1, "Kennbytes unverändert");
        }

        [Fact]
        public static void TestOhneGueltigeFreigabeWirdNichtsGeschrieben()
        {
            var f = Et4800();
            var p = OnFake(f);
            DateTime now = DateTime.UtcNow;
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(p, null, WriteKind.FullReset, null, now), "ohne Probelauf");

            var c = WriteGuard.DryRun(p, WriteKind.FullReset, Zero());
            now = DateTime.UtcNow;
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(p, c, WriteKind.Restore, null, now), "andere Aktion");
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(p, c, WriteKind.FullReset, null, now.AddMinutes(6)), "älter als 5 Minuten");
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(OnFake(Et4800()), c, WriteKind.FullReset, null, now), "andere Verbindung");
            WriteGuard.Redeem(p, c, WriteKind.FullReset, null, now);
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(p, c, WriteKind.FullReset, null, now), "genau einmal");
            Assert.Equal(0, f.Writes, "nichts gesendet");
        }

        [Fact]
        public static void TestAenderungNachDemProbelaufVerhindertSchreiben()
        {
            var f = Et4800();
            var p = OnFake(f);
            var c = WriteGuard.DryRun(p, WriteKind.FullReset, Zero());
            f.Eeprom[48] = 0xD1;   // der Drucker hat inzwischen gereinigt
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(p, c, WriteKind.FullReset, null, DateTime.UtcNow), "Zähler geändert");
            Assert.True(c.Used, "Freigabe danach verbraucht");

            var g = Et4800();
            var q = OnFake(g);
            c = WriteGuard.DryRun(q, WriteKind.FullReset, Zero());
            g.Serial = "ANDERES0001";
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(q, c, WriteKind.FullReset, null, DateTime.UtcNow), "andere Seriennummer");

            var h = Et4800();
            var r = OnFake(h);
            c = WriteGuard.DryRun(r, WriteKind.FullReset, Zero());
            h.Firmware = "XD14A1";
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(r, c, WriteKind.FullReset, null, DateTime.UtcNow), "andere Firmware");
            Assert.Equal(0, f.Writes + g.Writes + h.Writes, "nirgends gesendet");
        }

        [Fact]
        public static void TestProbelaufLehntUnbekannteFirmwareKennbyteUndUnplausibleWerteAb()
        {
            var f = Et4800(); f.Firmware = "XD99Z9";
            Assert.Throws<WriteRefusedException>(() => WriteGuard.DryRun(OnFake(f), WriteKind.FullReset, Zero()), "ungetestete Firmware");
            var g = Et4800(); g.Eeprom[47] = 5;
            Assert.Throws<WriteRefusedException>(() => WriteGuard.DryRun(OnFake(g), WriteKind.FullReset, Zero()), "Kennbyte passt nicht");
            var h = Et4800(); h.Eeprom[48] = 0xFF; h.Eeprom[49] = 0xFF;   // 1032 %
            Assert.Throws<WriteRefusedException>(() => WriteGuard.DryRun(OnFake(h), WriteKind.FullReset, Zero()), "unplausibler Zähler jetzt");
            var i = Et4800();
            Assert.Throws<WriteRefusedException>(() => WriteGuard.DryRun(OnFake(i), WriteKind.Restore, new Dictionary<int, byte> { [49] = 0xFF }), "unplausibler Zähler danach");
            Assert.Throws<WriteRefusedException>(() => WriteGuard.DryRun(OnFake(i), WriteKind.Restore, new Dictionary<int, byte> { [47] = 0 }), "nicht schreibbare Adresse im Ziel");
            var j = Et4800(); j.Locked = true;
            Assert.Throws<IOException>(() => WriteGuard.DryRun(OnFake(j), WriteKind.FullReset, Zero()), "gesperrter Speicher");
            Assert.Equal(0, f.Writes + g.Writes + h.Writes + i.Writes + j.Writes, "nirgends gesendet");
        }

        [Fact]
        public static void TestWiederherstellenNurMitDerselbenDatei()
        {
            string dir = TempDirs.New();
            var f = Et4800();
            var p = OnFake(f);
            string file = Path.Combine(dir, "b.txt");
            File.WriteAllText(file, "# Modell: ET-4800\n48=1\n49=0\n");
            var c = WriteGuard.DryRun(p, WriteKind.Restore, new Dictionary<int, byte> { [48] = 1, [49] = 0 }, file);
            string hash = WriteGuard.FileHash(file);
            Assert.Throws<WriteRefusedException>(() => WriteGuard.Redeem(p, c, WriteKind.Restore, "anders", DateTime.UtcNow), "andere Datei");
            Assert.True(!c.Matches(p, WriteKind.Restore, "anders", DateTime.UtcNow), "Freigabe passt nur zur Datei aus dem Probelauf");
            WriteGuard.Redeem(p, c, WriteKind.Restore, hash, DateTime.UtcNow);
            Directory.Delete(dir, true);
        }

        // ---------------------------------------------------------------- Backup, temporaerer Reset, zweite Instanz

        [Fact]
        public static void TestBackupWirdZurueckgelesen()
        {
            string dir = TempDirs.New();
            var p = OnFake(Et4800());
            var values = new Dictionary<int, byte> { [48] = 0xD0, [49] = 0x18, [50] = 0, [51] = 0, [252] = 0x2C, [253] = 1 };
            string file = VerifiedBackup.Save(dir, p, "TEST000001", values, "Test");
            var back = Backup.Load(file, p.Model.BackupAddresses());
            Assert.True(values.All(kv => back.Values[kv.Key] == kv.Value), "Werte gleich");
            Assert.Throws<WriteRefusedException>(() => VerifiedBackup.Save(dir, p, "TEST000001", new Dictionary<int, byte> { [47] = 1 }, "Test"), "Backup mit Kennbyte lässt sich nicht zurücklesen");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestBackupsInDerselbenMillisekundeUeberschreibenNichts()
        {
            string dir = TempDirs.New();
            var p = OnFake(Et4800());
            var files = new List<string>();
            for (int i = 0; i < 20; i++)
                files.Add(Backup.Save(dir, p, "TEST000001", new Dictionary<int, byte> { [48] = (byte)i }, "Test"));
            Assert.True(files.Distinct().Count() == 20, "jedes Backup eine eigene Datei");
            Assert.True(files.Select((f, i) => Backup.Load(f, p.Model.BackupAddresses()).Values[48] == i).All(ok => ok), "keines überschrieben");
            Directory.Delete(dir, true);
        }

        [Fact]
        public static void TestTemporaererResetNurBeiVollemKissen()
        {
            var sim = new SimulatedPrinter { DelayMs = 0 };
            var p = new EpsonPrinter(sim);
            p.Connect();
            Assert.True(WriteGuard.TempResetNeeded(p.ReadStatus()), "Kissen voll: Reset möglich");
            p.TempReset(SimulatedPrinter.SerialNumber);
            Assert.True(!WriteGuard.TempResetNeeded(p.ReadStatus()), "danach nicht voll: kein zweiter Reset, auch nach Neu verbinden");
            Assert.True(!WriteGuard.TempResetNeeded(null), "ohne Status nie");
        }

        [Fact]
        public static void TestNurEineInstanzSchreibt()
        {
            string name = "Local\\InkReset-Test-" + Guid.NewGuid().ToString("N");
            WriteLock first = null, second = null;
            var holding = new ManualResetEventSlim();
            var release = new ManualResetEventSlim();
            var t = new Thread(() => { first = WriteLock.TryEnter(name); holding.Set(); release.Wait(); first.Dispose(); });
            t.Start();
            holding.Wait(TestContext.Current.CancellationToken);
            var u = new Thread(() => { second = WriteLock.TryEnter(name); });
            u.Start(); u.Join();
            Assert.True(first != null && second == null, "zweite Instanz bekommt die Sperre nicht");
            release.Set(); t.Join();
            WriteLock third = null;
            var v = new Thread(() => { third = WriteLock.TryEnter(name); if (third != null) third.Dispose(); });
            v.Start(); v.Join();
            Assert.True(third != null, "nach dem Freigeben wieder frei");
        }

        // ---------------------------------------------------------------- Strenge USB-Leitung

        static D4Timeouts Fast { get { return D4Timeouts.Scale(0.01); } }

        static readonly uint[] Read48 = new EpsonPrinter("127.0.0.1") { Model = PrinterModel.Find("ET-4800") }.ReadOid(48);

        [Fact]
        public static void TestUsbAlteAntwortSperrtDieVerbindung()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                Assert.True(b.GetValue(Read48, 0) != null && b.BrokenReason == null, "erst in Ordnung");
                f.Inject(D4Session.CtrlSocket, Encoding.ASCII.GetBytes("||:42:OK;\f"));   // verspätete Antwort ohne Anfrage
                Assert.Throws<IOException>(() => b.GetValue(Read48, 0), "fremde Antwort wird nicht als Antwort genommen");
                Assert.True(b.BrokenReason != null, "Verbindung gesperrt");
                Assert.Throws<NotSentException>(() => b.GetValue(Read48, 0), "danach wird nichts mehr gesendet");
            }
        }

        [Fact]
        public static void TestUsbSteuerpaketeVorDerAnfrageSindHarmlos()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                f.Inject(0, new byte[] { 0x83, 0x00, 0x02, 0x02 });   // ein spätes Credit-Paket auf Kanal 0
                Assert.True(b.GetValue(Read48, 0) != null && b.BrokenReason == null, "Kanal 0 stört nicht");
            }
        }

        [Fact]
        public static void TestUsbAbgeschnittenesPaketSperrtDieVerbindung()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                f.InjectRaw(new byte[] { 0x02, 0x02, 0x00 });   // halber Kopf
                Assert.Throws<IOException>(() => b.GetValue(Read48, 0), "abgeschnittenes Paket");
                Assert.Throws<NotSentException>(() => b.GetValue(Read48, 0), "danach gesperrt");
            }
        }

        [Fact]
        public static void TestUsbOhneAntwortSperrtDieVerbindung()
        {
            var f = FakeD4Printer.Et4800();
            using (var b = new WinUsbSnmp(f, Fast))
            {
                var inner = f.Handler;
                f.Handler = frame => null;
                Assert.Throws<IOException>(() => b.GetValue(Read48, 0), "keine Antwort");
                f.Handler = inner;
                Assert.Throws<NotSentException>(() => b.GetValue(Read48, 0), "auch wenn der Drucker wieder antwortet: erst neu verbinden");
                Assert.True(((ITransportHealth)b).BrokenReason != null, "Grund bekannt");
            }
        }

        [Fact]
        public static void TestUsbMehrereDruckerWirdKeinerGenommen()
        {
            var f1 = FakeD4Printer.Et4800();
            var f2 = FakeD4Printer.Et4800();
            var list = new List<WinUsbSnmp> { new WinUsbSnmp(f1, Fast), new WinUsbSnmp(f2, Fast) };
            Assert.Throws<IOException>(() => WinUsbSnmp.Single(list), "zwei Drucker: keiner");
            Assert.True(f1.Disposed && f2.Disposed, "beide geschlossen");
            var f3 = FakeD4Printer.Et4800();
            var one = new WinUsbSnmp(f3, Fast);
            Assert.True(WinUsbSnmp.Single(new List<WinUsbSnmp> { one }) == one, "einer: der");
            one.Dispose();
        }
    }
}
