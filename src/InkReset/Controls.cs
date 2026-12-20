// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: schlichte, selbst gezeichnete Steuerelemente im Stil von Windows 11, gefaerbt nach Theme.
using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace InkReset
{
    static class Draw
    {
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // Symbolschrift von Windows (Windows 11: Segoe Fluent Icons, Windows 10: Segoe MDL2 Assets)
        static string iconFont;
        public static Font IconFont(float size)
        {
            if (iconFont == null)
            {
                iconFont = "Segoe MDL2 Assets";
                foreach (var f in FontFamily.Families) if (f.Name == "Segoe Fluent Icons") { iconFont = f.Name; break; }
            }
            return new Font(iconFont, size);
        }
    }

    // Label, das in der Breite des Elternelements umbricht
    public class WrapLabel : Label
    {
        public WrapLabel() { AutoSize = true; }

        Control watched;

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (watched != null) watched.SizeChanged -= ParentResized;   // alten Handler abmelden
            watched = Parent;
            if (Parent != null) { Parent.SizeChanged += ParentResized; Fit(); }
        }

        void ParentResized(object sender, EventArgs e) { Fit(); }

        void Fit()
        {
            if (Parent == null) return;
            int w = Parent.ClientSize.Width - Parent.Padding.Horizontal - Margin.Horizontal - 2;
            if (w > 50) MaximumSize = new Size(w, 0);
        }
    }

    // Flaeche mit abgerundeter Kante und feinem Rahmen
    public class Card : Panel
    {
        public Color Fill, Stroke;
        public int Radius = 8;

        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Padding = new Padding(16, 12, 16, 14);
            Fill = Theme.Current.Surface; Stroke = Theme.Current.Border;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Draw.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Radius))
            using (var b = new SolidBrush(Fill))
            using (var p = new Pen(Stroke))
            {
                e.Graphics.FillPath(b, path);
                e.Graphics.DrawPath(p, path);
            }
        }

        // Children take over the fill color. Only the getter is overridden: a value set from
        // outside is stored by Control as usual but never shown.
        public override Color BackColor => Fill;
    }

    public class FlatButton : Button
    {
        bool hover, down;
        [DefaultValue(false)] public bool Primary { get; set; }
        bool danger;
        // Warnfarbe fuer eine Schaltflaeche, die wirklich an den Drucker sendet (nur zusammen mit Primary)
        [DefaultValue(false)] public bool Danger { get { return danger; } set { if (danger != value) { danger = value; Invalidate(); } } }
        public string Glyph;   // optionales Symbol aus der Windows-Symbolschrift

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            AutoSize = false;
            Height = 34;
            Padding = new Padding(14, 0, 14, 0);
        }

        public override Size GetPreferredSize(Size proposed)
        {
            Size t = TextRenderer.MeasureText(Text, Font);
            int glyph = string.IsNullOrEmpty(Glyph) ? 0 : (int)(Font.Height * 1.5);
            return new Size(t.Width + Padding.Horizontal + glyph + 6, Math.Max(32, (int)(Font.Height * 2.0)));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Size = GetPreferredSize(Size.Empty); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Size = GetPreferredSize(Size.Empty); }
        protected override void OnParentChanged(EventArgs e) { base.OnParentChanged(e); Size = GetPreferredSize(Size.Empty); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : t.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill, stroke, fore;
            if (Primary && danger && !SystemInformation.HighContrast)
            {
                fill = !Enabled ? Theme.Blend(t.Surface, t.SubText, 0.25) : down ? Theme.Blend(t.Bad, t.Back, 0.3) : hover ? Theme.Blend(t.Bad, t.Back, 0.15) : t.Bad;
                stroke = fill;
                fore = !Enabled ? t.Disabled : t.Dark ? Color.Black : Color.White;
            }
            else if (Primary)
            {
                fill = !Enabled ? Theme.Blend(t.Surface, t.SubText, 0.25) : down ? Theme.Blend(t.Accent, t.Back, 0.2) : hover ? t.AccentHover : t.Accent;
                stroke = fill;
                fore = Enabled ? t.AccentText : t.Disabled;
            }
            else
            {
                fill = !Enabled ? t.Surface : down ? Theme.Blend(t.SurfaceAlt, t.Text, 0.08) : hover ? Theme.Blend(t.SurfaceAlt, t.Text, 0.05) : t.SurfaceAlt;
                stroke = t.Border;
                fore = Enabled ? t.Text : t.Disabled;
            }
            using (var path = Draw.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 5))
            using (var b = new SolidBrush(fill))
            using (var p = new Pen(stroke))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            if (Focused && ShowFocusCues)
                using (var path = Draw.Round(new RectangleF(2, 2, Width - 5, Height - 5), 4))
                using (var p = new Pen(Primary ? fore : t.Text, 2f))
                    g.DrawPath(p, path);

            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            if (string.IsNullOrEmpty(Glyph))
            {
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore, flags | TextFormatFlags.HorizontalCenter);
                return;
            }
            Size ts = TextRenderer.MeasureText(Text, Font);
            int gw = (int)(Font.Height * 1.5);
            int x = (Width - ts.Width - gw) / 2;
            using (var f = Draw.IconFont(Font.Size))
                TextRenderer.DrawText(g, Glyph, f, new Rectangle(x, 0, gw, Height), fore, flags);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + gw, 0, ts.Width + 2, Height), fore, flags);
        }
    }

    // Reiter der Navigation, mit Akzentstrich unter dem aktiven Eintrag
    public class NavButton : Control
    {
        bool hover, selected;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]   // nur zur Laufzeit gesetzt
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public NavButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PageTab;
        }

        public override Size GetPreferredSize(Size proposed)
        {
            Size t;
            using (var f = new Font(Font, FontStyle.Bold)) t = TextRenderer.MeasureText(Text, f, Size.Empty, TextFormatFlags.NoPrefix);
            return new Size(t.Width + 28, (int)(Font.Height * 2.4));
        }

        // AccessibleName: fuer Screenreader der volle Text, das "&" in "Übersicht & Reset" ist kein Tastenkuerzel
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Size = GetPreferredSize(Size.Empty); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Size = GetPreferredSize(Size.Empty); }
        protected override void OnParentChanged(EventArgs e) { base.OnParentChanged(e); Size = GetPreferredSize(Size.Empty); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : t.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover && !selected)
                using (var path = Draw.Round(new RectangleF(2, 4, Width - 4, Height - 10), 5))
                using (var b = new SolidBrush(Theme.Blend(Parent.BackColor, t.Text, 0.06)))
                    g.FillPath(b, path);
            using (var f = new Font(Font, selected ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(g, Text, f, new Rectangle(0, 0, Width, Height - 4), selected ? t.Text : t.SubText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (selected)
                using (var path = Draw.Round(new RectangleF(Width / 2f - 12, Height - 5, 24, 3), 1.5f))
                using (var b = new SolidBrush(t.Accent))
                    g.FillPath(b, path);
            if (Focused && ShowFocusCues)
                using (var path = Draw.Round(new RectangleF(1, 2, Width - 3, Height - 7), 4))
                using (var p = new Pen(t.Text, 2f))
                    g.DrawPath(p, path);
        }
    }

    // Hinweisfeld mit Symbol, Titel, Text und optionalem Link
    public class Banner : Card
    {
        public readonly Label Icon = new Label { AutoSize = false, Width = 30, Height = 28, TextAlign = ContentAlignment.TopLeft };
        public readonly Label Title = new Label { AutoSize = true };
        public readonly Label Body = new Label { AutoSize = true };
        public readonly LinkLabel Link = new LinkLabel { AutoSize = true, Visible = false };
        readonly TableLayoutPanel grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 3, AutoSize = true, Dock = DockStyle.Top };

        public Banner()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14, 12, 14, 12);
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.Controls.Add(Icon, 0, 0);
            grid.SetRowSpan(Icon, 3);
            grid.Controls.Add(Title, 1, 0);
            grid.Controls.Add(Body, 1, 1);
            grid.Controls.Add(Link, 1, 2);
            Body.Margin = new Padding(3, 4, 3, 0);
            Link.Margin = new Padding(3, 6, 3, 0);
            Controls.Add(grid);
        }

        public void SetKind(bool warning)
        {
            var t = Theme.Current;
            Fill = warning ? t.WarnBack : t.InfoBack;
            Stroke = warning ? t.WarnBorder : t.InfoBorder;
            Icon.Text = warning ? "" : "";   // Warnung / Info
            Icon.ForeColor = warning ? t.Warn : t.Accent;
            Title.ForeColor = Body.ForeColor = t.Text;
            Link.LinkColor = Link.ActiveLinkColor = t.Accent;
            Invalidate(true);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (Title.Font.Size == Font.Size && Title.Font.Name == "Segoe UI Semibold") return;   // nichts geaendert
            var oldTitle = Title.Font; var oldIcon = Icon.Font;
            Title.Font = new Font("Segoe UI Semibold", Font.Size);
            Icon.Font = Draw.IconFont(Font.Size * 1.5f);
            if (oldTitle != Font) oldTitle.Dispose();
            if (oldIcon != Font) oldIcon.Dispose();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            Body.MaximumSize = new Size(Math.Max(200, Width - Padding.Horizontal - 50), 0);
            base.OnLayout(e);
        }
    }
}
