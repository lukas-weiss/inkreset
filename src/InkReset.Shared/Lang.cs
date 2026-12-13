// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Sprache der Oberflaeche, Deutsch oder Englisch. Jeder sichtbare Text steht als Paar direkt im Code:
// Lang.T("Deutsch", "English"). So bleibt die Uebersetzung neben dem Original und keine Zeichenkette fehlt still.
// Die Wahl des Nutzers steht in einstellungen.txt im Datenordner (neben Backups und Verlauf, also portabel) und wird
// nur angelegt, wenn jemand die Sprache aktiv umschaltet. Nichts in der Registry.
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace InkReset.Shared
{
    public static class Lang
    {
        public const string FileName = "einstellungen.txt";

        // Ohne Init Deutsch (Tests, Probe)
        public static bool English { get; set; }

        public static string T(string de, string en)
        {
            return English ? en : de;
        }

        // Paar aus einer Tabelle: { Deutsch, Englisch }
        public static string T(string[] pair)
        {
            return English ? pair[1] : pair[0];
        }

        // --lang de|en hat Vorrang, dann die gespeicherte Wahl, sonst die Sprache von Windows
        public static void Init(string[] args)
        {
            English = Choose(args, Load(), CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        }

        public static bool Choose(string[] args, string saved, string windowsLanguage)
        {
            int i = Array.IndexOf(args, "--lang");
            if (i >= 0 && i + 1 < args.Length && (args[i + 1] == "de" || args[i + 1] == "en")) return args[i + 1] == "en";
            if (saved == "de" || saved == "en") return saved == "en";
            return windowsLanguage != "de";
        }

        static string Load()
        {
            try { return Read(Path.Combine(DataFolder.ForReading(), FileName)); }
            catch (Exception) { return null; }
        }

        // Zeile "language=de" oder "language=en"; alles andere wird ignoriert
        public static string Read(string file)
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 4096) return null;
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                string t = line.Trim();
                if (t.StartsWith("language=", StringComparison.Ordinal)) return t.Substring(9).Trim();
            }
            return null;
        }

        public static void Save(bool english)
        {
            try { Write(Path.Combine(DataFolder.ForWriting(), FileName), english); }
            catch (Exception) { }   // dann gilt die Wahl nur bis zum Beenden
        }

        public static void Write(string file, bool english)
        {
            File.WriteAllText(file, "# InkReset – Einstellungen / settings\r\nlanguage=" + (english ? "en" : "de") + "\r\n", new UTF8Encoding(false));
        }
    }
}
