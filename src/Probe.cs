// Kleines Konsolenprogramm zum Testen: liest nur, schreibt nie.
// Aufruf: InkResetProbe.exe <ip>
using System;

namespace InkReset
{
    static class Probe
    {
        static int Main(string[] args)
        {
            string host = args.Length > 0 ? args[0] : "192.168.178.37";
            try
            {
                if (host == "--discover")
                {
                    foreach (var f in Snmp.Discover()) Console.WriteLine(f.Address + "  " + f.Description);
                    return 0;
                }
                if (args.Length > 1 && args[1] == "--info")
                {
                    var q = new EpsonPrinter(host);
                    q.Connect();
                    Console.Write(InfoSection.ToText(q.CollectInfo()));
                    return 0;
                }
                var p = new EpsonPrinter(host);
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
