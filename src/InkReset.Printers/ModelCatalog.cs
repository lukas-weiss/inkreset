// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Modell-Liste aus epson_print_conf (Ircama, EUPL-1.2) als Daten, ohne Python (ADR-019).
// Models/epson_print_conf.json ist einmalig aus PRINTER_CONFIG erzeugt (Aliase und same-as aufgeloest, Herkunft und
// SHA-256 der Quelle im Feld _source). Das sind Werte aus der Community, von InkReset nicht geprueft: Beim ET-4800
// war dort z.B. Byte 47 als drittes Zaehler-Byte eingetragen, am echten Geraet ist es ein Merker.
// Deshalb sind Eintraege aus dieser Liste nie "getestet"; geschrieben wird nur mit PrinterModel.Known.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace InkReset.Printers
{
    internal static class ModelCatalog
    {
        const string Resource = "Models/epson_print_conf.json";
        static IReadOnlyList<PrinterModel> all;

        // Alle gueltigen Eintraege; ungueltige werden verworfen, nie teilweise uebernommen
        public static IReadOnlyList<PrinterModel> All
        {
            get
            {
                if (all == null)
                {
                    using (var s = typeof(ModelCatalog).Assembly.GetManifestResourceStream(Resource))
                    {
                        if (s == null) throw new IOException("Modell-Liste fehlt in der exe: " + Resource);
                        all = Parse(new StreamReader(s).ReadToEnd());
                    }
                }
                return all;
            }
        }

        // Exakter Vergleich wie PrinterModel.Find, kein Teilstring
        public static PrinterModel Find(string description)
        {
            if (description == null) return null;
            string d = description.Trim();
            return All.FirstOrDefault(m => PrinterModel.Matches(m.Name, d));
        }

        internal static List<PrinterModel> Parse(string json)
        {
            var list = new List<PrinterModel>();
            using (var doc = JsonDocument.Parse(json))
            {
                foreach (var e in doc.RootElement.GetProperty("models").EnumerateArray())
                {
                    var m = TryModel(e);
                    if (m != null) list.Add(m);
                }
            }
            return list;
        }

        static PrinterModel TryModel(JsonElement e)
        {
            try
            {
                string name = e.GetProperty("name").GetString();
                if (string.IsNullOrWhiteSpace(name)) return null;
                var m = new PrinterModel { Name = name.Trim(), Tested = false };
                if (e.TryGetProperty("readKey", out var rk))
                {
                    var key = rk.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    if (key.Length != 2 || key.Any(b => b < 0 || b > 255)) return null;
                    m.ReadKey = key.Select(b => (byte)b).ToArray();
                }
                if (e.TryGetProperty("writeKey", out var wk))
                {
                    string w = wk.GetString();
                    if (string.IsNullOrEmpty(w) || w.Any(c => c < 0x20 || c > 0x7E)) return null;
                    m.WriteKey = w;
                }
                var counters = new List<WasteCounter>();
                if (e.TryGetProperty("counters", out var cs))
                {
                    foreach (var c in cs.EnumerateArray())
                    {
                        var addr = c.GetProperty("addresses").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                        double div = c.GetProperty("divider").GetDouble();
                        if (addr.Length == 0 || addr.Length > 4 || addr.Any(a => a < 0 || a > 0xFFFF) || !(div > 0)) return null;
                        string kind = c.TryGetProperty("kind", out var k) ? k.GetString() : "";
                        counters.Add(kind == "borderless" ? new WasteCounter("Randlos-Tintenkissen", "Borderless ink pad", addr, div)
                                   : kind == "third" ? new WasteCounter("Drittes Tintenkissen", "Third ink pad", addr, div)
                                   : new WasteCounter("Haupt-Tintenkissen", "Main ink pad", addr, div));
                    }
                }
                m.Counters = counters.ToArray();
                var reset = new List<KeyValuePair<int, byte>>();
                if (e.TryGetProperty("resetValues", out var rv))
                {
                    foreach (var p in rv.EnumerateArray())
                    {
                        int a = p[0].GetInt32(), v = p[1].GetInt32();
                        if (a < 0 || a > 0xFFFF || v < 0 || v > 255) return null;
                        reset.Add(new KeyValuePair<int, byte>(a, (byte)v));
                    }
                }
                m.ResetValues = reset;
                return m;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is KeyNotFoundException || ex is FormatException || ex is IndexOutOfRangeException)
            {
                return null;
            }
        }
    }
}
