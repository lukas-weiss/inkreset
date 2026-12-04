// Kleines Konsolenprogramm zum Testen: liest nur, schreibt nie.
// Aufruf: InkResetProbe.exe <ip>
using System;
using System.Linq;

namespace InkReset
{
    static class Probe
    {
        static UsbBridgeSnmp OpenUsb()
        {
            string exe = UsbBridgeSnmp.FindHelper();
            if (exe == null) throw new System.IO.IOException(UsbBridgeSnmp.HelperName + " fehlt neben InkResetProbe.exe.");
            return new UsbBridgeSnmp(exe);
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            const string usage = "Aufruf: InkResetProbe.exe <ip>|usb [--info] | --discover";
            bool info = args.Contains("--info"), discover = args.Contains("--discover");
            var hosts = args.Where(a => !a.StartsWith("--")).ToList();
            var unknown = args.Where(a => a.StartsWith("--") && a != "--info" && a != "--discover").ToList();
            if (unknown.Count > 0 || (discover && (hosts.Count > 0 || info)) || (!discover && hosts.Count != 1))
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
                // "usb": ueber inkreset-epc.exe (epson_print_conf) neben dem Programm, nur lesen
                var p = host.Equals("usb", StringComparison.OrdinalIgnoreCase) ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                Console.WriteLine("Beschreibung: " + p.Connect());
                Console.WriteLine("Firmware: " + p.ReadFirmware());
                var st = p.ReadStatus();
                Console.WriteLine("Status: " + st.StatusText + ", Fehlercode: " + st.ErrorCode + ", Seriennummer: " + (st.Serial ?? "?"));
                foreach (var b in st.Boxes)
                    Console.WriteLine("Kissen " + b.Index + ": " + b.StateText + ", Reset-Zaehler: " + b.ResetCount);
                if (p.Model == null) { Console.WriteLine("Modell nicht unterstuetzt."); return 2; }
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
