// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Tests der Wartungsablaeufe ohne Oberflaeche (MaintenanceService) am Simulator und am FakeSnmp:
// Probelauf als Freigabe, genau einmal, Backup vor dem Schreiben, Verlauf bei Erfolg, Fehler und unklarem Ausgang.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace InkReset.Tests
{
    public class MaintenanceServiceTests
    {
        sealed class Listener : IMaintenanceListener
        {
            public readonly List<MaintenanceRecord> Records = new List<MaintenanceRecord>();
            public void Recorded(MaintenanceRecord record) { Records.Add(record); }
        }

        // Simulator, der auf den temporaeren Reset nicht antwortet (Antwort verloren)
        sealed class SilentRwSimulator : SimulatedPrinter
        {
            internal override SnmpValue GetValue(uint[] oid, int retries)
            {
                if (oid.Length > 16 && oid[15] == 'r' && oid[16] == 'w') throw new IOException("Zeitüberschreitung");
                return base.GetValue(oid, retries);
            }
        }

        // Drucker, der auf Schreibbefehle nicht antwortet: ob das Byte ankam, ist unklar
        sealed class SilentWriteSnmp : FakeSnmp
        {
            internal override SnmpValue GetValue(uint[] oid, int retries)
            {
                byte[] cmd = oid.Skip(15).Select(x => (byte)x).ToArray();
                if (cmd.Length > 6 && Encoding.ASCII.GetString(cmd, 0, 2) == "||" && cmd[6] == 66) throw new IOException("Zeitüberschreitung");
                return base.GetValue(oid, retries);
            }
        }

        static MaintenanceService OnSimulator(SimulatedPrinter sim, Listener l)
        {
            sim.DelayMs = 0;
            var p = new EpsonPrinter(sim);
            p.Connect();
            string f = TempDirs.New();
            return new MaintenanceService(p, () => f, null, l);
        }

        static MaintenanceService OnFake(FakeSnmp fake, Listener l, out string folder)
        {
            foreach (var kv in new Dictionary<int, byte> { [47] = 1, [48] = 0xD0, [49] = 0x18, [50] = 0, [51] = 0, [52] = 58, [53] = 40, [54] = 104, [55] = 94, [252] = 0x2C, [253] = 0x01, [254] = 1, [255] = 104 })
                fake.Eeprom[kv.Key] = kv.Value;
            var p = new EpsonPrinter(fake) { Model = PrinterModel.Find("ET-4800"), Description = "EPSON ET-4800 Series" };
            string f = TempDirs.New();
            folder = f;
            return new MaintenanceService(p, () => f, null, l);
        }

        static readonly int[] Counters = { 48, 49, 50, 51, 252, 253 };

        // ---------------------------------------------------------------- Temporärer Reset

        [Fact]
        public static void TestTemporaererResetNurNachProbelaufUndGenauEinmal()
        {
            var l = new Listener();
            var m = OnSimulator(new SimulatedPrinter(), l);
            var st = m.Printer.ReadStatus();
            Assert.Throws<WriteRefusedException>(() => m.TempReset(st, true), "ohne Probelauf wird nichts gesendet");
            Assert.True(!m.TempResetSent && l.Records.Count == 0, "abgelehnt: nicht gesendet, kein Verlauf");

            m.TempResetDryRun(st);
            Assert.True(m.TempResetCleared(st), "Probelauf gibt frei");
            Assert.True(!m.TempResetCleared(new PrinterStatus { Valid = true, SerialRaw = "ANDERES" }), "Freigabe gilt nur für diese Seriennummer");
            var outcome = m.TempReset(st, true);
            Assert.True(m.TempResetSent && !m.TempResetCleared(st), "Freigabe verbraucht");
            Assert.True(outcome.After != null && !WriteGuard.TempResetNeeded(outcome.After), "danach meldet der Drucker kein volles Kissen");
            Assert.Equal(1, l.Records.Count, "ein Verlaufseintrag");
            var r = l.Records[0];
            Assert.True(r.Action == MaintenanceAction.TempReset && r.Result == MaintenanceResult.Confirmed, "temporärer Reset bestätigt");
            Assert.Equal(SimulatedPrinter.SerialNumber, r.Serial, "Seriennummer im Verlauf");
            Assert.True(!string.IsNullOrEmpty(r.Before) && !string.IsNullOrEmpty(r.After) && r.Answer.Contains("rw:01:OK"), "Zustand vorher, nachher und Antwort");

            Assert.Throws<WriteRefusedException>(() => m.TempResetDryRun(st), "zweiter Versuch erst nach Neu verbinden");
            Assert.Throws<WriteRefusedException>(() => m.TempReset(st, true), "auch nicht ohne Probelauf");
            Assert.Equal(1, l.Records.Count, "Ablehnung steht nicht im Verlauf");
        }

        [Fact]
        public static void TestTemporaererResetOhneAntwortIstUnklar()
        {
            var l = new Listener();
            var m = OnSimulator(new SilentRwSimulator(), l);
            var st = m.Printer.ReadStatus();
            m.TempResetDryRun(st);
            Assert.Throws<TempResetUnclearException>(() => m.TempReset(st, false), "keine Antwort: unklar");
            Assert.True(m.TempResetSent, "nicht direkt erneut senden");
            Assert.Equal(1, l.Records.Count, "unklarer Ausgang steht im Verlauf");
            Assert.True(l.Records[0].Result == MaintenanceResult.Unclear, "Ergebnis unklar");
            Assert.Equal(Lang.T("(keine Antwort)", "(no reply)"), l.Records[0].Answer, "Antwort");
        }

        [Fact]
        public static void TestTemporaererResetNichtBeiLeeremKissen()
        {
            var m = OnSimulator(new SimulatedPrinter(), new Listener());
            var st = m.Printer.ReadStatus();
            m.Printer.TempReset(SimulatedPrinter.SerialNumber);   // Kissen jetzt „nicht voll“
            Assert.Throws<WriteRefusedException>(() => m.TempResetDryRun(m.Printer.ReadStatus()), "ohne volles Kissen kein Probelauf");
            m.TempResetDryRun(st);   // alter Stand zeigt noch „voll“
            Assert.Throws<WriteRefusedException>(() => m.TempReset(st, false), "vor dem Senden neu gelesen: nichts gesendet");
        }

        // ---------------------------------------------------------------- Dauerhafter Reset

        [Fact]
        public static void TestDauerhafterResetMitFreigabeBackupUndVerlauf()
        {
            var l = new Listener();
            var fake = new FakeSnmp();
            var m = OnFake(fake, l, out string folder);
            Assert.Throws<WriteRefusedException>(() => m.Write(WriteKind.FullReset, true), "ohne Probelauf nichts");
            Assert.True(fake.Writes == 0 && l.Records.Count == 0, "nichts gesendet, kein Verlauf");

            var c = m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            Assert.True(fake.Writes == 0, "Probelauf schreibt nicht");
            Assert.True(m.Clearance == c && m.Cleared(WriteKind.FullReset) && !m.Cleared(WriteKind.Restore, null), "Freigabe nur für den dauerhaften Reset");
            Assert.True(MaintenanceService.PlanText(c).Contains("48"), "Plan nennt die Adressen");

            string backup = m.Write(WriteKind.FullReset, true);
            Assert.True(File.Exists(backup) && Path.GetDirectoryName(backup) == folder, "Backup im Datenordner");
            Assert.True(Counters.All(a => fake.Eeprom[a] == 0) && fake.Eeprom[47] == 1 && fake.Eeprom[254] == 1, "Zähler genullt, Kennbytes unverändert");
            Assert.True(fake.Eeprom[52] == 0 && fake.Eeprom[53] == 0 && fake.Eeprom[54] == 94 && fake.Eeprom[255] == 94, "52/53 auf 0, Grenzen auf 94 (ADR-022)");
            Assert.True(m.Clearance == null && !m.Cleared(WriteKind.FullReset), "Freigabe verbraucht");
            Assert.Equal(1, l.Records.Count, "ein Verlaufseintrag");
            var r = l.Records[0];
            Assert.True(r.Action == MaintenanceAction.FullReset && r.Result == MaintenanceResult.Done, "dauerhafter Reset erledigt");
            Assert.True(r.Details.Contains(Path.GetFileName(backup)) && r.Details.Contains(c.Id), "Details nennen Backup und Freigabe");
            Assert.True(r.Answer.Split('\n').Length == c.Plan.Count, "eine Antwort je Byte");

            int writes = fake.Writes;
            Assert.Throws<WriteRefusedException>(() => m.Write(WriteKind.FullReset, true), "zweites Mal nur mit neuem Probelauf");
            Assert.Equal(writes, fake.Writes, "nichts mehr gesendet");
        }

        [Fact]
        public static void TestProbelaufOhneAenderungGibtKeineFreigabe()
        {
            var fake = new FakeSnmp();
            var m = OnFake(fake, new Listener(), out _);
            foreach (var kv in m.FullResetTargets()) fake.Eeprom[kv.Key] = kv.Value;
            var c = m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            Assert.True(c.Plan.Count == 0 && m.Clearance == null, "nichts zu tun, keine Freigabe");
        }

        [Fact]
        public static void TestGesperrterSpeicherGibtKeineFreigabe()
        {
            var m = OnSimulator(new SimulatedPrinter { Locked = true }, new Listener());
            Assert.Throws<IOException>(() => m.DryRun(WriteKind.FullReset, m.FullResetTargets()), "gesperrte Firmware: Probelauf scheitert");
            Assert.True(m.Clearance == null, "keine Freigabe");
        }

        [Fact]
        public static void TestNeuerProbelaufVerwirftAlteFreigabe()
        {
            var fake = new FakeSnmp();
            var m = OnFake(fake, new Listener(), out _);
            m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            fake.Firmware = "XX00X0";
            Assert.Throws<WriteRefusedException>(() => m.DryRun(WriteKind.FullReset, m.FullResetTargets()), "andere Firmware");
            Assert.True(m.Clearance == null, "die alte Freigabe gilt nicht mehr");
        }

        [Fact]
        public static void TestAbgelehntesByteIstFehlgeschlagen()
        {
            var l = new Listener();
            var fake = new FakeSnmp { IgnoreWrites = true };
            var m = OnFake(fake, l, out string folder);
            m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            var ex = Record.Exception(() => m.Write(WriteKind.FullReset, true));
            Assert.True(ex is IOException && !(ex is WriteUnclearException), "Drucker hat nicht übernommen: fehlgeschlagen, nicht unklar");
            Assert.True(ex.Message.Contains("inkreset-backup-"), "Meldung nennt das Backup");
            Assert.Equal(1, fake.Writes, "Abbruch nach dem ersten Byte");
            Assert.True(Directory.GetFiles(folder, "inkreset-backup-*").Length == 1, "Backup liegt vorher bereit");
            Assert.True(l.Records.Count == 1 && l.Records[0].Result == MaintenanceResult.Failed, "fehlgeschlagen im Verlauf");
            Assert.True(m.Clearance == null, "Freigabe auch bei Fehler verbraucht");
        }

        [Fact]
        public static void TestSchreibenOhneAntwortIstUnklar()
        {
            var l = new Listener();
            var m = OnFake(new SilentWriteSnmp(), l, out _);
            m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            Assert.Throws<WriteUnclearException>(() => m.Write(WriteKind.FullReset, false), "keine Antwort: unklar");
            Assert.True(l.Records.Count == 1 && l.Records[0].Result == MaintenanceResult.Unclear, "unklar im Verlauf");
        }

        // ---------------------------------------------------------------- Wiederherstellen

        [Fact]
        public static void TestWiederherstellenNurMitPassenderDateiUndFreigabe()
        {
            var l = new Listener();
            var fake = new FakeSnmp();
            var m = OnFake(fake, l, out string folder);
            m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            string backup = m.Write(WriteKind.FullReset, false);

            Assert.Throws<BackupMismatchException>(() => m.LoadRestore(backup, "ANDERES"), "anderes Gerät");
            var source = m.LoadRestore(backup, "TEST000001");
            Assert.True(source.Values[48] == 0xD0 && source.Values[253] == 0x01, "Werte von vorher");

            string other = Path.Combine(folder, "anders.txt");
            File.WriteAllText(other, File.ReadAllText(backup).Replace("48=208", "48=1"));
            var otherSource = m.LoadRestore(other, "TEST000001");

            m.DryRun(WriteKind.Restore, otherSource.Values, otherSource);
            Assert.True(m.ClearedForOtherFile(source.Hash) && !m.Cleared(WriteKind.Restore, source.Hash), "Freigabe gehört zur anderen Datei");
            Assert.Throws<WriteRefusedException>(() => m.Write(WriteKind.Restore, false, source), "andere Datei: nichts");
            Assert.True(m.Clearance != null, "Ablehnung ohne passende Freigabe verbraucht sie nicht");

            m.DryRun(WriteKind.Restore, source.Values, source);
            m.Write(WriteKind.Restore, false, source);
            Assert.True(fake.Eeprom[48] == 0xD0 && fake.Eeprom[252] == 0x2C, "alter Stand zurück");
            var r = l.Records.Last();
            Assert.True(r.Action == MaintenanceAction.Restore && r.Result == MaintenanceResult.Done && r.Details.Contains(source.Name), "Wiederherstellen erledigt");
        }

        [Fact]
        public static void TestFremdesModellImBackupWirdAbgelehnt()
        {
            var m = OnFake(new FakeSnmp(), new Listener(), out string folder);
            string file = Path.Combine(folder, "fremd.txt");
            File.WriteAllText(file, "# Modell: ET-2720\n# Seriennummer: TEST000001\n48=0\n");
            Assert.Throws<BackupMismatchException>(() => m.LoadRestore(file, "TEST000001"), "anderes Modell");
            File.WriteAllText(file, "# Modell: ET-4800\n# Seriennummer: TEST000001\n47=0\n");
            Assert.Throws<FormatException>(() => m.LoadRestore(file, "TEST000001"), "Kennbyte in der Datei");
        }

        [Fact]
        public static void TestWiederherstellenSchreibtNurDieWerteAusDemBackup()
        {
            var m = OnFake(new FakeSnmp(), new Listener(), out string folder);
            m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            var source = m.LoadRestore(m.Write(WriteKind.FullReset, false), "TEST000001");
            var other = source.Values.ToDictionary(kv => kv.Key, kv => kv.Value);
            other[48] = 1;
            Assert.Throws<ArgumentException>(() => m.DryRun(WriteKind.Restore, other, source), "andere Zielwerte als im Backup");
            Assert.True(m.Clearance == null, "keine Freigabe");
            Assert.True(typeof(RestoreSource).GetConstructors().Length == 0, "RestoreSource entsteht nur in LoadRestore");
        }

        // ADR-022: the backup before a permanent reset holds the extra bytes, so a restore brings 52-55/255 back
        [Fact]
        public static void TestBackupNimmtDieZusatzbytesZurueck()
        {
            var fake = new FakeSnmp();
            var m = OnFake(fake, new Listener(), out _);
            m.DryRun(WriteKind.FullReset, m.FullResetTargets());
            string before = m.Write(WriteKind.FullReset, false);
            string text = File.ReadAllText(before);
            Assert.True(text.Contains("52=58") && text.Contains("54=104") && text.Contains("255=104"), "Backup enthält die Zusatzbytes");

            var source = m.LoadRestore(before, "TEST000001");
            m.DryRun(WriteKind.Restore, source.Values, source);
            m.Write(WriteKind.Restore, false, source);
            Assert.True(fake.Eeprom[52] == 58 && fake.Eeprom[53] == 40 && fake.Eeprom[54] == 104 && fake.Eeprom[255] == 104 && fake.Eeprom[48] == 0xD0, "alter Stand zurück");
            Assert.True(fake.Eeprom[47] == 1 && fake.Eeprom[254] == 1, "Kennbytes unverändert");
        }

        [Fact]
        public static void TestEepromDumpLiestNurUndZeigtLuecken()
        {
            var read = new List<int>();
            string text = EepromDump.ToText(a =>
            {
                read.Add(a);
                if (a == 20) throw new IOException("NA");
                if (a == 60) throw new NotSentException("gesperrt");
                return (byte)a;
            }, 0, 63);
            Assert.True(text.Contains("0030: 30 31") && text.Contains("   48:  48  49"), "hex und dezimal");
            Assert.True(text.Contains(" --") && text.Contains("1 address(es) not readable"), "nicht lesbare Adresse");
            Assert.True(text.Contains("Stopped at address 60") && read.Max() == 60, "nach gesperrter Leitung nichts mehr");
        }

        [Fact]
        public static void TestEepromDumpAbseitsDerZeilengrenzeUndUngueltigeBereiche()
        {
            var read = new List<int>();
            string text = EepromDump.ToText(a => { read.Add(a); return (byte)a; }, 5, 20);
            Assert.True(read.Min() == 5 && read.Max() == 20 && read.Count == 16, "genau 5 bis 20 gelesen");
            var rows = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            Assert.True(rows.Contains("0000:" + new string(' ', 15) + " 05 06 07 08 09 0A 0B 0C 0D 0E 0F"), "Lücke vor 5");
            Assert.True(rows.Contains("0010: 10 11 12 13 14" + new string(' ', 33)), "Lücke nach 20");
            Assert.True(EepromDump.ToText(a => throw new TimeoutException("zu langsam"), 0, 3).Contains("Stopped at address 0: TimeoutException"), "andere Fehler beenden den Dump");
            Assert.Throws<ArgumentOutOfRangeException>(() => EepromDump.ToText(a => 0, 5, 4), "von > bis");
            Assert.Throws<ArgumentOutOfRangeException>(() => EepromDump.ToText(a => 0, 0, 0x10000), "über 0xFFFF");
            Assert.Throws<ArgumentOutOfRangeException>(() => EepromDump.ToText(a => 0, -1, 3), "negativ");
        }

        // Backups from before ADR-022 hold only the six counter bytes: refused as incomplete
        [Fact]
        public static void TestAltesBackupMitSechsBytesWirdAbgelehnt()
        {
            var m = OnFake(new FakeSnmp(), new Listener(), out string folder);
            string file = Path.Combine(folder, "alt.txt");
            File.WriteAllText(file, "# Modell: ET-4800\n# Seriennummer: TEST000001\n48=131\n49=20\n50=0\n51=0\n252=0\n253=0\n");
            Assert.Throws<FormatException>(() => m.LoadRestore(file, "TEST000001"), "sechs Bytes: unvollständig");
        }

        [Fact]
        public static void TestUnvollstaendigesBackupWirdAbgelehnt()
        {
            var m = OnFake(new FakeSnmp(), new Listener(), out string folder);
            string file = Path.Combine(folder, "teil.txt");
            File.WriteAllText(file, "# Modell: ET-4800\n# Seriennummer: TEST000001\n48=0\n");
            Assert.Throws<FormatException>(() => m.LoadRestore(file, "TEST000001"), "nur ein Byte: nicht verwendet");
        }
    }
}
