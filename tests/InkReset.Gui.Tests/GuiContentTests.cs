// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Tests der Oberflaechen-Inhalte (xUnit v3). Nur unter Windows, weil sie WinForms brauchen.
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace InkReset.Tests
{
    // ------------------------------------------------------------------ Haftungsausschluss und Hilfe (aus InkReset.exe)
    // Disclaimer.cs und HelpContent.cs brauchen WinForms; deshalb liegen diese Tests in einem eigenen Projekt, das nur
    // unter Windows laeuft. Private Texte liest Value() ueber Reflection.
    public class GuiContentTests
    {
        static Assembly Gui() { return typeof(HelpContent).Assembly; }

        // Statisches Feld oder statische Eigenschaft der GUI (Texte sind Eigenschaften, weil sie von der Sprache abhaengen)
        static object Value(string type, string name)
        {
            var t = Gui().GetType("InkReset." + type, true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var f = t.GetField(name, flags);
            if (f != null) return f.GetValue(null);
            var p = t.GetProperty(name, flags);
            Assert.True(p != null, type + "." + name + " fehlt");
            return p.GetValue(null);
        }

        // Fuehrt den Test in einer Sprache der GUI aus und stellt danach Deutsch wieder her
        static void InLanguage(bool english, Action test)
        {
            Lang.English = english;
            try { test(); }
            finally { Lang.English = false; }
        }

        [Fact]
        public static void TestHaftungsausschlussVollstaendig()
        {
            int count = 0;
            foreach (bool english in new[] { false, true })
                InLanguage(english, () =>
                {
                    string lang = english ? " (englisch)" : " (deutsch)";
                    var points = (string[][])Value("Disclaimer", "Points");
                    Assert.True(points.Length >= 5, "mindestens fünf Punkte, waren " + points.Length + lang);
                    if (count == 0) count = points.Length;
                    Assert.Equal(count, points.Length, "beide Sprachen haben gleich viele Punkte");
                    foreach (var p in points)
                    {
                        Assert.Equal(2, p.Length, "Punkt hat Stichwort und Text" + lang);
                        Assert.True(!string.IsNullOrWhiteSpace(p[0]) && p[0].EndsWith("."), "Stichwort endet mit Punkt: " + p[0]);
                        Assert.True(!string.IsNullOrWhiteSpace(p[1]) && p[1].Trim() == p[1], "Text ohne Leerraum am Rand: " + p[0]);
                    }
                    Assert.Equal(points.Length, points.Select(p => p[0]).Distinct().Count(), "Stichwörter eindeutig" + lang);

                    // Was README und Hilfe versprechen, muss im Dialog stehen
                    string all = string.Join(" ", points.Select(p => p[0] + " " + p[1]));
                    var words = english ? new[] { "brick", "guarantee", "Ink can leak", "warranty", "liable", "own risk" }
                                        : new[] { "Brick", "Garantie", "Tinte kann auslaufen", "Gewährleistung", "Haftung", "eigene Gefahr" };
                    foreach (var word in words)
                        Assert.True(all.Contains(word), "Haftungsausschluss erwähnt „" + word + "“" + lang);
                    Assert.True(((string)Value("Disclaimer", "Consent")).Contains(english ? "own risk" : "eigene Gefahr"), "Bestätigung nennt die eigene Gefahr" + lang);
                    Assert.True(((string)Value("Disclaimer", "Intro")).Contains(english ? "not come from Epson" : "nicht von Epson"), "Einleitung: nicht von Epson" + lang);
                    Assert.True(!string.IsNullOrWhiteSpace((string)Value("Disclaimer", "Title")), "Titel gesetzt" + lang);
                });
        }

        // Die Hilfe beginnt mit der Anleitung und verweist oben auf den Haftungsausschluss, der unten vollstaendig steht.
        // Prueft auch, dass Esc Umlaute und „…“ im RTF richtig kodiert.
        [Fact]
        public static void TestHilfeAnleitungZuerstHaftungsausschlussUnten()
        {
            foreach (bool english in new[] { false, true })
                InLanguage(english, () =>
                {
                    string lang = english ? " (englisch)" : " (deutsch)";
                    string text = HelpTextInSta();
                    string title = (string)Value("Disclaimer", "Title");
                    Assert.True(text.Contains((string)Value("Disclaimer", "Intro")), "Hilfe enthält die Einleitung" + lang);
                    Assert.True(text.Contains("InkReset " + AppVersion.Display), "Hilfe nennt die Version" + lang);
                    foreach (var p in (string[][])Value("Disclaimer", "Points"))
                    {
                        Assert.True(text.Contains(p[0]), "Hilfe enthält Stichwort „" + p[0] + "“");
                        Assert.True(text.Contains(p[1]), "Hilfe enthält Text zu „" + p[0] + "“ unverfälscht");
                    }
                    int pointer = text.IndexOf(title, StringComparison.Ordinal);
                    int guide = text.IndexOf(english ? "How to proceed" : "So gehst du vor", pointer + 1, StringComparison.Ordinal);
                    int section = text.IndexOf(title + "\n" + (string)Value("Disclaimer", "Intro"), StringComparison.Ordinal);
                    Assert.True(pointer >= 0 && guide > pointer, "oben ein Verweis auf „" + title + "“, danach die Anleitung" + lang);
                    Assert.True(section > guide, "der Haftungsausschluss selbst steht nach der Anleitung" + lang);
                    // Fachbegriffe gehoeren nicht in die Hilfe fuer Laien
                    Assert.True(text.IndexOf("EEPROM", StringComparison.Ordinal) < 0, "kein „EEPROM“ in der Hilfe" + lang);
                    Assert.True(text.IndexOf("„NA“", StringComparison.Ordinal) < 0 && text.IndexOf("“NA”", StringComparison.Ordinal) < 0, "kein Rohcode „NA“" + lang);
                });
        }

        [Fact]
        public static void TestFenstertitelMitVersion()
        {
            Assert.Equal("InkReset " + AppVersion.Display, (string)Value("MainForm", "WindowTitle"), "Titel nennt die Version");
        }

        static string HelpTextInSta()
        {
            string text = null;
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try { text = HelpText(); }
                catch (Exception e) { error = e is TargetInvocationException ? e.InnerException : e; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);   // RichTextBox braucht STA
            thread.Start();
            thread.Join();
            if (error != null) throw new Exception("Hilfe bauen: " + error.GetType().Name + ": " + error.Message);
            return text;
        }

        static string HelpText()
        {
            using (var box = new RichTextBox())
            using (var font = new Font("Segoe UI", 10f))
            {
                HelpContent.Fill(box, Theme.Fixed(false), font);
                return box.Text;
            }
        }
    }
}
