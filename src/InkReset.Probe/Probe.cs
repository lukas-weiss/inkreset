// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// Kleines Konsolenprogramm zum Testen: liest nur, schreibt nie.
// Aufruf: InkResetProbe.exe <ip>|usb [--info|--plan|--dump[=von-bis]] | --discover | --version
// --dump: reads EEPROM addresses (default 0-255) and prints them (read only, for measurements on the real printer).
// --plan: der Pflicht-Probelauf des dauerhaften Resets (ADR-020), nur lesend; zeigt, ob er bestanden wuerde.
using System;
using System.Linq;

namespace InkReset
{
    static class Probe
    {
        static Snmp OpenUsb()
        {
            var s = UsbConnection.Open(m => Console.WriteLine(m));
            var b = (IUsbLink)s;
            Console.WriteLine("USB: " + b.Device + " über " + b.Backend);
            return s;
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            const string usage = "Aufruf: InkResetProbe.exe <ip>|usb [--info|--plan|--dump[=von-bis]] | --discover | --version";
            // --version: only the version, e.g. for scripts; every other call names it in its first line (ADR-025)
            if (args.Contains("--version"))
            {
                if (args.Length != 1) { Console.WriteLine(usage); return 2; }
                Console.WriteLine(AppVersion.Display);
                return 0;
            }
            Console.WriteLine("InkResetProbe " + AppVersion.Display);
            bool info = args.Contains("--info"), discover = args.Contains("--discover"), plan = args.Contains("--plan");
            string dumpArg = args.FirstOrDefault(a => a == "--dump" || a.StartsWith("--dump=", StringComparison.Ordinal));
            bool dump = dumpArg != null;
            int dumpFrom = 0, dumpTo = 255;
            if (dumpArg != null && (dumpArg != "--dump" || args.Count(a => a == dumpArg) > 1))
            {
                var parts = dumpArg.Substring(7).Split('-');
                if (parts.Length != 2 || !int.TryParse(parts[0], out dumpFrom) || !int.TryParse(parts[1], out dumpTo) || dumpFrom < 0 || dumpTo > 0xFFFF || dumpFrom > dumpTo)
                {
                    Console.WriteLine("Bereich fuer --dump: von-bis, z.B. --dump=0-2047");
                    return 2;
                }
            }
            var hosts = args.Where(a => !a.StartsWith("--")).ToList();
            var unknown = args.Where(a => a.StartsWith("--") && a != "--info" && a != "--discover" && a != "--plan" && a != dumpArg).ToList();
            if (unknown.Count > 0 || (discover && (hosts.Count > 0 || info || plan || dump)) || new[] { info, plan, dump }.Count(x => x) > 1 || (!discover && hosts.Count != 1))
            {
                if (unknown.Count > 0) Console.WriteLine("Unbekannte Option: " + unknown[0]);
                Console.WriteLine(usage);
                return 2;
            }
            string host = discover ? "--discover" : hosts[0];
            try
            {
                if (host == "--discover")
                {
                    foreach (var f in Snmp.Discover()) Console.WriteLine(f.Address + "  " + f.Description);
                    return 0;
                }
                if (info)
                {
                    var q = host.Equals("usb", StringComparison.OrdinalIgnoreCase) ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                    q.Connect();
                    Console.Write(InfoSection.ToText(q.CollectInfo()));
                    return 0;
                }
                if (dump)
                {
                    // Read only: ReadByte for every address, nothing is ever written
                    var q = host.Equals("usb", StringComparison.OrdinalIgnoreCase) ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                    Console.WriteLine("Beschreibung: " + q.Connect());
                    if (q.Model == null) { Console.WriteLine("Modell nicht unterstuetzt."); return 2; }
                    Console.WriteLine("Modell: " + q.Model.Name + ", Firmware: " + q.ReadFirmware());
                    Console.Write(EepromDump.ToText(q.ReadByte, dumpFrom, dumpTo));
                    return 0;
                }
                if (plan)
                {
                    var q = host.Equals("usb", StringComparison.OrdinalIgnoreCase) ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                    Console.WriteLine("Beschreibung: " + q.Connect());
                    if (q.Model == null) { Console.WriteLine("Modell nicht unterstuetzt."); return 2; }
                    try
                    {
                        // Derselbe Probelauf wie in der Oberflaeche (MaintenanceService). Liest nur: Firmware, Status, Kennbytes,
                        // Zaehler. Der Plan steht im Protokoll; ohne Backup-Ordner koennte der Dienst hier auch nicht schreiben.
                        var m = new MaintenanceService(q, () => throw new InvalidOperationException("InkResetProbe schreibt nie."), Console.WriteLine, null);
                        var c = m.DryRun(WriteKind.FullReset, m.FullResetTargets());
                        Console.WriteLine(c.Plan.Count == 0 ? "Probelauf bestanden, nichts zu tun: die Zaehler stehen schon auf null."
                            : "Probelauf bestanden. Firmware " + c.Firmware + ", Freigabe " + c.Id + " (verfaellt hier ungenutzt).");
                        return 0;
                    }
                    catch (WriteRefusedException e) { Console.WriteLine("Probelauf nicht bestanden: " + e.Message); return 3; }
                }
                // "usb": ueber WinUSB, nur lesen
                var p = host.Equals("usb", StringComparison.OrdinalIgnoreCase) ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                Console.WriteLine("Beschreibung: " + p.Connect());
                Console.WriteLine("Firmware: " + p.ReadFirmware());
                var st = p.ReadStatus();
                Console.WriteLine("Status: " + st.StatusText + ", Fehlercode: " + st.ErrorCode + ", Seriennummer: " + (st.Serial ?? "?"));
                foreach (var b in st.Boxes)
                    Console.WriteLine("Kissen " + b.Index + ": " + b.StateText + ", Reset-Zaehler: " + b.ResetCount);
                if (p.Model == null) { Console.WriteLine("Modell nicht unterstuetzt."); return 2; }
                if (!p.Model.Tested) Console.WriteLine("Modell " + p.Model.Name + " aus der Liste von epson_print_conf: Adressen ungeprueft, nur lesen.");
                try
                {
                    foreach (var c in p.Model.Counters)
                        Console.WriteLine(c.Name + ": " + p.ReadPercent(c).ToString("0.00") + " %");
                }
                catch (Exception e) { Console.WriteLine("EEPROM: " + e.Message); }
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine("Fehler: " + e.Message);
                return 1;
            }
        }
    }
}
