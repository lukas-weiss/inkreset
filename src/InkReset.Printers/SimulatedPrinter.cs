// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: „Doppelgänger ET-4800“, ein nachgebauter ET-4800 im Speicher, fuer Screenshots, UX-Reviews und Tests ohne
// echten Drucker. Nur mit --fake-printer erreichbar. Er spricht dasselbe Protokoll wie der echte Drucker (Statusblock,
// EEPROM lesen und schreiben, rw), schickt aber nichts ins Netz. Seriennummer und Adresse sind erfunden.
// Nach aussen nennt er sich nirgends Epson: Das Modell (Adressen, Schluessel) kommt direkt aus PrinterModel.Known,
// die Geraetetexte sind ASCII wie bei echten Druckern.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace InkReset.Printers
{
    public class SimulatedPrinter : Snmp
    {
        public const string Host = "simulator";
        public const string Description = "Doppelgänger ET-4800";
        const string AsciiName = "Doppelgaenger ET-4800";
        public const string SerialNumber = "SIM0000001";
        public const string Firmware = "XD13Q2";

        readonly object gate = new object();
        readonly Dictionary<int, byte> eeprom = new Dictionary<int, byte>();
        readonly int[] boxState = { 2, 0 };   // Kissen 1 voll, Kissen 2 nicht voll
        readonly int[] boxResets = { 0, 0 };

        // true: wie neuere Firmware ueber WLAN, Speicherbefehle werden mit „NA“ abgelehnt
        public bool Locked;
        public int DelayMs = 150;   // wirkt wie ein Netzwerk, damit Ladezustaende sichtbar werden

        public SimulatedPrinter()
        {
            var model = Et4800;
            SetPercent(model.Counters[0], 100.4);
            SetPercent(model.Counters[1], 61.2);
            SetPercent(model.Counters[2], 12.5);
            eeprom[47] = 1; eeprom[254] = 1;   // Merker, wie am echten ET-4800 gelesen (keine Zaehler-Bytes)
            foreach (var kv in model.ResetValues) if (!eeprom.ContainsKey(kv.Key)) eeprom[kv.Key] = (byte)(kv.Value + 7);
        }

        public override string Target { get { return Lang.T("Simulator (kein echter Drucker)", "Simulator (no real printer)"); } }
        public override string TargetLabel { get { return Lang.T("Anschluss", "Connection"); } }
        public override string FixedDescription { get { return Description; } }
        // Festes Modell: der Simulator ist ein ET-4800, obwohl er sich nicht so nennt
        public PrinterModel Model { get { return Et4800; } }

        static PrinterModel Et4800 { get { return PrinterModel.Known.Single(m => m.Name == "ET-4800"); } }

        void SetPercent(WasteCounter c, double percent)
        {
            long raw = (long)Math.Round(percent * c.Divider);
            foreach (int a in c.Addresses) { eeprom[a] = (byte)(raw & 0xFF); raw >>= 8; }
        }

        internal override SnmpValue GetValue(uint[] oid, int retries)
        {
            if (DelayMs > 0) System.Threading.Thread.Sleep(DelayMs);
            lock (gate)
            {
                string dotted = string.Join(".", oid);
                switch (dotted)
                {
                    case "1.3.6.1.2.1.25.3.2.1.3.1": return Text(AsciiName);
                    case "1.3.6.1.2.1.1.1.0": return Text(AsciiName + " Print Server (Simulator)");
                    case "1.3.6.1.2.1.1.5.0": return Text("DOPPELGAENGER-ET4800");
                    case "1.3.6.1.4.1.1248.1.2.2.1.1.1.2.1": return Text(AsciiName);
                    case "1.3.6.1.2.1.2.2.1.6.1": return new SnmpValue { Tag = 0x04, Data = new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x01 } };
                    case "1.3.6.1.2.1.1.3.0": return new SnmpValue { Tag = 0x43, Data = new byte[] { 0x01, 0x6E, 0x36, 0x00 } };
                    case "1.3.6.1.2.1.43.10.2.1.4.1.1": return new SnmpValue { Tag = 0x41, Data = new byte[] { 0x0B, 0xB8 } };
                    case "1.3.6.1.4.1.11.2.3.9.1.1.7.0": return Text("MFG:InkReset;CMD:ESCPL2,BDC,D4;MDL:" + AsciiName + ";CLS:PRINTER;");
                }
                if (oid.Length < 17) return new SnmpValue { Tag = 0x80 };   // noSuchObject
                byte[] cmd = oid.Skip(15).Select(x => (byte)x).ToArray();
                string name = Encoding.ASCII.GetString(cmd, 0, 2);
                if (name == "st") return new SnmpValue { Tag = 0x04, Data = Status() };
                if (name == "vi") return Reply("vi:00:" + Firmware + ";");
                if (name == "rw") return Reply(TempReset(cmd));
                if (name == "||" && cmd.Length >= 11 && cmd[6] == 65)
                {
                    int addr = cmd[9] | (cmd[10] << 8);
                    byte v;
                    eeprom.TryGetValue(addr, out v);
                    return Reply(Locked ? "||:41:NA;" : "@BDC PS\r\nEE:" + addr.ToString("X4") + v.ToString("X2") + ";");
                }
                if (name == "||" && cmd.Length >= 12 && cmd[6] == 66)
                {
                    if (Locked) return Reply("||:42:NA;");
                    int addr = cmd[9] | (cmd[10] << 8);
                    eeprom[addr] = cmd[11];
                    if (CountersEmpty()) { boxState[0] = 0; boxState[1] = 0; }
                    return Reply("||:42:OK;");
                }
                return Reply(name + ":NA;");
            }
        }

        // rw prueft wie der echte Drucker den SHA-1 der Seriennummer
        string TempReset(byte[] cmd)
        {
            byte[] expected = new EpsonPrinter(this).TempResetPayload(SerialNumber);
            byte[] got = cmd.Skip(4).ToArray();
            if (!got.SequenceEqual(expected)) return "rw:01:NG;";
            for (int i = 0; i < boxState.Length; i++)
                if (boxState[i] >= 1) { boxState[i] = 0; boxResets[i]++; }
            return "rw:01:OK;";
        }

        bool CountersEmpty()
        {
            return Et4800.Counters.All(c => c.Addresses.All(a => eeprom[a] == 0));
        }

        byte[] Status()
        {
            bool full = boxState.Any(s => s >= 2);
            var body = new List<byte>();
            body.AddRange(new byte[] { 0x01, 0x01, (byte)(full ? 0x00 : 0x04) });              // Zustand: Fehler oder Bereit
            if (full) body.AddRange(new byte[] { 0x02, 0x01, 0x10 });                          // Tintenkissen voll
            body.AddRange(new byte[] { 0x0F, 0x0D, 0x03, 0x01, 0x00, 0x46, 0x03, 0x00, 0x52, 0x04, 0x00, 0x3C, 0x05, 0x00, 0x21 });
            body.AddRange(new byte[] { 0x04, 0x01, 0x10 });                                    // Tinte niedrig (Schwarz oder Gelb)
            body.Add(0x37); body.Add((byte)(1 + 2 * boxState.Length)); body.Add(2);
            for (int i = 0; i < boxState.Length; i++) { body.Add((byte)boxState[i]); body.Add((byte)boxResets[i]); }
            body.Add(0x36); body.Add(20);
            foreach (int n in new[] { 1797, 3012, 1240, 1772, 3 }) body.AddRange(BitConverter.GetBytes(n));
            body.Add(0x40); body.Add((byte)SerialNumber.Length);
            body.AddRange(Encoding.ASCII.GetBytes(SerialNumber));
            var block = new List<byte> { 0 };
            block.AddRange(Encoding.ASCII.GetBytes("@BDC ST2\r\n"));
            block.Add((byte)(body.Count & 0xFF)); block.Add((byte)(body.Count >> 8));
            block.AddRange(body);
            return block.ToArray();
        }

        static SnmpValue Text(string s) { return new SnmpValue { Tag = 0x04, Data = Encoding.ASCII.GetBytes(s) }; }

        static SnmpValue Reply(string s) { return new SnmpValue { Tag = 0x04, Data = Encoding.ASCII.GetBytes(s + "\x0C") }; }
    }
}
