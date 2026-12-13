// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Haftungsausschluss. Erscheint bei jedem Start vor dem Hauptfenster und muss bestaetigt werden.
// Die Bestaetigung wird absichtlich nicht gespeichert; nur ein Sprachwechsel hier landet in einstellungen.txt.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace InkReset
{
    static class Disclaimer
    {
        public static string Title { get { return Lang.T("Nutzung auf eigene Gefahr", "Use at your own risk"); } }

        public static string Intro
        {
            get
            {
                return Lang.T("InkReset ist ein privates, inoffizielles Werkzeug. Es stammt nicht von Epson und wird von Epson weder unterstützt noch geprüft.",
                              "InkReset is a private, unofficial tool. It does not come from Epson and is neither supported nor reviewed by Epson.");
            }
        }

        // Stichwort und Text; auch die Hilfe-Seite zeigt diese Punkte
        public static string[][] Points
        {
            get
            {
                return new[]
                {
                    new[] { Lang.T("Dein Drucker kann kaputtgehen.", "Your printer can break."),
                            Lang.T("Ein Reset greift in den Speicher deines Druckers ein. Dabei kann etwas schiefgehen. " +
                                   "Im schlimmsten Fall startet der Drucker nicht mehr oder lässt sich gar nicht mehr benutzen (man sagt dazu „Brick“).",
                                   "A reset changes your printer's memory. Something can go wrong. " +
                                   "In the worst case the printer no longer starts or cannot be used at all (this is called a “brick”).") },
                    new[] { Lang.T("Keine Garantie.", "No guarantee."),
                            Lang.T("Niemand garantiert, dass InkReset bei deinem Drucker funktioniert oder ihn nicht beschädigt. " +
                                   "Getestet wurde nur ein EcoTank ET-4800 mit einer bestimmten Firmware.",
                                   "Nobody guarantees that InkReset works with your printer or does not damage it. " +
                                   "Only one EcoTank ET-4800 with one particular firmware has been tested.") },
                    new[] { Lang.T("Tinte kann auslaufen.", "Ink can leak."),
                            Lang.T("Die Tintenkissen sind Schwämme, die Resttinte aufsaugen. Der Zähler warnt, wenn sie voll sind. " +
                                   "Setzt du ihn zurück, ohne die Kissen zu tauschen, kann Tinte auslaufen und Drucker, Tisch oder Boden verschmutzen.",
                                   "The ink pads are sponges that soak up waste ink. The counter warns when they are full. " +
                                   "If you reset it without replacing the pads, ink can leak and stain the printer, desk or floor.") },
                    new[] { Lang.T("Deine Rechte bei Epson.", "Your rights with Epson."),
                            Lang.T("Ein solcher Eingriff kann deine Rechte bei Epson oder beim Händler gefährden, wenn etwas kaputtgeht " +
                                   "(Garantie und Gewährleistung).",
                                   "Such a change can put your rights with Epson or the seller at risk if something breaks " +
                                   "(guarantee and warranty).") },
                    new[] { Lang.T("Keine Haftung.", "No liability."),
                            Lang.T("Du nutzt InkReset auf eigene Gefahr. Soweit gesetzlich zulässig, haftet der Autor nicht für Schäden am Drucker, " +
                                   "für Datenverlust oder für Folgeschäden.",
                                   "You use InkReset at your own risk. As far as the law allows, the author is not liable for damage to the printer, " +
                                   "for data loss or for consequential damage.") },
                };
            }
        }

        public static string Consent
        {
            get { return Lang.T("Ich habe das gelesen und nutze InkReset auf eigene Gefahr.", "I have read this and use InkReset at my own risk."); }
        }

        // true, wenn bestaetigt; false bei „Beenden“, Escape oder Schliessen des Fensters. Der Sprachknopf baut den
        // Dialog in der anderen Sprache neu auf und speichert die Wahl.
        public static bool Ask(Icon icon)
        {
            while (true)
            {
                var result = Show(icon);
                if (result != DialogResult.Retry) return result == DialogResult.OK;
                Lang.English = !Lang.English;
                Lang.Save(Lang.English);
            }
        }

        static DialogResult Show(Icon icon)
        {
            var t = Theme.Current;
            using (var font = new Font("Segoe UI", 10.5f))
            using (var titleFont = new Font("Segoe UI Semibold", 17f))
            using (var leadFont = new Font("Segoe UI Semibold", 10.5f))
            using (var iconFont = Draw.IconFont(26f))
            using (var f = new Form
            {
                Text = "InkReset – " + Title, Font = font, BackColor = t.Back, ForeColor = t.Text,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(0, 0, 20, 16)
            })
            {
                if (icon != null) f.Icon = icon;
                int width = font.Height * 40;

                // Ein Fenster mit AutoSize beachtet Padding links und oben nicht, daher die feste Position
                var stack = new FlowLayoutPanel
                {
                    FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = Padding.Empty,
                    Location = new Point(20, 18)
                };

                // Kopf: gelbes Warnfeld mit Symbol, Titel und Einleitung
                // Feste Groessen statt AutoSize: ein AutoSize-Panel mit TableLayoutPanel liess unten Leerraum
                var head = new Card { Fill = t.WarnBack, Stroke = t.WarnBorder, Margin = new Padding(0, 0, 0, 14) };
                var sign = new Label { Text = "\uE7BA", Font = iconFont, ForeColor = t.Warn, AutoSize = true, Location = new Point(16, 14) };
                int textLeft = 16 + sign.PreferredWidth + 12, textWidth = width - textLeft - 16;
                var title = new Label { Text = Title, Font = titleFont, ForeColor = t.Text, AutoSize = true, Location = new Point(textLeft, 12) };
                var intro = new Label { Text = Intro, ForeColor = t.Text, Font = font, AutoSize = false };
                intro.Size = new Size(textWidth, intro.GetPreferredSize(new Size(textWidth, 0)).Height);   // mit Umbruch
                intro.Location = new Point(textLeft, title.Top + title.PreferredHeight + 4);
                head.Controls.Add(sign);
                head.Controls.Add(title);
                head.Controls.Add(intro);
                head.Size = new Size(width, Math.Max(sign.Top + sign.PreferredHeight, intro.Bottom) + 14);
                stack.Controls.Add(head);

                foreach (var p in Points)
                {
                    stack.Controls.Add(new Label { Text = p[0], Font = leadFont, ForeColor = t.Text, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
                    stack.Controls.Add(new Label { Text = p[1], ForeColor = t.SubText, AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 10) });
                }

                var consent = new CheckBox { Text = Consent, Font = leadFont, AutoSize = true, Margin = new Padding(0, 8, 0, 12), ForeColor = t.Text };
                stack.Controls.Add(consent);

                var ok = new FlatButton { Text = Lang.T("Weiter", "Continue"), Primary = true, Enabled = false, DialogResult = DialogResult.OK, Margin = Padding.Empty };
                var quit = new FlatButton { Text = Lang.T("Beenden", "Quit"), DialogResult = DialogResult.Cancel, Margin = new Padding(0, 0, 8, 0) };
                // Zeigt die andere Sprache an; Retry heisst hier: in der anderen Sprache neu aufbauen
                var lang = new FlatButton
                {
                    Text = Lang.English ? "Deutsch" : "English", Glyph = "\uE774", DialogResult = DialogResult.Retry, Margin = Padding.Empty,
                    AccessibleName = Lang.English ? "Deutsch – Sprache wechseln" : "English – change language"
                };
                consent.CheckedChanged += (s, e) => { ok.Enabled = consent.Checked; };
                var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = Padding.Empty, Anchor = AnchorStyles.Top | AnchorStyles.Right };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(quit);
                var bar = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Width = width, MinimumSize = new Size(width, 0), Margin = Padding.Empty };
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                bar.Controls.Add(lang, 0, 0);
                bar.Controls.Add(buttons, 1, 0);
                stack.Controls.Add(bar);

                f.Controls.Add(stack);
                f.AcceptButton = ok;       // Enter wirkt erst, wenn der Haken gesetzt ist
                f.CancelButton = quit;
                f.HandleCreated += (s, e) => t.ApplyTitleBar(f);
                f.Shown += (s, e) => consent.Focus();
                // Bei hoher Skalierung auf kleinen Bildschirmen: nicht hoeher als der Arbeitsbereich, dann mit Bildlaufleiste
                f.Load += (s, e) =>
                {
                    Rectangle area = Screen.FromControl(f).WorkingArea;
                    if (f.Height <= area.Height) return;
                    f.AutoSize = false;
                    f.AutoScroll = true;
                    f.Height = area.Height;
                    f.Width += SystemInformation.VerticalScrollBarWidth;
                    f.Top = area.Top;
                };
                return f.ShowDialog();
            }
        }
    }
}
