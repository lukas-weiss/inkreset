// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Datenordner fuer Verlauf, Backups und Spracheinstellung.
using System;
using System.IO;

namespace InkReset.Shared
{
    // Wo Verlauf und Backups liegen. Eine Entscheidung fuer Lesen und Schreiben:
    // 1. InkReset-Daten neben der exe, wenn es den Ordner gibt und dort geschrieben werden darf
    // 2. Dokumente\InkReset, wenn es den Ordner schon gibt (aeltere Version oder frueheres Ausweichen)
    // 3. InkReset-Daten neben der exe, wenn dort geschrieben werden darf (portabel)
    // 4. sonst Dokumente\InkReset (z.B. exe unter „Programme“ oder auf schreibgeschuetztem Laufwerk)
    // Der Schreibtest hinterlaesst nichts; angelegt wird ein Ordner erst beim ersten echten Schreiben (Reset, Backup,
    // Sprachwechsel).
    public static class DataFolder
    {
        public const string PortableName = "InkReset-Daten";

        public static string ExeFolder
        {
            // Ordner der exe; stimmt auch in der veroeffentlichten Einzeldatei (dort ist Assembly.Location leer)
            get { return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        }

        public static string Documents
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "InkReset"); }
        }

        // Fester Ordner statt der Suche unten, z.B. fuer den Simulator (echte Daten bleiben unberuehrt)
        public static string Override;

        public static string ForReading() { return Override ?? Resolve(ExeFolder, Documents); }

        public static string ForWriting()
        {
            if (Override == null) return ForWriting(ExeFolder, Documents);
            Directory.CreateDirectory(Override);
            return Override;
        }
        public static string ForReading(string exeFolder, string documents) { return Resolve(exeFolder, documents); }

        public static string Resolve(string exeFolder, string documents)
        {
            string portable = Path.Combine(exeFolder, PortableName);
            if (Directory.Exists(portable)) return CanWrite(portable) ? portable : documents;
            if (Directory.Exists(documents)) return documents;
            return CanWrite(exeFolder) ? portable : documents;
        }

        public static string ForWriting(string exeFolder, string documents)
        {
            string folder = Resolve(exeFolder, documents);
            try { Directory.CreateDirectory(folder); if (folder == documents || CanWrite(folder)) return folder; }
            catch (Exception) { if (folder == documents) throw; }
            Directory.CreateDirectory(documents);   // z.B. Rechte haben sich zwischen Pruefung und Anlegen geaendert
            return documents;
        }

        static bool CanWrite(string folder)
        {
            string probe = Path.Combine(folder, ".inkreset-schreibtest-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
