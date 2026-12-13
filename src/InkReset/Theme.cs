// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Farben nach dem Windows-Design (hell/dunkel, Akzentfarbe). Reagiert auf Aenderungen zur Laufzeit.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace InkReset
{
    public class Theme
    {
        public bool Dark;
        public Color Back, Surface, SurfaceAlt, Text, SubText, Border, Accent, AccentText, AccentHover;
        public Color Disabled;
        public Color Good, Warn, Bad, InfoBack, InfoBorder, WarnBack, WarnBorder;

        public static Theme Current = Detect();

        public static Theme Detect()
        {
            bool dark = false;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    dark = v is int && (int)v == 0;
                }
            }
            catch { }
            if (SystemInformation.HighContrast) return HighContrast();

            return Palette(dark, ReadAccent(dark));
        }

        // Feste Palette, z.B. fuer Tests mit --theme dark|light
        public static Theme Fixed(bool dark)
        {
            return Palette(dark, dark ? Color.FromArgb(0x60, 0xCD, 0xFF) : Color.FromArgb(0x00, 0x5F, 0xB8));
        }

        static Theme Palette(bool dark, Color accent)
        {
            var t = new Theme { Dark = dark, Accent = accent };
            if (dark)
            {
                t.Back = Color.FromArgb(0x20, 0x20, 0x20); t.Surface = Color.FromArgb(0x2B, 0x2B, 0x2B);
                t.SurfaceAlt = Color.FromArgb(0x32, 0x32, 0x32); t.Text = Color.FromArgb(0xF3, 0xF3, 0xF3);
                t.SubText = Color.FromArgb(0xAD, 0xAD, 0xAD); t.Border = Color.FromArgb(0x3D, 0x3D, 0x3D);
                t.Good = Color.FromArgb(0x6C, 0xCB, 0x5F); t.Warn = Color.FromArgb(0xFC, 0xE1, 0x00); t.Bad = Color.FromArgb(0xFF, 0x99, 0xA4);
                t.InfoBack = Color.FromArgb(0x27, 0x2E, 0x38); t.InfoBorder = Color.FromArgb(0x3B, 0x4B, 0x5E);
                t.WarnBack = Color.FromArgb(0x43, 0x35, 0x19); t.WarnBorder = Color.FromArgb(0x6B, 0x55, 0x22);
            }
            else
            {
                t.Back = Color.FromArgb(0xF3, 0xF3, 0xF3); t.Surface = Color.White;
                t.SurfaceAlt = Color.FromArgb(0xF9, 0xF9, 0xF9); t.Text = Color.FromArgb(0x1A, 0x1A, 0x1A);
                t.SubText = Color.FromArgb(0x5F, 0x5F, 0x5F); t.Border = Color.FromArgb(0xE0, 0xE0, 0xE0);
                t.Good = Color.FromArgb(0x0F, 0x7B, 0x0F); t.Warn = Color.FromArgb(0x9D, 0x5D, 0x00); t.Bad = Color.FromArgb(0xC4, 0x2B, 0x1C);
                t.InfoBack = Color.FromArgb(0xEB, 0xF3, 0xFC); t.InfoBorder = Color.FromArgb(0xC7, 0xDC, 0xF2);
                t.WarnBack = Color.FromArgb(0xFF, 0xF4, 0xCE); t.WarnBorder = Color.FromArgb(0xF0, 0xD8, 0x8A);
            }
            t.Disabled = dark ? Color.FromArgb(0x8F, 0x8F, 0x8F) : Color.FromArgb(0x8A, 0x8A, 0x8A);
            t.AccentText = Luma(accent) > 0.6 ? Color.Black : Color.White;
            t.AccentHover = Blend(accent, dark ? Color.White : Color.Black, 0.12);
            return t;
        }

        static Theme HighContrast()
        {
            return new Theme
            {
                Dark = false, Back = SystemColors.Window, Surface = SystemColors.Window, SurfaceAlt = SystemColors.Window,
                Text = SystemColors.WindowText, SubText = SystemColors.WindowText, Border = SystemColors.WindowText,
                Disabled = SystemColors.GrayText, Accent = SystemColors.Highlight, AccentText = SystemColors.HighlightText, AccentHover = SystemColors.Highlight,
                Good = SystemColors.WindowText, Warn = SystemColors.WindowText, Bad = SystemColors.WindowText,
                InfoBack = SystemColors.Window, InfoBorder = SystemColors.WindowText, WarnBack = SystemColors.Window, WarnBorder = SystemColors.WindowText,
            };
        }

        // Windows-Akzentfarbe; im dunklen Modus die hellere Variante wie in den Windows-Einstellungen.
        static Color ReadAccent(bool dark)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    var pal = k == null ? null : k.GetValue("AccentPalette") as byte[];
                    if (pal != null && pal.Length >= 32)
                    {
                        // 8 Farben zu je 4 Bytes: 0..2 heller, 3 Basis, 4..6 dunkler. Wie Windows selbst:
                        // im dunklen Modus "hell 2", im hellen Modus "dunkel 1".
                        int i = dark ? 1 : 4;
                        return Color.FromArgb(pal[i * 4], pal[i * 4 + 1], pal[i * 4 + 2]);
                    }
                }
                uint c; bool opaque;
                if (DwmGetColorizationColor(out c, out opaque) == 0)
                    return Color.FromArgb((int)((c >> 16) & 0xFF), (int)((c >> 8) & 0xFF), (int)(c & 0xFF));
            }
            catch { }
            return dark ? Color.FromArgb(0x60, 0xCD, 0xFF) : Color.FromArgb(0x00, 0x5F, 0xB8);
        }

        static double Luma(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255; }

        public static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // ------------------------------------------------------------ Fensterrahmen und Bildlaufleisten

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetColorizationColor(out uint color, out bool opaque);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        public void ApplyTitleBar(Form f)
        {
            try
            {
                int on = Dark ? 1 : 0;
                DwmSetWindowAttribute(f.Handle, 20, ref on, 4);    // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch { }
        }

        // Kombinationsfeld: Windows bringt dafuer ein eigenes dunkles Design mit ("DarkMode_CFD").
        public void ApplyCombo(ComboBox c)
        {
            try { SetWindowTheme(c.Handle, Dark ? "DarkMode_CFD" : null, null); } catch { }
        }

        // Bildlaufleisten und Kopfzeilen im passenden Windows-Stil zeichnen lassen.
        public void ApplyNative(Control c)
        {
            try
            {
                SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
                // Der Spaltenkopf einer Liste ist ein eigenes Fenster und zeichnet den Rest nach der letzten Spalte selbst
                if (c is ListView)
                {
                    IntPtr header = SendMessage(c.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
                    if (header != IntPtr.Zero) SetWindowTheme(header, Dark ? "DarkMode_ItemsView" : "ItemsView", null);
                }
            }
            catch { }
        }
    }
}
