// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Backup-Datei mit dem Stand der schreibbaren Adressen, angelegt vor jedem Schreiben.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace InkReset.Maintenance
{
    // Schreiben abgebrochen, ohne dass klar ist, ob das letzte Byte noch ankam (keine Antwort, Zuruecklesen gescheitert)
    public class WriteUnclearException : IOException
    {
        public WriteUnclearException(string message, Exception inner) : base(message, inner) { }
    }

    // Format: Kopfzeilen mit "#", danach "adresse=wert" (dezimal). Nur die schreibbaren Adressen des Modells.
    internal static class Backup
    {
        const long MaxSize = 64 * 1024;

        public class Data
        {
            public string Model, Serial, Device;
            public Dictionary<int, byte> Values = new Dictionary<int, byte>();
        }

        // Format: Kopfzeilen mit "#", danach "adresse=wert" (dezimal).
        public static string Save(string folder, EpsonPrinter p, string serial, Dictionary<int, byte> values, string reason)
        {
            Directory.CreateDirectory(folder);
            var sb = new StringBuilder();
            sb.AppendLine("# InkReset EEPROM-Backup");
            sb.AppendLine("# Version: " + AppVersion.Display);   // ignored when reading, like every unknown "#" line
            sb.AppendLine("# Anlass: " + Header(reason));
            sb.AppendLine("# Drucker: " + Header(p.Description));
            sb.AppendLine("# Modell: " + Header(p.Model.Name));
            sb.AppendLine("# Seriennummer: " + Header(serial));
            sb.AppendLine("# Zeit: " + DateTime.Now.ToString("s"));
            foreach (var kv in values) sb.AppendLine(kv.Key + "=" + kv.Value);
            // Two backups within the same millisecond: append a counter instead of failing. Never overwrite a file.
            string stamp = "inkreset-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string file = null;
            FileStream fs = null;
            for (int n = 0; fs == null; n++)
            {
                file = Path.Combine(folder, stamp + (n == 0 ? "" : "-" + n) + ".txt");
                try { fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write); }
                catch (IOException) when (n < 99 && File.Exists(file)) { }
            }
            using (fs)
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                w.Write(sb.ToString());
                w.Flush();
                fs.Flush(true);   // onto the disk, not only into the OS cache: the backup must survive a crash while writing
            }
            return file;
        }

        // Kopfwerte stammen teils vom Geraet: keine Steuerzeichen, damit sie keine Datenzeilen erzeugen koennen.
        static string Header(string s) { return Snmp.Clean(s ?? "?"); }

        static string Once(string old, string value, string what)
        {
            if (old != null) throw new FormatException(Lang.T("Die Kopfzeile „", "The header line “") + what + Lang.T("“ steht mehrfach in der Datei.", "” appears more than once in the file."));
            return value;
        }

        // allowed: nur diese Adressen duerfen in der Datei stehen (Schutz vor beliebigen EEPROM-Schreibzugriffen).
        public static Data Load(string file, ICollection<int> allowed) { return Parse(Read(file), allowed); }

        // Reads the file once, so its hash and its values come from the same bytes (reviews of PR #4)
        public static byte[] Read(string file)
        {
            if (new FileInfo(file).Length > MaxSize) throw TooLarge();
            return File.ReadAllBytes(file);
        }

        static FormatException TooLarge() { return new FormatException(Lang.T("Die Datei ist zu groß für ein InkReset-Backup.", "The file is too large for an InkReset backup.")); }

        public static Data Parse(byte[] bytes, ICollection<int> allowed)
        {
            if (bytes.Length > MaxSize) throw TooLarge();
            var d = new Data();
            var lines = new List<string>();
            using (var r = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
                for (string l; (l = r.ReadLine()) != null;) lines.Add(l);
            foreach (string line in lines)
            {
                string t = line.Trim();
                if (t.StartsWith("# Modell: ", StringComparison.Ordinal)) d.Model = Once(d.Model, t.Substring(10).Trim(), "Modell");
                else if (t.StartsWith("# Seriennummer: ", StringComparison.Ordinal)) d.Serial = Once(d.Serial, t.Substring(16).Trim(), "Seriennummer");
                else if (t.StartsWith("# Drucker: ", StringComparison.Ordinal)) d.Device = Once(d.Device, t.Substring(11).Trim(), "Drucker");
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] kv = t.Split('=');
                int addr; byte val;
                if (kv.Length != 2 || !int.TryParse(kv[0], out addr) || !byte.TryParse(kv[1], out val))
                    throw new FormatException(Lang.T("Ungültige Zeile in der Backup-Datei: ", "Invalid line in the backup file: ") + Snmp.Clean(t));
                if (!allowed.Contains(addr))
                    throw new FormatException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" gehört nicht zu den Tintenkissen-Zählern dieses Modells. Die Datei wird nicht verwendet.", " does not belong to this model's ink pad counters. The file is not used."));
                if (d.Values.ContainsKey(addr)) throw new FormatException(Lang.T("Adresse ", "Address ") + addr + Lang.T(" steht doppelt in der Datei.", " appears twice in the file."));
                d.Values[addr] = val;
            }
            if (d.Values.Count == 0) throw new FormatException(Lang.T("Die Datei enthält keine Werte.", "The file contains no values."));
            return d;
        }
    }
}
