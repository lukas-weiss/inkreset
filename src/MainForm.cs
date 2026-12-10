// InkReset: Hauptfenster. Drei Seiten: Übersicht & Reset, Druckerinfos, Hilfe.
// Der Probelauf ist standardmaessig an; dann wird nur gelesen.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace InkReset
{
    public class MainForm : Form
    {
        // Kopf
        readonly PictureBox logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Width = 40, Height = 40, Margin = new Padding(0, 2, 12, 0) };
        readonly Label appTitle = new Label { Text = "InkReset", AutoSize = true, Margin = new Padding(0) };
        readonly Label appSub = new Label { Text = "Tintenkissen-Zähler von Epson-Druckern auslesen und zurücksetzen", AutoSize = true, Margin = new Padding(1, 2, 0, 0) };
        readonly ComboBox printerBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 400, Margin = new Padding(0, 7, 8, 0) };
        readonly FlatButton searchBtn = new FlatButton { Text = "Im Netz suchen", Glyph = "" };
        readonly FlatButton connectBtn = new FlatButton { Text = "Verbinden", Primary = true, Glyph = "" };
        readonly NavButton navReset = new NavButton { Text = "Übersicht & Reset" };
        readonly NavButton navInfo = new NavButton { Text = "Druckerinfos" };
        readonly NavButton navHistory = new NavButton { Text = "Verlauf" };
        readonly NavButton navHelp = new NavButton { Text = "Hilfe" };
        readonly Panel pageHost = new Panel { Dock = DockStyle.Fill };
        readonly Panel pageReset = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 12, 20, 16) };
        readonly Panel pageInfo = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };
        readonly Panel pageHelp = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };
        readonly Panel pageHistory = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };

        // Seite Verlauf
        readonly ListView historyList = new ListView { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, MultiSelect = true, OwnerDraw = true, ShowItemToolTips = true };
        readonly FlatButton historyRefreshBtn = new FlatButton { Text = "Aktualisieren", Glyph = "\uE72C" };
        readonly FlatButton historyCopyBtn = new FlatButton { Text = "Alle kopieren", Glyph = "\uE8C8", Enabled = false };
        readonly FlatButton historyFolderBtn = new FlatButton { Text = "Ordner öffnen", Glyph = "\uE838" };
        readonly Label historyNote = new WrapLabel { Margin = new Padding(0, 0, 0, 10), UseMnemonic = false };
        readonly Label historyEmpty = new WrapLabel { Dock = DockStyle.Top, Margin = new Padding(0) };
        List<HistoryEntry> historyEntries = new List<HistoryEntry>();
        int historyLoads;
        bool historyRefitPending;
        string historyWarning;   // wird an die naechste Ergebnis- oder Fehlermeldung angehaengt
        bool openLatestPending;
        readonly ToolTip tips = new ToolTip();
        const int HistoryLimit = 1000;
        readonly Label statusText = new Label { AutoSize = true, Text = "Bereit", Margin = new Padding(0, 4, 10, 0) };
        readonly ProgressBar busyBar = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = 120, Height = 8, Visible = false, Margin = new Padding(0, 8, 0, 0) };

        // Seite Übersicht & Reset
        readonly Banner hintBanner = new Banner { Dock = DockStyle.Top };
        readonly Card stateCard = new Card { Dock = DockStyle.Top, AutoSize = true, Visible = false };
        readonly Label deviceLabel = new WrapLabel { Margin = new Padding(0) };
        readonly TableLayoutPanel padsTable = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        readonly Banner lockedBanner = new Banner { Dock = DockStyle.Top, Visible = false };
        readonly Card actionCard = new Card { Dock = DockStyle.Top, AutoSize = true };
        readonly CheckBox dryRunBox = new CheckBox { Text = "Probelauf – nichts an den Drucker senden", Checked = true, AutoSize = true, Margin = new Padding(0, 10, 0, 2) };
        readonly Label dryRunWarn = new WrapLabel { Text = "Probelauf aus: Der nächste Klick sendet wirklich an den Drucker.", Visible = false, Margin = new Padding(0, 0, 0, 6) };
        readonly Label stateHeadline = new WrapLabel { Margin = new Padding(0, 2, 0, 4) };
        readonly Label deviceSub = new WrapLabel { Margin = new Padding(0, 2, 0, 0) };
        readonly FlatButton logToggleBtn = new FlatButton { Text = "Einblenden" };
        readonly Dictionary<Control, Panel> slots = new Dictionary<Control, Panel>();
        bool logOpen, tempResetSent;
        Font titleFont, headingFont, semiboldFont, boldFont, logFont;
        readonly FlatButton tempResetBtn = new FlatButton { Text = "Temporärer Reset", Primary = true, Enabled = false };
        readonly FlatButton fullResetBtn = new FlatButton { Text = "Dauerhaft zurücksetzen", Enabled = false };
        readonly FlatButton restoreBtn = new FlatButton { Text = "Backup wiederherstellen …", Enabled = false };
        readonly Label actionHint = new WrapLabel { Margin = new Padding(0, 6, 0, 0) };
        readonly Label resultTitle = new WrapLabel { Visible = false, Margin = new Padding(0, 10, 0, 2) };
        readonly Label resultBody = new WrapLabel { Visible = false, Margin = new Padding(0, 0, 0, 4) };
        bool writing;           // waehrend ein Schreibvorgang laeuft, darf das Fenster nicht zugehen
        string busyWhat = "";
        readonly Label actionText = new WrapLabel { Margin = new Padding(0, 0, 0, 4) };
        readonly Label infoEmpty = new WrapLabel { Text = "Noch nichts abgerufen. Wähle oben einen Drucker und klicke auf „Infos abrufen“. Dabei wird nur gelesen.", Margin = new Padding(0, 10, 0, 0) };
        string connectedHost;
        readonly Card logCard = new Card { Dock = DockStyle.Top, Height = 60 };
        readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, WordWrap = true };
        readonly FlatButton copyLogBtn = new FlatButton { Text = "Kopieren", Glyph = "" };
        readonly FlatButton historyBtn = new FlatButton { Text = "Zum Verlauf", Glyph = "\uE81C" };
        string lastError;
        Exception lastException;
        UsbSnmp usbLink;                  // offene USB-Verbindung, gehoert zum verbundenen Drucker
        const string UsbHost = "usb";

        // Seite Druckerinfos
        readonly ListView infoList = new ListView { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, OwnerDraw = true, MultiSelect = true };
        readonly FlatButton infoRefreshBtn = new FlatButton { Text = "Infos abrufen", Primary = true, Glyph = "" };
        readonly FlatButton infoCopyBtn = new FlatButton { Text = "Kopieren", Glyph = "", Enabled = false };
        readonly FlatButton infoSaveBtn = new FlatButton { Text = "Speichern …", Glyph = "", Enabled = false };
        readonly Label infoNote = new WrapLabel { Margin = new Padding(0, 0, 0, 10) };
        List<InfoSection> lastInfo;

        // Seite Hilfe
        readonly RichTextBox help = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical };

        readonly List<Label> subLabels = new List<Label>();
        readonly List<Label> headingLabels = new List<Label>();
        readonly List<Card> cards = new List<Card>();

        EpsonPrinter printer;
        PrinterStatus status;
        bool eepromOk, busy, searching, hintIsWarning;
        string lastFirmware;
        List<Tuple<string, double>> lastLevels = new List<Tuple<string, double>>();
        readonly string[] startArgs;
        readonly bool themeForced;


        class PrinterEntry
        {
            public string Ip, Name, Source;
            public override string ToString() { return Ip == UsbHost ? Name + "  (" + Source + ")" : Name + "  ·  " + Ip + "  (" + Source + ")"; }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
                MessageBox.Show("Unerwarteter Fehler: " + e.Exception.Message, "InkReset", MessageBoxButtons.OK, MessageBoxIcon.Error);
            // Nur fuer Tests: --theme dark|light erzwingt ein Design
            int i = Array.IndexOf(args, "--theme");
            if (i >= 0 && i + 1 < args.Length) Theme.Current = Theme.Fixed(args[i + 1] == "dark");
            // Haftungsausschluss bei jedem Start; --accept-risk ueberspringt ihn (nur fuer Tests und Screenshots)
            if (!args.Contains("--accept-risk"))
            {
                Icon icon = null;
                try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                if (!Disclaimer.Ask(icon)) return;
            }
            Application.Run(new MainForm(args));
        }

        public MainForm(string[] args)
        {
            startArgs = args;
            themeForced = args.Contains("--theme");
            Text = "InkReset";
            Font = new Font("Segoe UI", 10.5f);
            titleFont = new Font("Segoe UI Semibold", 20f);
            headingFont = new Font("Segoe UI Semibold", 12f);
            semiboldFont = new Font("Segoe UI Semibold", Font.Size);
            boldFont = new Font(Font, FontStyle.Bold);
            logFont = new Font("Consolas", Font.Size - 0.75f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(960, 820);
            MinimumSize = new Size(800, 600);
            Load += (s, e) =>
            {
                Rectangle area = Screen.FromControl(this).WorkingArea;
                if (Height > area.Height) Height = area.Height;
                if (Width > area.Width) Width = area.Width;
                if (logCard.Height > 0) { logOpen = !logOpen; ToggleLog(); }   // Protokollhoehe einmal skaliert berechnen
            };
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            try { logo.Image = new Icon(Icon, 48, 48).ToBitmap(); } catch { }

            BuildLayout();
            WireEvents();
            ApplyTheme();
            SelectPage(navReset);
            ShowHint(false, "Noch nicht verbunden", "Wähle oben deinen Drucker aus oder trage seine IP-Adresse ein und klicke auf „Verbinden“. Dabei wird nur gelesen.");
            UpdateButtons();
        }

        // ------------------------------------------------------------ Aufbau

        void BuildLayout()
        {
            var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(20, 16, 20, 4) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var titles = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            titles.Controls.Add(appTitle);
            titles.Controls.Add(appSub);
            subLabels.Add(appSub);
            header.Controls.Add(logo, 0, 0);
            header.Controls.Add(titles, 1, 0);

            var printerRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(20, 10, 20, 4) };
            printerRow.Controls.Add(new Label { Text = "Drucker:", AutoSize = true, Margin = new Padding(0, 9, 8, 0) });
            printerRow.Controls.Add(printerBox);
            searchBtn.Margin = new Padding(0, 2, 8, 0);
            connectBtn.Margin = new Padding(0, 2, 0, 0);
            printerRow.Controls.Add(searchBtn);
            printerRow.Controls.Add(connectBtn);

            var nav = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(16, 8, 20, 0) };
            foreach (var n in new[] { navReset, navInfo, navHistory, navHelp }) { n.Margin = new Padding(0, 0, 4, 0); nav.Controls.Add(n); }
            var navLine = new Panel { Dock = DockStyle.Top, Height = 1, Tag = "line" };

            var statusBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, Padding = new Padding(20, 6, 20, 8) };
            statusBar.Controls.Add(statusText);
            statusBar.Controls.Add(busyBar);
            subLabels.Add(statusText);
            var statusLine = new Panel { Dock = DockStyle.Bottom, Height = 1, Tag = "line" };

            BuildResetPage();
            BuildInfoPage();
            BuildHistoryPage();
            BuildHelpPage();
            pageHost.Controls.Add(pageReset);
            pageHost.Controls.Add(pageInfo);
            pageHost.Controls.Add(pageHistory);
            pageHost.Controls.Add(pageHelp);

            header.TabIndex = 0; printerRow.TabIndex = 1; nav.TabIndex = 2; pageHost.TabIndex = 3; statusBar.TabIndex = 4;
            // Reihenfolge: Fill zuerst, dann die angedockten Leisten von innen nach aussen
            Controls.Add(pageHost);
            Controls.Add(navLine);
            Controls.Add(nav);
            Controls.Add(printerRow);
            Controls.Add(header);
            Controls.Add(statusLine);
            Controls.Add(statusBar);
        }

        Label Heading(string text)
        {
            var l = new Label { Text = text, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
            headingLabels.Add(l);
            return l;
        }

        Label Sub(string text)
        {
            var l = new WrapLabel { Text = text, Margin = new Padding(0, 0, 0, 4) };
            subLabels.Add(l);
            return l;
        }

        static TableLayoutPanel Stack()
        {
            return new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = new Padding(0) };
        }


        // Jede Karte steckt in einem Rahmen mit Abstand nach unten; ausgeblendet wird der Rahmen, damit keine Luecken bleiben.
        Panel Slot(Control c)
        {
            var slot = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 12) };
            c.Dock = DockStyle.Top;
            slot.Controls.Add(c);
            slots[c] = slot;
            return slot;
        }

        void ShowCard(Control c, bool visible) { slots[c].Visible = visible; c.Visible = true; }

        void BuildResetPage()
        {
            var s = Stack();
            s.Controls.Add(Heading("Zustand"));
            s.Controls.Add(stateHeadline);
            s.Controls.Add(deviceLabel);
            s.Controls.Add(deviceSub);
            subLabels.Add(deviceSub);
            s.Controls.Add(padsTable);
            stateCard.Controls.Add(s);
            cards.Add(stateCard);

            var a = Stack();
            a.Controls.Add(Heading("Zurücksetzen"));
            actionText.Text = ActionTextFor(false);
            subLabels.Add(actionText);
            a.Controls.Add(actionText);
            actionHint.Text = "⚠  Ein Reset leert die Tintenkissen nicht. Tausche sie oder leite das Abwasser in eine externe Flasche, sonst kann Tinte auslaufen.";
            a.Controls.Add(actionHint);
            a.Controls.Add(dryRunBox);
            a.Controls.Add(dryRunWarn);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
            foreach (var b in new[] { tempResetBtn, fullResetBtn, restoreBtn }) { b.Margin = new Padding(0, 0, 8, 4); row.Controls.Add(b); }
            a.Controls.Add(row);
            a.Controls.Add(resultTitle);
            a.Controls.Add(resultBody);
            actionCard.Controls.Add(a);
            cards.Add(actionCard);

            var logHead = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Margin = new Padding(0) };
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var lh = Heading("Protokoll (Details)");
            lh.Margin = new Padding(0, 6, 0, 0);
            logHead.Controls.Add(lh, 0, 0);
            copyLogBtn.Margin = new Padding(0, 0, 8, 6);
            logToggleBtn.Margin = new Padding(0, 0, 0, 6);
            historyBtn.Margin = new Padding(0, 0, 8, 6);
            tips.SetToolTip(historyBtn, "Alle bisherigen Resets und Wiederherstellungen, dauerhaft gespeichert");
            logHead.Controls.Add(historyBtn, 1, 0);
            logHead.Controls.Add(copyLogBtn, 2, 0);
            logHead.Controls.Add(logToggleBtn, 3, 0);
            log.Visible = false;
            logCard.Controls.Add(log);
            logCard.Controls.Add(logHead);
            cards.Add(logCard);

            lockedBanner.Title.Text = HelpContent.LockedTitle;
            lockedBanner.Body.Text = HelpContent.LockedText;
            lockedBanner.Link.Text = "Warum? – Hilfe";
            lockedBanner.Link.Visible = true;
            cards.Add(lockedBanner);
            cards.Add(hintBanner);

            // Dock=Top stapelt von unten nach oben: das zuletzt Hinzugefuegte steht oben
            pageReset.Controls.Add(Slot(logCard));
            pageReset.Controls.Add(Slot(actionCard));
            pageReset.Controls.Add(Slot(lockedBanner));
            pageReset.Controls.Add(Slot(stateCard));
            pageReset.Controls.Add(Slot(hintBanner));
            slots[hintBanner].TabIndex = 0; slots[stateCard].TabIndex = 1; slots[lockedBanner].TabIndex = 2;
            slots[actionCard].TabIndex = 3; slots[logCard].TabIndex = 4;
            ShowCard(stateCard, false);
            ShowCard(lockedBanner, false);
        }

        void ToggleLog()
        {
            logOpen = !logOpen;
            log.Visible = logOpen;
            // Hoehe aus dem Inhalt statt fester Pixel, damit es bei 125/150 % Skalierung passt
            int head = logCard.Controls.OfType<TableLayoutPanel>().First().GetPreferredSize(Size.Empty).Height;
            logCard.Height = logCard.Padding.Vertical + head + (logOpen ? Font.Height * 14 : 0) + 2;
            logToggleBtn.Text = logOpen ? "Ausblenden" : "Einblenden";
            if (logOpen) { log.SelectionStart = log.TextLength; log.ScrollToCaret(); pageReset.ScrollControlIntoView(slots[logCard]); }
        }

        void BuildInfoPage()
        {
            var top = Stack();
            top.Controls.Add(Heading("Was der Drucker über sich meldet"));
            infoNote.Text = "Nur lesend. Tintenstände sind Schätzungen des Druckers; EcoTank-Modelle messen den Füllstand nicht.";
            subLabels.Add(infoNote);
            top.Controls.Add(infoNote);
            subLabels.Add(infoEmpty);
            top.Controls.Add(infoEmpty);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
            foreach (var b in new[] { infoRefreshBtn, infoCopyBtn, infoSaveBtn }) { b.Margin = new Padding(0, 0, 8, 0); row.Controls.Add(b); }
            top.Controls.Add(row);

            infoList.Columns.Add("Eigenschaft", 260);
            infoList.Columns.Add("Wert", 500);
            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(1, 6, 1, 6) };
            card.Controls.Add(infoList);
            cards.Add(card);
            pageInfo.Controls.Add(card);
            pageInfo.Controls.Add(top);
            top.TabIndex = 0;
            card.TabIndex = 1;
        }

        void BuildHistoryPage()
        {
            var top = Stack();
            top.Controls.Add(Heading("Was InkReset am Drucker ausgeführt hat"));
            historyNote.Text = "Hier steht jeder echte Reset und jede Wiederherstellung mit Ergebnis. Doppelklick auf einen Eintrag zeigt alle Details. " +
                               "Wie oft der temporäre Reset schon lief, zählt der Drucker selbst; das siehst du nach dem Verbinden unter „Übersicht & Reset“.";
            subLabels.Add(historyNote);
            top.Controls.Add(historyNote);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
            foreach (var b in new[] { historyRefreshBtn, historyCopyBtn, historyFolderBtn }) { b.Margin = new Padding(0, 0, 8, 0); row.Controls.Add(b); }
            top.Controls.Add(row);

            foreach (var h in new[] { "Zeit", "Aktion", "Ergebnis", "Details" })
                historyList.Columns.Add(h, 120);
            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(1, 6, 1, 6) };
            var emptyHolder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12), Visible = false, BackColor = Color.Transparent };
            emptyHolder.Controls.Add(historyEmpty);
            subLabels.Add(historyEmpty);
            card.Controls.Add(historyList);
            card.Controls.Add(emptyHolder);
            cards.Add(card);
            pageHistory.Controls.Add(card);
            pageHistory.Controls.Add(top);
            top.TabIndex = 0;
            card.TabIndex = 1;
        }

        // Laedt den Verlauf im Hintergrund (eine gesperrte Datenbank haelt die Oberflaeche nicht an)
        async void LoadHistory()
        {
            int version = ++historyLoads;
            string folder = null;
            List<HistoryEntry> entries = null;
            string error = null;
            await Task.Run(() =>
            {
                try { folder = DataFolder.ForReading(); entries = History.Load(folder, HistoryLimit); }
                catch (Exception ex) { error = History.Explain(ex); }
            });
            if (IsDisposed || version != historyLoads) return;   // inzwischen neu geladen
            if (folder != null) tips.SetToolTip(historyFolderBtn, "Öffnet " + folder);
            historyEntries = entries ?? new List<HistoryEntry>();
            historyList.BeginUpdate();
            historyList.Items.Clear();
            foreach (var e in historyEntries)
                historyList.Items.Add(new ListViewItem(new[] { e.Time, e.Backfilled ? e.Action + " · nachgetragen" : e.Action, e.Result, e.Details })
                { Tag = e, ToolTipText = e.Backfilled ? "Nachgetragen am " + e.Recorded + ". " + e.Details : e.Details });
            FitHistoryColumns();
            historyList.EndUpdate();
            historyEmpty.Text = error != null ? "Der Verlauf ist nicht lesbar: " + error
                : "Noch keine Einträge. Sobald du einen Reset oder eine Wiederherstellung wirklich ausführst (also ohne Probelauf), steht sie hier, auch wenn sie fehlschlägt.";
            bool empty = historyEntries.Count == 0;
            historyList.Visible = !empty;
            historyEmpty.Parent.Visible = empty;
            historyCopyBtn.Enabled = !empty;
            UpdateHistoryCopyText();
            if (openLatestPending && !empty)
            {
                openLatestPending = false;
                historyList.Items[0].Selected = true;
                BeginInvoke(new Action(ShowHistoryEntry));
            }
        }

        // Zeit, Aktion und Ergebnis nach Inhalt (begrenzt), Details fuellt den Rest: keine waagerechte Bildlaufleiste
        void FitHistoryColumns()
        {
            if (historyList.Columns.Count < 4) return;
            int used = 0, cap = Font.Height * 16;
            for (int i = 0; i < 3; i++)
            {
                int w = TextRenderer.MeasureText(historyList.Columns[i].Text, Font).Width;
                foreach (ListViewItem item in historyList.Items)
                    w = Math.Max(w, TextRenderer.MeasureText(item.SubItems[i].Text, i == 2 ? semiboldFont : Font).Width);
                historyList.Columns[i].Width = Math.Min(w + 20, cap);
                used += historyList.Columns[i].Width;
            }
            // Details fuellt den Rest. Die senkrechte Leiste erscheint oft erst danach (ohne Resize-Ereignis), daher
            // pruefen wir einen Moment spaeter noch einmal; GetClientRect zaehlt sie dann mit.
            historyList.Columns[3].Width = Math.Max(0, historyList.ClientSize.Width - used - 2);
            if (!historyRefitPending && historyList.IsHandleCreated)
            {
                historyRefitPending = true;
                historyList.BeginInvoke(new Action(() =>
                {
                    historyRefitPending = false;
                    int want = Math.Max(0, historyList.ClientSize.Width - used - 2);
                    if (historyList.Columns.Count == 4 && historyList.Columns[3].Width != want) historyList.Columns[3].Width = want;
                    // Nach dem Verkleinern laesst die ListView eine alte waagerechte Leiste manchmal stehen
                    if (historyList.Columns.Count == 4) ShowScrollBar(historyList.Handle, 0 /* SB_HORZ */, false);
                }));
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowScrollBar(IntPtr hWnd, int bar, bool show);

        void UpdateHistoryCopyText()
        {
            historyCopyBtn.Text = historyList.SelectedItems.Count > 0 ? "Auswahl kopieren" : "Alle kopieren";
        }

        void ShowHistoryEntry()
        {
            if (historyList.SelectedItems.Count != 1) return;
            var e = (HistoryEntry)historyList.SelectedItems[0].Tag;
            var t = Theme.Current;
            var size = new Size(Math.Min(Font.Height * 46, Math.Max(Font.Height * 30, Width - 40)), Math.Min(Font.Height * 36, Math.Max(Font.Height * 22, Height - 40)));
            using (var f = new Form
            {
                Text = "Verlaufseintrag – " + e.Action + ", " + e.Time, StartPosition = FormStartPosition.CenterParent,
                Size = size, MinimumSize = new Size(Font.Height * 26, Font.Height * 18), MinimizeBox = false, ShowIcon = false,
                ShowInTaskbar = false, BackColor = t.Back, ForeColor = t.Text, Font = Font
            })
            {
                var box = new TextBox
                {
                    Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                    Text = HistoryText(e), BackColor = t.Surface, ForeColor = t.Text, Font = logFont
                };
                var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 6, 12), BackColor = t.Surface };
                holder.Controls.Add(box);
                var copy = new FlatButton { Text = "Kopieren", Glyph = "\uE8C8", Margin = new Padding(0, 0, 8, 0) };
                var close = new FlatButton { Text = "Schließen", Primary = true, DialogResult = DialogResult.OK };
                copy.Click += (s, a) => { CopyText(box.Text, "Eintrag kopiert"); copy.Text = "Kopiert"; };
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 12) };
                bar.Controls.Add(close);
                bar.Controls.Add(copy);
                f.Controls.Add(holder);
                f.Controls.Add(bar);
                f.AcceptButton = close;
                f.CancelButton = close;
                f.HandleCreated += (s, a) => { t.ApplyTitleBar(f); t.ApplyNative(box); };
                box.Select(0, 0);
                f.ShowDialog(this);
            }
        }

        static string HistoryText(HistoryEntry e)
        {
            var sb = new StringBuilder();
            if (e.Backfilled)
                sb.Append("NACHGETRAGEN am " + e.Recorded + ": Dieser Eintrag wurde später von Hand ergänzt,\r\n" +
                          "nicht von InkReset während der Aktion aufgezeichnet.\r\n\r\n");
            sb.Append("Zeit:               " + e.Time + "\r\n");
            sb.Append("Aktion:             " + e.Action + "\r\n");
            sb.Append("Ergebnis:           " + e.Result + "\r\n");
            sb.Append("Drucker:            " + e.Device + "\r\n");
            sb.Append("Anschluss:          " + e.Address + "\r\n");
            sb.Append("Seriennummer:       " + e.Serial + "\r\n");
            sb.Append("Aufgezeichnet von:  " + (e.Program == "inkreset-epc" ? "Kommandozeilen-Werkzeug" : e.Program) +
                      (e.Backfilled ? "" : ", am " + e.Recorded) + "\r\n");
            Action<string, string> block = (title, text) =>
                sb.Append("\r\n" + title + "\r\n" + (string.IsNullOrEmpty(text) ? "  (nicht gespeichert)" : "  " + text.Replace("\n", "\r\n  ")) + "\r\n");
            block("Details", e.Details);
            block("Zustand vorher", e.Before);
            block("Antwort des Druckers (technisch)", e.Answer);
            block("Zustand nachher", e.After);
            return sb.ToString();
        }

        void DrawHistorySubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            var t = Theme.Current;
            Color back = e.Item.Selected ? Theme.Blend(t.Surface, t.Accent, 0.25) : t.Surface;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            var entry = e.Item.Tag as HistoryEntry;
            bool failed = e.ColumnIndex == 2 && e.SubItem.Text == "fehlgeschlagen";
            bool unclear = e.ColumnIndex == 2 && e.SubItem.Text == "unklar";
            bool backfilled = e.ColumnIndex == 1 && entry != null && entry.Backfilled;
            Color fore = failed ? t.Bad : unclear ? t.Warn : backfilled ? t.SubText : t.Text;
            int dx = e.ColumnIndex == 0 ? 10 : 6;
            if (failed || unclear)
                using (var p = new Pen(fore, 2)) e.Graphics.DrawLine(p, e.Bounds.X + 1, e.Bounds.Y + 3, e.Bounds.X + 1, e.Bounds.Bottom - 4);
            var r = new Rectangle(e.Bounds.X + dx, e.Bounds.Y, e.Bounds.Width - dx - 2, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, failed || unclear ? semiboldFont : Font, r, fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            // Tastaturfokus sichtbar machen (nach der letzten Spalte ueber die ganze Zeile)
            if (e.ColumnIndex == historyList.Columns.Count - 1 && e.Item.Focused && historyList.Focused)
                using (var p = new Pen(t.Accent, 1))
                {
                    var row = e.Item.Bounds;
                    e.Graphics.DrawRectangle(p, row.X + 1, row.Y, Math.Min(row.Width, historyList.ClientSize.Width) - 3, row.Height - 1);
                }
        }

        void CopyHistory()
        {
            var rows = historyList.SelectedItems.Count > 0
                ? historyList.SelectedItems.Cast<ListViewItem>().Select(i => (HistoryEntry)i.Tag)
                : historyEntries;
            var sb = new StringBuilder("Zeit\tAktion\tErgebnis\tDrucker\tAnschluss\tSeriennummer\tDetails\tNachgetragen\r\n");
            foreach (var e in rows)
                sb.Append(string.Join("\t", new[] { e.Time, e.Action, e.Result, e.Device, e.Address, e.Serial, e.Details, e.Backfilled ? "ja, am " + e.Recorded : "" })).Append("\r\n");
            CopyText(sb.ToString(), historyList.SelectedItems.Count > 0 ? "Ausgewählte Einträge kopiert" : "Verlauf kopiert");
        }

        void BuildHelpPage()
        {
            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(20, 14, 8, 14) };
            card.Controls.Add(help);
            cards.Add(card);
            pageHelp.Controls.Add(card);
        }

        void WireEvents()
        {
            navReset.Click += (s, e) => SelectPage(navReset);
            navInfo.Click += (s, e) => SelectPage(navInfo);
            navHelp.Click += (s, e) => SelectPage(navHelp);
            navHistory.Click += (s, e) => SelectPage(navHistory);
            historyRefreshBtn.Click += (s, e) => LoadHistory();
            historyCopyBtn.Click += (s, e) => CopyHistory();
            historyList.DrawColumnHeader += DrawInfoHeader;
            historyList.DrawSubItem += DrawHistorySubItem;
            historyList.Resize += (s, e) => FitHistoryColumns();
            historyList.DoubleClick += (s, e) => ShowHistoryEntry();
            historyList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) ShowHistoryEntry(); if (e.Control && e.KeyCode == Keys.C) CopyHistory(); };
            historyList.SelectedIndexChanged += (s, e) => UpdateHistoryCopyText();
            historyList.Enter += (s, e) =>
            {
                if (historyList.SelectedItems.Count == 0 && historyList.Items.Count > 0) { historyList.Items[0].Selected = true; historyList.Items[0].Focused = true; }
                historyList.Invalidate();
            };
            historyList.Leave += (s, e) => historyList.Invalidate();
            historyFolderBtn.Click += (s, e) =>
            {
                try
                {
                    string folder = DataFolder.ForReading();
                    if (!Directory.Exists(folder)) folder = DataFolder.ForWriting();
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
                }
                catch (Exception ex) { SetStatus("Ordner nicht zu öffnen: " + ex.Message); }
            };
            lockedBanner.Link.LinkClicked += (s, e) => SelectPage(navHelp);
            logToggleBtn.Click += (s, e) => ToggleLog();
            dryRunBox.CheckedChanged += (s, e) => UpdateButtons();
            printerBox.TextChanged += (s, e) => { if (printer != null && !busy && SelectedHost() != connectedHost) Disconnect(); UpdateButtons(); };
            searchBtn.Click += async (s, e) => await SearchAsync(true);
            connectBtn.Click += async (s, e) => await ConnectAsync();
            printerBox.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (!busy) await ConnectAsync(); } };
            tempResetBtn.Click += async (s, e) => await TempResetAsync();
            fullResetBtn.Click += async (s, e) => await FullResetAsync();
            restoreBtn.Click += async (s, e) => await RestoreAsync();
            copyLogBtn.Click += (s, e) => { if (log.TextLength > 0) CopyText(log.Text, "Protokoll kopiert"); };
            historyBtn.Click += (s, e) => SelectPage(navHistory);
            infoRefreshBtn.Click += async (s, e) => await LoadInfoAsync();
            infoCopyBtn.Click += (s, e) => { if (lastInfo != null) CopyText(InfoSection.ToText(lastInfo), "Druckerinfos kopiert"); };
            infoSaveBtn.Click += (s, e) => SaveInfo();
            infoList.DrawColumnHeader += DrawInfoHeader;
            infoList.DrawSubItem += DrawInfoSubItem;
            infoList.Resize += (s, e) => FitInfoColumns();
            SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;
            FormClosed += (s, e) => SystemEvents.UserPreferenceChanged -= OnSystemThemeChanged;
            FormClosed += (s, e) => CloseUsb();
            FormClosing += (s, e) =>
            {
                if (!writing) return;
                e.Cancel = true;
                MessageBox.Show(this, "InkReset schreibt gerade in den Speicher des Druckers. Bitte warte, bis der Vorgang fertig ist; " +
                    "ein Abbruch mittendrin hinterlässt halb geschriebene Zähler.", "Bitte warten", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            HandleCreated += (s, e) => Theme.Current.ApplyTitleBar(this);
            // Seiten, die noch nicht sichtbar waren, bekommen das Design beim ersten Anlegen (einmal angemeldet)
            foreach (Control c in new Control[] { log, infoList, historyList, help, pageReset })
            {
                var cc = c;
                cc.HandleCreated += (s, e) => Theme.Current.ApplyNative(cc);
            }
            printerBox.HandleCreated += (s, e) => Theme.Current.ApplyCombo(printerBox);
            Shown += async (s, e) =>
            {
                printerBox.Select();
                await LoadWindowsPrintersAsync();
                var python = await Task.Run(() => PythonRuntime.Find());
                if (IsDisposed) return;
                if (python != null)
                {
                    AddPrinter(UsbHost, "Drucker am USB-Kabel", "über Python " + python.VersionText);
                    Log("USB verfügbar über epson-usb in Python " + python.VersionText + " (" + python.Exe + ").");
                }
                else Log("USB nicht verfügbar: kein Python ab 3.9 gefunden. Über WLAN geht alles.");
                if (startArgs.Contains("--page-info")) SelectPage(navInfo);
                if (startArgs.Contains("--page-help")) SelectPage(navHelp);
                if (startArgs.Contains("--page-history")) SelectPage(navHistory);
                // --open-latest: neuesten Verlaufseintrag im Detailfenster zeigen (fuer Tests und Screenshots)
                if (startArgs.Contains("--open-latest")) { openLatestPending = true; SelectPage(navHistory); LoadHistory(); }
                // --autoconnect: direkt verbinden und auslesen (nur lesen, fuer Tests)
                if (startArgs.Contains("--autoconnect"))
                {
                    await ConnectAsync();
                    if (startArgs.Contains("--page-info")) await LoadInfoAsync();
                }
                else if (printerBox.Items.Count == 0)
                {
                    await SearchAsync(false);
                    if (printerBox.Items.Count == 0)
                        ShowHint(false, "Kein Drucker gefunden", "Im Netz hat kein Epson-Drucker geantwortet. Prüfe, ob er eingeschaltet und im selben WLAN ist, und klicke auf „Im Netz suchen“. Die IP-Adresse kannst du auch von Hand eintragen; sie steht im Druckermenü unter den WLAN-Einstellungen.");
                }
            };
        }

        NavButton CurrentPage { get { return navInfo.Selected ? navInfo : navHelp.Selected ? navHelp : navHistory.Selected ? navHistory : navReset; } }

        void SelectPage(NavButton which)
        {
            navReset.Selected = which == navReset;
            navInfo.Selected = which == navInfo;
            navHelp.Selected = which == navHelp;
            navHistory.Selected = which == navHistory;
            pageHistory.Visible = which == navHistory;
            pageReset.Visible = which == navReset;
            pageInfo.Visible = which == navInfo;
            pageHelp.Visible = which == navHelp;
            if (which == navHistory) LoadHistory();
        }

        // ------------------------------------------------------------ Design

        void OnSystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (themeForced || (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color && e.Category != UserPreferenceCategory.VisualStyle)) return;
            if (InvokeRequired) { BeginInvoke(new Action(() => OnSystemThemeChanged(sender, e))); return; }
            Theme.Current = Theme.Detect();
            ApplyTheme();
        }

        void ApplyTheme()
        {
            var t = Theme.Current;
            SuspendLayout();
            BackColor = t.Back;
            ForeColor = t.Text;
            appTitle.Font = titleFont;
            foreach (var l in headingLabels) l.Font = headingFont;
            stateHeadline.Font = semiboldFont;
            dryRunWarn.ForeColor = t.Warn;
            actionHint.ForeColor = t.Dark ? t.Text : t.Warn;
            foreach (var l in subLabels) l.ForeColor = t.SubText;
            foreach (var c in cards) { c.Fill = t.Surface; c.Stroke = t.Border; }
            ApplyTo(this, t);
            hintBanner.SetKind(hintIsWarning);
            resultTitle.Font = semiboldFont;
            resultTitle.ForeColor = resultBody.ForeColor = t.Text;
            lockedBanner.SetKind(true);
            log.BackColor = infoList.BackColor = historyList.BackColor = t.Surface;
            log.ForeColor = infoList.ForeColor = historyList.ForeColor = t.Text;
            historyList.Invalidate();   // Ergebnisfarben passen sich beim naechsten Zeichnen an
            log.Font = logFont;
            printerBox.BackColor = t.Dark ? t.SurfaceAlt : SystemColors.Window;
            printerBox.ForeColor = t.Text;
            HelpContent.Fill(help, t, Font);
            if (IsHandleCreated) t.ApplyTitleBar(this);
            foreach (Control c in new Control[] { log, infoList, historyList, help, pageReset })
                if (c.IsHandleCreated) t.ApplyNative(c);
            if (printerBox.IsHandleCreated) t.ApplyCombo(printerBox);
            if (printer != null) RenderPads();
            ResumeLayout(true);
            Invalidate(true);
        }

        static void ApplyTo(Control parent, Theme t)
        {
            foreach (Control c in parent.Controls)
            {
                bool line = "line".Equals(c.Tag);
                if (line) c.BackColor = t.Border;
                else if (c is CheckBox || (c is Label && !(c is LinkLabel))) c.BackColor = Color.Transparent;
                else if (!(c is Card) && !(c is TextBoxBase) && !(c is ListView) && !(c is ComboBox) && !(c is ProgressBar))
                    c.BackColor = Color.Empty;   // Hintergrund vom Elternelement erben
                ApplyTo(c, t);
            }
        }

        // ------------------------------------------------------------ Hilfen

        void Log(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(Log), text); } catch (InvalidOperationException) { } return; }
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
        }

        void SetStatus(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(SetStatus), text); } catch (InvalidOperationException) { } return; }
            statusText.Text = text;
        }

        void ShowHint(bool warning, string title, string text)
        {
            hintIsWarning = warning;
            hintBanner.Title.Text = title;
            hintBanner.Body.Text = text;
            hintBanner.SetKind(warning);
            ShowCard(hintBanner, true);
            if (IsHandleCreated) BeginInvoke(new Action(() => pageReset.AutoScrollPosition = Point.Empty));
        }

        // Ergebnis einer Aktion direkt unter den Knoepfen, ohne die Seite zu verschieben
        void ShowResult(string title, string text)
        {
            resultTitle.Text = "✓  " + title;
            resultBody.Text = text + (historyWarning != null ? "\n\n" + historyWarning : "");
            historyWarning = null;
            resultTitle.Visible = resultBody.Visible = true;
            HideHint();
            pageReset.ScrollControlIntoView(resultBody);
        }

        // Speichert im Hintergrund (eine gesperrte Datenbank haelt die Oberflaeche nicht an). Klappt es nicht, steht das
        // sichtbar unter dem Ergebnis, nicht nur im Protokoll.
        async Task RecordHistory(string action, string result, string device, string address, string serial, string details,
                                 string answer = null, string before = null, string after = null)
        {
            string err = null;
            await Task.Run(() =>
            {
                try { err = History.TryAdd(DataFolder.ForWriting(), action, result, device, address, serial, details, answer, before, after); }
                catch (Exception ex) { err = History.Explain(ex); }
            });
            if (IsDisposed) return;
            Log(err == null ? "Im Verlauf gespeichert: " + action + " – " + result : "Verlauf nicht speicherbar: " + err);
            if (err != null)
            {
                historyWarning = "Hinweis: Dieser Vorgang konnte nicht im Verlauf gespeichert werden (" + err + ").";
                if (hintBanner.Visible && hintIsWarning) { hintBanner.Body.Text += "\n\n" + historyWarning; historyWarning = null; }
            }
            if (pageHistory.Visible) LoadHistory();
        }

        // Liest den Zustand fuer den Verlauf (im Hintergrund aufgerufen, nur lesend). Scheitert das, steht der Grund im Text.
        static string Snapshot(EpsonPrinter t, bool withCounters, out PrinterStatus st)
        {
            st = null;
            try
            {
                st = t.ReadStatus();
                var levels = new List<Tuple<string, double>>();
                if (withCounters && t.Model != null)
                {
                    try { foreach (var c in t.Model.Counters) levels.Add(Tuple.Create(c.Name, t.ReadPercent(c))); }
                    catch (Exception ex) { levels.Clear(); return st.Summary(null) + "\nZähler nicht lesbar: " + ex.Message; }
                }
                return st.Summary(levels);
            }
            catch (Exception ex) { return "Zustand nicht lesbar: " + ex.Message; }
        }

        // Startet die USB-Verbindung (im Hintergrund aufgerufen). Eine alte Verbindung wird vorher geschlossen.
        UsbSnmp OpenUsb()
        {
            CloseUsb();
            var python = PythonRuntime.Find();
            Log(python == null ? "Kein Python gefunden." : "Starte USB-Verbindung über epson-usb in Python " + python.VersionText + " …");
            var b = new UsbSnmp(python);
            Log("USB: " + b.Device + " über " + b.Backend);
            usbLink = b;
            return b;
        }

        void CloseUsb()
        {
            var b = usbLink;
            usbLink = null;
            if (b != null) b.Dispose();
        }

        void HideResult() { resultTitle.Visible = resultBody.Visible = false; }

        void Disconnect()
        {
            CloseUsb();
            printer = null;
            status = null;
            connectedHost = null;
            eepromOk = false;
            connectBtn.Text = "Verbinden";
            connectBtn.Primary = true;
            ShowCard(stateCard, false);
            ShowCard(lockedBanner, false);
            HideResult();
            dryRunBox.Checked = true;      // neues Gerät: wieder mit Probelauf beginnen
            actionText.Text = ActionTextFor(false);
            ShowHint(false, "Noch nicht verbunden", "Klicke auf „Verbinden“, um den Zustand dieses Druckers zu lesen.");
            SetStatus("Bereit");
        }

        static string ActionTextFor(bool eeprom)
        {
            return eeprom
                ? "Der temporäre Reset ist Epsons eigene Funktion. Der dauerhafte Reset schreibt direkt in den Speicher des Druckers und geht nur, wenn der Drucker das zulässt."
                : "Setzt den Zähler mit Epsons eingebauter Funktion zurück. Tausche vorher die Kissen oder lege einen Abfluss.";
        }

        // Laienverstaendliche Fehlermeldung; die Rohmeldung steht im Protokoll
        static string Friendly(Exception ex)
        {
            if (ex is TempResetUnclearException) return ex.Message;
            if (ex.Message.StartsWith("USB") && ex.Message.IndexOf("no Epson printer", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Über USB wurde kein Epson-Drucker gefunden. Prüfe, ob das Kabel steckt und der Drucker eingeschaltet ist. " +
                       "Ein hängender Druckauftrag kann den Anschluss blockieren; dann die Druckerwarteschlange leeren. Details im Protokoll.";
            if (ex.Message.StartsWith("USB") || ex.Message.IndexOf("über USB", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Der Drucker hat über das USB-Kabel nicht geantwortet. Prüfe, ob das Kabel steckt und der Drucker eingeschaltet ist, und versuche es noch einmal. Details im Protokoll.";
            if (ex is System.Net.Sockets.SocketException || ex.Message.IndexOf("Zeitüberschreitung", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ex.Message.IndexOf("antwortet nicht", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Der Drucker hat nicht geantwortet. Prüfe, ob er eingeschaltet und im selben WLAN ist, und versuche es noch einmal.";
            return ex.Message;
        }

        void HideHint() { ShowCard(hintBanner, false); }

        bool DryRun { get { return dryRunBox.Checked; } }

        void SetBusy(bool on, string what)
        {
            busy = on;
            if (on && what.Length > 0) busyWhat = what;
            if (on && what.Length == 0) what = busyWhat;
            UseWaitCursor = on;
            busyBar.Visible = on || searching;
            statusText.Text = on ? what + " …" : searching ? "Suche Drucker im Netz …"
                : printer != null && printer.Description != null ? "Verbunden mit " + printer.Description + (connectedHost == UsbHost ? " (USB-Kabel)" : " (" + connectedHost + ")") : "Bereit";
            UpdateButtons();
        }

        void UpdateButtons()
        {
            bool connected = printer != null && printer.Model != null;
            connectBtn.Enabled = !busy;
            searchBtn.Enabled = !busy && !searching;
            // rw braucht kein bekanntes Modell, nur die Seriennummer. Nach einem Versuch gesperrt bis zum Neu-Verbinden.
            tempResetBtn.Enabled = !busy && printer != null && status != null && !string.IsNullOrEmpty(status.SerialRaw) && !tempResetSent;
            fullResetBtn.Enabled = restoreBtn.Enabled = !busy && connected && eepromOk;
            // Ohne Speicherzugriff gibt es die beiden Aktionen nicht; der Hinweis oben erklaert warum.
            fullResetBtn.Visible = restoreBtn.Visible = connected && eepromOk;
            infoRefreshBtn.Enabled = !busy && printerBox.Text.Trim().Length > 0;
            infoCopyBtn.Enabled = infoSaveBtn.Enabled = !busy && lastInfo != null;
            tempResetBtn.Text = DryRun ? "Temporärer Reset (Probelauf)" : "Temporären Reset ausführen …";
            fullResetBtn.Text = DryRun ? "Dauerhaft zurücksetzen (Probelauf)" : "Dauerhaft zurücksetzen …";
            dryRunWarn.Visible = !DryRun;

        }

        async Task<bool> Run(string what, Action work)
        {
            if (busy) return false;   // nie zwei Aktionen gleichzeitig
            lastError = null;
            lastException = null;
            SetBusy(true, what);
            try { await Task.Run(work); return !IsDisposed; }
            catch (Exception ex)
            {
                lastError = ex.Message;
                lastException = ex;
                if (IsDisposed) return false;
                HideResult();   // eine alte Erfolgsmeldung darf nicht neben dem Fehler stehen bleiben
                Log("FEHLER bei " + what + ": " + ex.Message);
                if (CurrentPage == navInfo)
                {
                    infoEmpty.Text = what + " fehlgeschlagen: " + Friendly(ex);
                    infoEmpty.Visible = true;
                }
                else
                {
                    SelectPage(navReset);
                    ShowHint(true, what + " fehlgeschlagen", Friendly(ex));
                }
                return false;
            }
            finally { if (!IsDisposed) SetBusy(false, what); }
        }

        // Beschreibung des Zielgeraets fuer Bestaetigungen
        string TargetText()
        {
            return "Drucker: " + printer.Description + "\n" + printer.Snmp.TargetLabel + ": " + printer.Snmp.Target +
                   "\nSeriennummer: " + (status != null ? status.Serial ?? "?" : "?") + "\nFirmware: " + (lastFirmware ?? "?");
        }

        bool Confirm(string text)
        {
            return MessageBox.Show(this, text, "Bitte bestätigen", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        // IP aus der Auswahl oder aus dem eingetippten Text
        string SelectedHost()
        {
            var e = printerBox.SelectedItem as PrinterEntry;
            if (e != null && printerBox.Text == e.ToString()) return e.Ip;
            string text = printerBox.Text.Trim();
            if (text.Equals("usb", StringComparison.OrdinalIgnoreCase)) return UsbHost;
            if (Regex.IsMatch(text, @"^\d{1,3}(\.\d{1,3}){3}$")) return text;
            return Regex.IsMatch(text, @"^[A-Za-z0-9][A-Za-z0-9.\-]{0,252}$") ? text : null;
        }

        // ------------------------------------------------------------ Drucker finden

        void AddPrinter(string ip, string name, string source)
        {
            for (int i = 0; i < printerBox.Items.Count; i++)
            {
                var e = (PrinterEntry)printerBox.Items[i];
                if (e.Ip != ip) continue;
                if (!e.Source.Contains(source)) { e.Source += ", " + source; printerBox.Items[i] = e; }
                return;
            }
            printerBox.Items.Add(new PrinterEntry { Ip = ip, Name = name, Source = source });
            // Nur in Windows eingerichtete Drucker vorauswaehlen; Antworten aus dem Netz koennten gefaelscht sein
            if (source == "Windows" && printerBox.SelectedIndex < 0 && printerBox.Text.Trim().Length == 0) printerBox.SelectedIndex = printerBox.Items.Count - 1;
        }

        // In Windows eingerichtete Epson-Netzwerkdrucker (Druckerports mit IP). WMI laeuft im Hintergrund.
        static List<Tuple<string, string>> FindWindowsPrinters()
        {
            var result = new List<Tuple<string, string>>();
            var ports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var q = new ManagementObjectSearcher("SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort"))
            using (var list = q.Get())
                foreach (ManagementObject o in list)
                    using (o) ports[(string)o["Name"]] = (string)o["HostAddress"];
            using (var q = new ManagementObjectSearcher("SELECT Name, PortName FROM Win32_Printer"))
            using (var list = q.Get())
                foreach (ManagementObject o in list)
                    using (o)
                    {
                        string name = (string)o["Name"], port = (string)o["PortName"] ?? "";
                        if (name == null || name.IndexOf("EPSON", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string ip;
                        if (!ports.TryGetValue(port, out ip))
                        {
                            Match m = Regex.Match(port, @"\d{1,3}(\.\d{1,3}){3}");
                            ip = m.Success ? m.Value : null;
                        }
                        if (!string.IsNullOrEmpty(ip)) result.Add(Tuple.Create(ip, Snmp.Clean(name)));
                    }
            return result;
        }

        async Task LoadWindowsPrintersAsync()
        {
            try
            {
                var found = await Task.Run(() => FindWindowsPrinters());
                if (IsDisposed) return;
                foreach (var f in found) AddPrinter(f.Item1, f.Item2, "Windows");
                if (found.Count > 0) Log("In Windows eingerichtet: " + found.Count + " Epson-Netzwerkdrucker.");
            }
            catch (Exception ex) { Log("Windows-Drucker konnten nicht gelesen werden: " + ex.Message); }
        }

        async Task SearchAsync(bool userStarted)
        {
            if (searching) return;
            searching = true;
            searchBtn.Text = "Suche …";
            SetBusy(busy, "");
            Log("Suche Drucker im lokalen Netz (SNMP) …");
            List<Snmp.Found> found = null;
            try { found = await Task.Run(() => Snmp.Discover()); }
            catch (Exception ex) { Log("Suche fehlgeschlagen: " + ex.Message); }
            searching = false;
            searchBtn.Text = "Im Netz suchen";
            SetBusy(busy, "");
            if (found == null) return;
            var epson = found.Where(f => f.Description.IndexOf("EPSON", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            foreach (var f in epson) { AddPrinter(f.Address.ToString(), f.Description, "im Netz gefunden"); Log("Gefunden: " + f.Description + " unter " + f.Address); }
            if (found.Count > epson.Count) Log((found.Count - epson.Count) + " weitere Geräte haben geantwortet, aber keins davon ist ein Epson-Drucker.");
            if (epson.Count == 0)
            {
                Log("Kein Epson-Drucker gefunden.");
                if (userStarted)
                    ShowHint(false, "Kein Drucker gefunden", "Im Netz hat kein Epson-Drucker geantwortet. Prüfe, ob er eingeschaltet und im selben WLAN ist. Die IP-Adresse kannst du auch von Hand eintragen; sie steht im Druckermenü unter den WLAN-Einstellungen.");
            }
            else if (userStarted) printerBox.DroppedDown = true;
        }

        // ------------------------------------------------------------ Verbinden

        async Task ConnectAsync()
        {
            if (busy) return;
            string host = SelectedHost();
            if (host == null) { ShowHint(true, "Kein Drucker gewählt", "Bitte oben einen Drucker auswählen oder eine IP-Adresse eintragen, z. B. 192.168.178.37."); return; }
            printer = null; status = null; eepromOk = false;
            var levels = new List<Tuple<string, double>>();
            string firmware = null, eepromError = null;
            EpsonPrinter p = null;
            PrinterStatus st = null;

            connectBtn.Text = "Verbinde …";
            bool ok = await Run("Verbinden", () =>
            {
                Log("Verbinde mit " + host + " …");
                p = host == UsbHost ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                string desc = p.Connect();
                Log("Gerät: " + desc);
                firmware = p.ReadFirmware();
                st = p.ReadStatus();
                if (p.Model == null) return;
                try
                {
                    foreach (var c in p.Model.Counters) levels.Add(Tuple.Create(c.Name, p.ReadPercent(c)));
                }
                catch (Exception ex) { eepromError = ex.Message; levels.Clear(); }
            });
            connectBtn.Text = "Verbinden";
            if (!ok || p == null || p.Description == null)
            {
                ShowCard(stateCard, false);
                ShowCard(lockedBanner, false);
                connectBtn.Primary = true;
                if (host == UsbHost && printer == null) CloseUsb();
                // Ist Run gescheitert, steht die genaue Meldung schon im Hinweis
                if (ok) ShowHint(true, "Keine Verbindung", host == UsbHost ? "Der Drucker am USB-Kabel meldet keinen Gerätenamen. Prüfe das Kabel und klicke erneut auf „Verbinden“."
                    : "Der Drucker unter " + host + " meldet keinen Gerätenamen. Prüfe die Adresse und klicke erneut auf „Verbinden“.");
                UpdateButtons();
                return;
            }
            connectBtn.Primary = false;
            connectBtn.Text = "Neu verbinden";
            printer = p;
            status = st;
            tempResetSent = false;
            if (host != connectedHost) dryRunBox.Checked = true;
            connectedHost = host;
            HideResult();
            eepromOk = p.Model != null && eepromError == null;
            lastFirmware = firmware;
            lastLevels = levels;
            if (eepromError != null)
            {
                Log("Speicher (EEPROM) nicht lesbar: " + eepromError);
                Log("Diese Firmware sperrt den Zugriff über das Netzwerk. Der temporäre Reset geht trotzdem.");
            }
            foreach (var l in levels) Log(l.Item1 + ": " + l.Item2.ToString("0.00") + " %");
            if (status != null) foreach (var b in status.Boxes) Log("Tintenkissen " + b.Index + ": " + b.StateText);
            HideHint();
            RenderPads();
            SetBusy(false, "");   // Statusleiste zeigt jetzt das verbundene Geraet
            if (tempResetBtn.Enabled) tempResetBtn.Focus();
            BeginInvoke(new Action(() => pageReset.AutoScrollPosition = Point.Empty));
        }

        void RenderPads()
        {
            var t = Theme.Current;
            if (printer == null) return;
            padsTable.SuspendLayout();
            foreach (var c in padsTable.Controls.Cast<Control>().ToList()) c.Dispose();
            padsTable.Controls.Clear();
            padsTable.RowStyles.Clear();
            bool full = status != null && status.Boxes.Any(b => b.State >= 2);
            stateHeadline.Text = full ? "Tintenkissen voll – der Drucker sperrt deshalb" : status != null && status.Valid ? "Drucker meldet: " + status.StatusText : "";
            stateHeadline.ForeColor = full ? t.Bad : t.Text;
            stateHeadline.Visible = stateHeadline.Text.Length > 0;
            string message = status == null || !status.Valid ? "keine Statusmeldung" : status.ErrorCode >= 0 ? status.ErrorName : status.StatusText;
            deviceLabel.Text = "Meldung des Druckers: " + message;
            // Nicht doppelt anzeigen, wenn die Kopfzeile schon dasselbe sagt
            deviceLabel.Visible = !full && stateHeadline.Text.IndexOf(message, StringComparison.Ordinal) < 0;
            var sub = new List<string> { printer.Description };
            if (lastFirmware != null) sub.Add("Firmware " + lastFirmware);
            if (status != null && status.Serial != null) sub.Add("Seriennummer " + status.Serial);
            deviceSub.Text = string.Join("  ·  ", sub);
            ShowCard(stateCard, true);

            if (printer.Model == null)
            {
                ShowCard(lockedBanner, false);
                ShowHint(true, "Modell nicht getestet", "InkReset kennt den Speicheraufbau bisher nur für: " + string.Join(", ", PrinterModel.Known.Select(m => m.Name)) +
                    ". Der temporäre Reset ist Epsons eigene Funktion und braucht nur die Seriennummer; er ist hier aber ungetestet. Die Druckerinfos lassen sich abrufen.");
            }
            if (status != null)
                foreach (var b in status.Boxes)
                    AddPadRow("Tintenkissen " + b.Index, b.StateText, b.State >= 2 ? t.Bad : b.State == 1 ? t.Warn : t.Good,
                        b.ResetCount > 0 ? "bisher " + MaintenanceBox.ResetsText(b.ResetCount) : "");
            foreach (var l in lastLevels)
                AddPadRow(l.Item1, l.Item2.ToString("0.0") + " %", l.Item2 >= 100 ? t.Bad : l.Item2 >= 90 ? t.Warn : t.Good, "laut Speicher");
            padsTable.ResumeLayout();
            ShowCard(lockedBanner, printer.Model != null && !eepromOk);
            actionText.Text = ActionTextFor(printer.Model != null && eepromOk);
        }

        void AddPadRow(string name, string value, Color color, string extra)
        {
            var dot = new Label { Text = "●", AutoSize = true, ForeColor = color, Margin = new Padding(0, 5, 2, 0) };
            var label = new Label { Text = name, AutoSize = true, Margin = new Padding(0, 5, 18, 0) };
            var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            flow.Controls.Add(dot);
            flow.Controls.Add(label);
            var val = new Label { Text = value, AutoSize = true, ForeColor = color, Font = boldFont, Margin = new Padding(0, 5, 18, 0) };
            var ex = new Label { Text = extra, AutoSize = true, ForeColor = Theme.Current.SubText, Margin = new Padding(0, 5, 0, 0) };
            padsTable.Controls.Add(flow);
            padsTable.Controls.Add(val);
            padsTable.Controls.Add(ex);
        }

        // ------------------------------------------------------------ Temporärer Reset (rw)

        async Task TempResetAsync()
        {
            if (busy || printer == null || status == null || tempResetSent) return;
            bool dry = DryRun;
            string serial = status.SerialRaw, shown = status.Serial;
            if (dry)
            {
                byte[] payload = printer.TempResetPayload(serial);
                Log("PROBELAUF temporärer Reset:");
                Log("  Befehl „rw“ mit Modus 01 00 und SHA-1 der Seriennummer " + shown);
                Log("  Daten: " + BitConverter.ToString(payload).Replace("-", " "));
                Log("  Es wurde nichts gesendet.");
                ShowResult("Probelauf beendet – nichts gesendet", "Der temporäre Reset würde den Befehl „rw“ mit der Seriennummer " + shown +
                    " an " + printer.Snmp.Target + " senden. Zum Ausführen den Haken bei „Probelauf“ entfernen und die Schaltfläche erneut drücken. Details stehen im Protokoll.");
                return;
            }
            string untested = printer.Model == null ? "Achtung: Dieses Modell ist mit InkReset nicht getestet.\n\n" : "";
            if (!Confirm(untested + "Epsons eingebauten temporären Reset jetzt ausführen?\n\n" + TargetText() + "\n\n" +
                         "Der Drucker druckt danach wieder, bis er ausgeschaltet wird. Epson begrenzt eventuell, wie oft das geht.\n\n" +
                         "Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.")) return;
            int before = status.Boxes.Sum(b => Math.Max(0, b.ResetCount));
            var target = printer;
            PrinterStatus after = null, ignored;
            string beforeText = null, afterText = null;
            bool sent = false, withCounters = eepromOk;
            tempResetSent = true;   // auch bei Fehler oder unklarem Ausgang nicht direkt erneut senden
            bool ok = await Run("Temporärer Reset", () =>
            {
                beforeText = Snapshot(target, withCounters, out ignored);   // vor der Geraetepruefung: kein Abstand zum Senden
                target.CheckSameDevice(serial);
                Log("Sende temporären Reset (einmalig, ohne Wiederholung) …");
                sent = true;
                bool unclear = false;
                try
                {
                    target.TempReset(serial);
                    Log("Der Drucker hat den Reset bestätigt.");
                }
                catch (TempResetUnclearException) { unclear = true; throw; }
                // Nach „keine Antwort“ nicht noch einmal warten: die Meldung „unklar, nicht wiederholen“ soll sofort kommen
                finally { afterText = unclear ? "Nicht gelesen: Der Drucker hat nicht geantwortet. Nach „Neu verbinden“ zeigt die Übersicht den aktuellen Stand." : Snapshot(target, withCounters, out after); }
                if (after == null) Log("Status danach nicht lesbar.");
            });
            UpdateButtons();
            string addr = target.Snmp.Target, dev = target.Description, answer = sent ? target.LastReply ?? "(keine)" : "(nicht gesendet)";
            if (!ok)
            {
                await RecordHistory("Temporärer Reset", lastException is TempResetUnclearException ? "unklar" : "fehlgeschlagen", dev, addr, shown, lastError,
                                    answer, beforeText, afterText);
                return;
            }
            await RecordHistory("Temporärer Reset", "bestätigt", dev, addr, shown,
                "Reset-Zähler vorher " + before + (after != null && after.Valid ? ", danach " + after.Boxes.Sum(b => Math.Max(0, b.ResetCount)) + "; Kissen " +
                string.Join(", ", after.Boxes.Select(b => b.StateText)) : ""), answer, beforeText, afterText);
            if (after != null && after.Valid && printer == target)
            {
                status = after;
                RenderPads();
                int now = after.Boxes.Sum(b => Math.Max(0, b.ResetCount));
                Log("Reset-Zähler vorher " + before + ", jetzt " + now + "; Kissen: " + string.Join(", ", after.Boxes.Select(b => b.StateText)));
                if (now <= before) Log("Hinweis: Der Reset-Zähler hat sich nicht erhöht. Klicke später auf „Neu verbinden“, um den Zustand erneut zu lesen.");
            }
            ShowResult("Reset bestätigt – Drucker eingeschaltet lassen", "Der Drucker hat den temporären Reset bestätigt und sollte wieder drucken. " +
                "Laut epson_print_conf gilt er nur bis zum nächsten Ausschalten; danach sperrt der Drucker wieder und du kannst den Reset erneut ausführen. " +
                "Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.");
        }

        // ------------------------------------------------------------ Dauerhafter Reset (EEPROM)

        async Task FullResetAsync()
        {
            if (busy || printer == null || printer.Model == null || status == null) return;
            bool dry = DryRun;
            string serial = status.Serial, serialRaw = status.SerialRaw;
            var target = printer;   // Ziel festhalten: ein Neu-Verbinden aendert es nicht mehr
            if (!dry && !Confirm("Die Zähler im Druckerspeicher jetzt dauerhaft zurücksetzen?\n\n" + TargetText() + "\n\n" +
                                 "Vorher wird automatisch ein Backup in " + DataFolder.ForReading() + " gespeichert.\n\n" +
                                 "Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.")) return;
            if (target != printer) return;
            writing = !dry;
            bool ok;
            string beforeText = null, afterText = null, backupName = null;
            PrinterStatus ignored;
            bool withCounters = eepromOk;
            var replies = new List<string>();
            try
            {
                ok = await Run("Zurücksetzen", () =>
                {
                    var model = target.Model;
                    if (!dry) { beforeText = Snapshot(target, withCounters, out ignored); target.CheckSameDevice(serialRaw); }
                    var current = new Dictionary<int, byte>();
                    foreach (int a in model.BackupAddresses()) current[a] = target.ReadByte(a);
                    if (dry)
                    {
                        Log("PROBELAUF dauerhafter Reset, " + model.ResetValues.Count + " Bytes:");
                        foreach (var kv in model.ResetValues)
                            Log(string.Format("  Adresse {0,4}: jetzt {1,3}, würde {2,3} schreiben{3}", kv.Key, current[kv.Key], kv.Value, current[kv.Key] == kv.Value ? " (unverändert)" : ""));
                        Log("  Es wurde nichts geschrieben.");
                        return;
                    }
                    string file = Backup.Save(DataFolder.ForWriting(), target, serial, current, "vor dauerhaftem Reset");
                    backupName = Path.GetFileName(file);
                    Log("Backup gespeichert: " + file);
                    bool unclear = false;
                    try { WriteAll(target, serialRaw, model.ResetValues.Select(kv => Tuple.Create(kv.Key, kv.Value, current[kv.Key])).ToList(), file, replies); }
                    catch (WriteUnclearException) { unclear = true; throw; }
                    finally { afterText = unclear ? "Nicht gelesen: Der Drucker hat nicht geantwortet. Nach „Neu verbinden“ zeigt die Übersicht den aktuellen Stand." : Snapshot(target, withCounters, out ignored); }
                    Log("Fertig.");
                });
            }
            finally { writing = false; }
            if (ok && dry) ShowResult("Probelauf beendet – nichts geschrieben", "Im Protokoll steht, welche Bytes der dauerhafte Reset ändern würde. Zum Ausführen den Haken bei „Probelauf“ entfernen.");
            if (!dry) await RecordHistory("Dauerhafter Reset", ok ? "erledigt" : lastException is WriteUnclearException ? "unklar" : "fehlgeschlagen",
                                    target.Description, target.Snmp.Target, serial,
                                    ok ? target.Model.ResetValues.Count + " Bytes geschrieben und zurückgelesen, Backup vorher: " + backupName : lastError,
                                    string.Join("\n", replies), beforeText, afterText);
            if (!dry) await RefreshAfterWrite(target);
            if (ok && !dry) ShowResult("Zähler zurückgesetzt", "Schalte den Drucker jetzt aus und wieder ein und klicke danach auf „Neu verbinden“.");
        }

        async Task RestoreAsync()
        {
            if (busy || printer == null || printer.Model == null || status == null) return;
            var target = printer;
            string serial = status.Serial, serialRaw = status.SerialRaw;
            string file;
            using (var dlg = new OpenFileDialog { InitialDirectory = DataFolder.ForReading(), Filter = "InkReset-Backup (*.txt)|*.txt", Title = "Backup auswählen" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            Backup.Data data;
            try { data = Backup.Load(file, target.Model.BackupAddresses()); }
            catch (Exception ex) { Log("Backup nicht verwendbar: " + ex.Message); ShowHint(true, "Backup nicht verwendbar", ex.Message); return; }
            string problem = data.Model != target.Model.Name ? "Das Backup gehört zu Modell " + (data.Model ?? "?") + ", verbunden ist " + target.Model.Name + "."
                           : data.Serial != serial ? "Das Backup stammt von einem anderen Gerät (Seriennummer " + (data.Serial ?? "?") + ", verbunden ist " + (serial ?? "?") + ")."
                           : null;
            if (problem != null)
            {
                Log(problem + " Abgebrochen.");
                ShowHint(true, "Backup passt nicht", problem + " Es wurde nichts geschrieben.");
                return;
            }

            // Erst lesen, was jetzt im Speicher steht, damit Bestaetigung und Probelauf die echten Aenderungen zeigen
            var current = new Dictionary<int, byte>();
            if (!await Run("Backup prüfen", () => { foreach (var a in data.Values.Keys) current[a] = target.ReadByte(a); })) return;
            var changes = data.Values.Where(kv => current[kv.Key] != kv.Value).Select(kv => Tuple.Create(kv.Key, kv.Value, current[kv.Key])).ToList();
            bool dry = DryRun;
            Log((dry ? "PROBELAUF " : "") + "Wiederherstellen aus " + Path.GetFileName(file) + ": " + changes.Count + " von " + data.Values.Count + " Bytes ändern sich.");
            foreach (var c in changes) Log(string.Format("  Adresse {0,4}: jetzt {1,3}, Backup {2,3}", c.Item1, c.Item3, c.Item2));
            if (changes.Count == 0) { Log("  Nichts zu tun."); ShowResult("Nichts zu tun", "Der Speicher enthält bereits die Werte aus dem Backup."); return; }
            if (dry) { Log("  Es wurde nichts geschrieben."); ShowResult("Probelauf beendet – nichts geschrieben", changes.Count + " Bytes würden sich ändern, Details im Protokoll."); return; }
            // Die Aenderungen stehen im Dialog selbst, nicht nur im eingeklappten Protokoll
            string list = string.Join("\n", changes.Select(c => string.Format("  Adresse {0}: {1} → {2}", c.Item1, c.Item3, c.Item2)));
            if (!Confirm("Backup " + Path.GetFileName(file) + " zurückschreiben?\n\n" + TargetText() + "\n\nÄnderungen:\n" + list +
                         "\n\nDer jetzige Stand wird vorher gesichert.")) return;
            if (target != printer) return;
            writing = true;
            bool ok;
            string beforeText = null, afterText = null, snapName = null;
            PrinterStatus ignored;
            bool withCounters = eepromOk;
            var replies = new List<string>();
            try
            {
                ok = await Run("Wiederherstellen", () =>
                {
                    beforeText = Snapshot(target, withCounters, out ignored);
                    target.CheckSameDevice(serialRaw);
                    // Hat sich seit der Bestaetigung etwas geaendert (z.B. durch Drucken), lieber abbrechen
                    foreach (var a in current.Keys.ToList())
                        if (target.ReadByte(a) != current[a])
                            throw new IOException("Der Speicher hat sich seit der Prüfung geändert (Adresse " + a + "). Es wurde nichts geschrieben. Bitte erneut versuchen.");
                    string snap = Backup.Save(DataFolder.ForWriting(), target, serial, current, "vor Wiederherstellung von " + Path.GetFileName(file));
                    snapName = Path.GetFileName(snap);
                    Log("Jetziger Stand gesichert: " + snap);
                    bool unclear = false;
                    try { WriteAll(target, serialRaw, changes, snap, replies); }
                    catch (WriteUnclearException) { unclear = true; throw; }
                    finally { afterText = unclear ? "Nicht gelesen: Der Drucker hat nicht geantwortet. Nach „Neu verbinden“ zeigt die Übersicht den aktuellen Stand." : Snapshot(target, withCounters, out ignored); }
                    Log("Backup wiederhergestellt.");
                });
            }
            finally { writing = false; }
            await RecordHistory("Backup wiederhergestellt", ok ? "erledigt" : lastException is WriteUnclearException ? "unklar" : "fehlgeschlagen",
                          target.Description, target.Snmp.Target, serial,
                          ok ? changes.Count + " Bytes aus " + Path.GetFileName(file) + " geschrieben und zurückgelesen, Stand vorher: " + snapName : lastError,
                          string.Join("\n", replies), beforeText, afterText);
            await RefreshAfterWrite(target);
            if (ok) ShowResult("Backup wiederhergestellt", "Schalte den Drucker aus und wieder ein und klicke danach auf „Neu verbinden“.");
        }

        // Liest nach einem Schreibvorgang Status und Zaehler neu, damit die Anzeige stimmt (auch nach einem Abbruch)
        async Task RefreshAfterWrite(EpsonPrinter target)
        {
            if (IsDisposed || target == null || target != printer) return;
            PrinterStatus st = null;
            var levels = new List<Tuple<string, double>>();
            SetBusy(true, "Zustand neu lesen");
            try
            {
                await Task.Run(() =>
                {
                    st = target.ReadStatus();
                    foreach (var c in target.Model.Counters) levels.Add(Tuple.Create(c.Name, target.ReadPercent(c)));
                });
            }
            catch (Exception ex) { Log("Zustand nach dem Schreiben nicht lesbar: " + ex.Message); }
            finally { if (!IsDisposed) SetBusy(false, ""); }
            if (IsDisposed || target != printer) return;
            if (st != null && st.Valid) status = st;
            if (levels.Count == target.Model.Counters.Length) lastLevels = levels;
            RenderPads();
        }

        // Schreibt (Adresse, neuer Wert, alter Wert) der Reihe nach auf das festgehaltene Geraet und prueft vor jedem Byte,
        // ob noch dasselbe Geraet antwortet. Bricht es mittendrin ab, sagt die Meldung, wie es zurueckgeht.
        void WriteAll(EpsonPrinter target, string serialRaw, List<Tuple<int, byte, byte>> writes, string backupFile, List<string> replies)
        {
            int done = 0;
            bool sending = false;
            try
            {
                foreach (var w in writes)
                {
                    sending = false;
                    target.CheckSameDevice(serialRaw);
                    sending = true;
                    target.LastReply = null;
                    try { target.WriteByte(w.Item1, w.Item2); }
                    catch (Exception ex)
                    {
                        replies.Add(ex is WriteNotAppliedException
                            ? string.Format("Adresse {0}: {1} → {2} nicht übernommen. Antwort: {3}", w.Item1, w.Item3, w.Item2, target.LastReply ?? "(keine)")
                            : string.Format("Adresse {0}: {1} → {2} Ausgang unklar (keine Antwort oder Zurücklesen gescheitert). Letzte Antwort: {3}",
                                            w.Item1, w.Item3, w.Item2, target.LastReply ?? "(keine)"));
                        throw;
                    }
                    replies.Add(string.Format("Adresse {0}: {1} → {2} zurückgelesen. Antwort: {3}", w.Item1, w.Item3, w.Item2, (target.LastReply ?? "").Split('\n')[0]));
                    done++;
                    Log(string.Format("  Adresse {0,4}: {1,3} → {2,3} geprüft", w.Item1, w.Item3, w.Item2));
                }
            }
            catch (Exception ex)
            {
                string next = "";
                if (done < writes.Count)
                {
                    int a = writes[done].Item1;
                    next = !sending ? " Adresse " + a + " wurde nicht mehr geschrieben."
                         : ex is WriteNotAppliedException ? " Adresse " + a + " hat den neuen Wert nicht übernommen."
                         : " Ob Adresse " + a + " noch geschrieben wurde, ist unklar.";
                }
                string msg = ex.Message + "\n\nAbgebrochen nach " + done + " von " + writes.Count + " Bytes." + next +
                             " Den vorherigen Stand kannst du mit „Backup wiederherstellen“ und der Datei " + Path.GetFileName(backupFile) + " zurückschreiben.";
                if (sending && !(ex is WriteNotAppliedException)) throw new WriteUnclearException(msg, ex);
                throw new IOException(msg, ex);
            }
        }

        // ------------------------------------------------------------ Druckerinfos

        async Task LoadInfoAsync()
        {
            if (busy) return;
            string host = SelectedHost();
            if (host == null) { MessageBox.Show(this, "Bitte oben zuerst einen Drucker auswählen oder eine IP-Adresse eintragen.", "Kein Drucker gewählt", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            List<InfoSection> info = null;
            infoRefreshBtn.Text = "Rufe ab …";
            bool ok = await Run("Druckerinfos abrufen", () =>
            {
                // USB: die bestehende Verbindung nutzen, sonst eine neue oeffnen (nur lesen)
                var p = host == UsbHost && printer != null && printer.Snmp == usbLink && usbLink != null ? printer
                      : host == UsbHost ? new EpsonPrinter(OpenUsb()) : new EpsonPrinter(host);
                p.Connect();
                info = p.CollectInfo();
            });
            infoRefreshBtn.Text = "Infos abrufen";
            if (!ok || info == null) return;
            lastInfo = info;
            infoEmpty.Visible = false;
            infoList.BeginUpdate();
            infoList.Items.Clear();
            foreach (var sec in info)
            {
                infoList.Items.Add(new ListViewItem(new[] { sec.Title, "" }) { Tag = "section" });
                foreach (var kv in sec.Items) infoList.Items.Add(new ListViewItem(new[] { kv.Key, kv.Value }));
            }
            infoList.EndUpdate();
            FitInfoColumns();
            BeginInvoke(new Action(FitInfoColumns));   // erst jetzt ist die senkrechte Bildlaufleiste da
            Log("Druckerinfos abgerufen (" + info.Sum(s => s.Items.Count) + " Werte).");
            UpdateButtons();
        }

        // Zweite Spalte fuellt den Rest, ohne eine waagerechte Bildlaufleiste auszuloesen
        void FitInfoColumns()
        {
            infoList.Columns[1].Width = Math.Max(200, infoList.ClientSize.Width - infoList.Columns[0].Width - 1);
        }

        void CopyText(string text, string done)
        {
            try { Clipboard.SetText(text); SetStatus(done); }
            catch (Exception ex) { SetStatus("Kopieren fehlgeschlagen: " + ex.Message); }
        }

        void SaveInfo()
        {
            if (lastInfo == null) return;
            using (var dlg = new SaveFileDialog { Filter = "Textdatei (*.txt)|*.txt", FileName = "druckerinfos-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt", Title = "Druckerinfos speichern" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, "InkReset – Druckerinfos vom " + DateTime.Now.ToString("g") + Environment.NewLine + Environment.NewLine + InfoSection.ToText(lastInfo));
                    SetStatus("Gespeichert: " + dlg.FileName);
                }
                catch (Exception ex) { SetStatus("Speichern fehlgeschlagen: " + ex.Message); }
            }
        }

        void DrawInfoHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            var t = Theme.Current;
            using (var b = new SolidBrush(t.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var p = new Pen(t.Border)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            int dx = e.ColumnIndex == 0 ? 10 : 6;
            var r = new Rectangle(e.Bounds.X + dx, e.Bounds.Y, e.Bounds.Width - dx, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Font, r, t.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        void DrawInfoSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            var t = Theme.Current;
            bool section = "section".Equals(e.Item.Tag);
            Color back = e.Item.Selected ? Theme.Blend(t.Surface, t.Accent, 0.25) : section ? Theme.Blend(t.Surface, t.Text, 0.05) : t.Surface;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            if (section && e.ColumnIndex == 0)
            {
                var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, infoList.ClientSize.Width, e.Bounds.Height);
                using (var f = new Font(Font, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, e.SubItem.Text, f, r, t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                return;
            }
            if (section) return;
            var rr = new Rectangle(e.Bounds.X + (e.ColumnIndex == 0 ? 22 : 6), e.Bounds.Y, e.Bounds.Width - 28, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, rr, e.ColumnIndex == 0 ? t.SubText : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
