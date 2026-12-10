// InkReset: Haftungsausschluss. Erscheint bei jedem Start vor dem Hauptfenster und muss bestaetigt werden.
// Es wird nichts gespeichert (InkReset schreibt erst beim ersten echten Reset oder Backup etwas auf die Platte).
using System;
using System.Drawing;
using System.Windows.Forms;

namespace InkReset
{
    static class Disclaimer
    {
        public const string Title = "Nutzung auf eigene Gefahr";
        public const string Intro =
            "InkReset ist ein privates, inoffizielles Werkzeug. Es stammt nicht von Epson und wird von Epson weder unterstützt noch geprüft.";

        // Stichwort und Text; auch die Hilfe-Seite zeigt diese Punkte
        public static readonly string[][] Points =
        {
            new[] { "Dein Drucker kann kaputtgehen.", "Ein Reset greift in den Speicher deines Druckers ein. Dabei kann etwas schiefgehen. " +
                    "Im schlimmsten Fall startet der Drucker nicht mehr oder lässt sich gar nicht mehr benutzen (man sagt dazu „Brick“)." },
            new[] { "Keine Garantie.", "Niemand garantiert, dass InkReset bei deinem Drucker funktioniert oder ihn nicht beschädigt. " +
                    "Getestet wurde nur ein EcoTank ET-4800 mit einer bestimmten Firmware." },
            new[] { "Tinte kann auslaufen.", "Die Tintenkissen sind Schwämme, die Resttinte aufsaugen. Der Zähler warnt, wenn sie voll sind. " +
                    "Setzt du ihn zurück, ohne die Kissen zu tauschen, kann Tinte auslaufen und Drucker, Tisch oder Boden verschmutzen." },
            new[] { "Garantie von Epson.", "Ein solcher Eingriff kann deine Garantie oder Gewährleistung bei Epson oder beim Händler gefährden." },
            new[] { "Keine Haftung.", "Du nutzt InkReset auf eigene Gefahr. Soweit gesetzlich zulässig, haftet der Autor nicht für Schäden am Drucker, " +
                    "für Datenverlust oder für Folgeschäden." },
        };

        public const string Consent = "Ich habe das gelesen und nutze InkReset auf eigene Gefahr.";

        // true, wenn bestaetigt; false bei „Beenden“, Escape oder Schliessen des Fensters
        public static bool Ask(Icon icon)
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

                var ok = new FlatButton { Text = "Weiter", Primary = true, Enabled = false, DialogResult = DialogResult.OK, Margin = Padding.Empty };
                var quit = new FlatButton { Text = "Beenden", DialogResult = DialogResult.Cancel, Margin = new Padding(0, 0, 8, 0) };
                consent.CheckedChanged += (s, e) => { ok.Enabled = consent.Checked; };
                var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, MinimumSize = new Size(width, 0), Margin = Padding.Empty };
                bar.Controls.Add(ok);
                bar.Controls.Add(quit);
                stack.Controls.Add(bar);

                f.Controls.Add(stack);
                f.AcceptButton = ok;       // Enter wirkt erst, wenn der Haken gesetzt ist
                f.CancelButton = quit;
                f.HandleCreated += (s, e) => t.ApplyTitleBar(f);
                f.Shown += (s, e) => consent.Focus();
                return f.ShowDialog() == DialogResult.OK;
            }
        }
    }
}
