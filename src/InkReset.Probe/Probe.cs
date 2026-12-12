// Kleines Konsolenprogramm zum Testen: liest nur, schreibt nie.
// Aufruf: InkResetProbe.exe <ip>|usb [--info|--plan] | --discover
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
            const string usage = "Aufruf: InkResetProbe.exe <ip>|usb [--info|--plan] | --discover";
            bool info = args.Contains("--info"), discover = args.Contains("--discover"), plan = args.Contains("--plan");
            var hosts = args.Where(a => !a.StartsWith("--")).ToList();
            var unknown = args.Where(a => a.StartsWith("--") && a != "--info" && a != "--discover" && a != "--plan").ToList();
            if (unknown.Count > 0 || (discover && (hosts.Count > 0 || info || plan)) || (info && plan) || (!discover && hosts.Count != 1))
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
                if (plan)
                {
                    var q = host.Equals("usb", StringComparison.OrdinalIgnoreCase) ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                    Console.WriteLine("Beschreibung: " + q.Connect());
                    if (q.Model == null) { Console.WriteLine("Modell nicht unterstuetzt."); return 2; }
                    try
                    {
                        // Liest nur: Firmware, Status, Kennbytes, Zaehler. Sendet keinen Schreibbefehl.
                        var c = WriteGuard.DryRun(q, WriteKind.FullReset, q.Model.ResetValues.ToDictionary(kv => kv.Key, kv => kv.Value));
                        Console.WriteLine("Probelauf bestanden. Firmware " + c.Firmware + ", Freigabe " + c.Id + " (verfaellt hier ungenutzt).");
                        foreach (var kv in c.SignatureValues) Console.WriteLine("  Kennbyte " + kv.Key + ": " + kv.Value);
                        foreach (var kv in c.Current)
                        {
                            var w = c.Plan.FirstOrDefault(t => t.Item1 == kv.Key);
                            Console.WriteLine("  Adresse " + kv.Key + ": " + kv.Value + (w == null ? " (unveraendert)" : " -> wuerde " + w.Item2));
                        }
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
