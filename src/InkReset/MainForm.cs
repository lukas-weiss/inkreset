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
        readonly Label appSub = new Label { Text = Lang.T("Tintenkissen-Zähler von Epson-Druckern auslesen und zurücksetzen", "Read and reset the ink pad counters of Epson printers"), AutoSize = true, Margin = new Padding(1, 2, 0, 0) };
        readonly ComboBox printerBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 400, Margin = new Padding(0, 7, 8, 0) };
        readonly FlatButton searchBtn = new FlatButton { Text = Lang.T("Im Netz suchen", "Search network"), Glyph = "" };
        readonly FlatButton connectBtn = new FlatButton { Text = Lang.T("Verbinden", "Connect"), Primary = true, Glyph = "" };
        // Zeigt die andere Sprache an, in die gewechselt wird
        readonly FlatButton langBtn = new FlatButton { Text = Lang.English ? "Deutsch" : "English", Glyph = "\uE774", AccessibleName = Lang.English ? "Deutsch – Sprache wechseln" : "English – change language" };
        readonly List<Control> centered = new List<Control>();   // Leisten und Seiten, deren Inhalt bei breiten Fenstern mittig steht
        bool restartForLanguage;

        // Was ein Sprachwechsel in das neu aufgebaute Fenster mitnimmt
        static Rectangle carryBounds;
        static FormWindowState carryState;
        static string carryPrinter, carryPage;
        readonly NavButton navReset = new NavButton { Text = Lang.T("Übersicht & Reset", "Overview & reset") };
        readonly NavButton navInfo = new NavButton { Text = Lang.T("Druckerinfos", "Printer info") };
        readonly NavButton navHistory = new NavButton { Text = Lang.T("Verlauf", "History") };
        readonly NavButton navHelp = new NavButton { Text = Lang.T("Hilfe", "Help") };
        readonly Panel pageHost = new Panel { Dock = DockStyle.Fill };
        readonly Panel pageReset = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 12, 20, 16) };
        readonly Panel pageInfo = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };
        readonly Panel pageHelp = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };
        readonly Panel pageHistory = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };

        // Seite Verlauf
        readonly ListView historyList = new ListView { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, MultiSelect = true, OwnerDraw = true, ShowItemToolTips = true };
        readonly FlatButton historyRefreshBtn = new FlatButton { Text = Lang.T("Aktualisieren", "Refresh"), Glyph = "\uE72C" };
        readonly FlatButton historyCopyBtn = new FlatButton { Text = Lang.T("Alle kopieren", "Copy all"), Glyph = "\uE8C8", Enabled = false };
        readonly FlatButton historyFolderBtn = new FlatButton { Text = Lang.T("Ordner öffnen", "Open folder"), Glyph = "\uE838" };
        readonly Label historyNote = new WrapLabel { Margin = new Padding(0, 0, 0, 10), UseMnemonic = false };
        readonly Label historyEmpty = new WrapLabel { Dock = DockStyle.Top, Margin = new Padding(0) };
        List<HistoryEntry> historyEntries = new List<HistoryEntry>();
        int historyLoads;
        bool historyRefitPending;
        string historyWarning;   // wird an die naechste Ergebnis- oder Fehlermeldung angehaengt
        bool openLatestPending;
        readonly ToolTip tips = new ToolTip();
        const int HistoryLimit = 1000;
        readonly Label statusText = new Label { AutoSize = true, Text = Lang.T("Bereit", "Ready"), Margin = new Padding(0, 4, 10, 0) };
        readonly ProgressBar busyBar = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = 120, Height = 8, Visible = false, Margin = new Padding(0, 8, 0, 0) };

        // Seite Übersicht & Reset
        readonly Banner hintBanner = new Banner { Dock = DockStyle.Top };
        readonly Card stateCard = new Card { Dock = DockStyle.Top, AutoSize = true, Visible = false };
        readonly Label deviceLabel = new WrapLabel { Margin = new Padding(0) };
        readonly TableLayoutPanel padsTable = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        readonly Banner lockedBanner = new Banner { Dock = DockStyle.Top, Visible = false };
        readonly Card actionCard = new Card { Dock = DockStyle.Top, AutoSize = true };
        readonly CheckBox dryRunBox = new CheckBox { Text = Lang.T("Probelauf – nichts an den Drucker senden", "Dry run – send nothing to the printer"), Checked = true, AutoSize = true, Margin = new Padding(0, 10, 0, 2) };
        readonly Label dryRunWarn = new WrapLabel { Text = Lang.T("Probelauf aus: Der nächste Klick sendet wirklich an den Drucker.", "Dry run off: the next click really sends to the printer."), Visible = false, Margin = new Padding(0, 0, 0, 6) };
        readonly Label stateHeadline = new WrapLabel { Margin = new Padding(0, 2, 0, 4) };
        readonly Label deviceSub = new WrapLabel { Margin = new Padding(0, 2, 0, 0) };
        readonly FlatButton logToggleBtn = new FlatButton { Text = Lang.T("Einblenden", "Show") };
        readonly Dictionary<Control, Panel> slots = new Dictionary<Control, Panel>();
        bool logOpen, tempResetSent;
        Font titleFont, headingFont, semiboldFont, boldFont, logFont;
        readonly FlatButton tempResetBtn = new FlatButton { Text = Lang.T("Temporärer Reset", "Temporary reset"), Primary = true, Enabled = false };
        readonly FlatButton fullResetBtn = new FlatButton { Text = Lang.T("Dauerhafter Reset", "Permanent reset"), Enabled = false };
        readonly FlatButton restoreBtn = new FlatButton { Text = Lang.T("Backup wiederherstellen …", "Restore backup …"), Enabled = false };
        readonly Label actionHint = new WrapLabel { Margin = new Padding(0, 6, 0, 0) };
        readonly Label buttonsHint = new WrapLabel { Margin = new Padding(0, 2, 0, 4) };   // warum der temporaere Reset gerade gesperrt ist
        readonly Label resultTitle = new WrapLabel { Visible = false, Margin = new Padding(0, 10, 0, 2) };
        readonly Label resultBody = new WrapLabel { Visible = false, Margin = new Padding(0, 0, 0, 4) };
        bool writing;           // waehrend ein Schreibvorgang laeuft, darf das Fenster nicht zugehen
        string busyWhat = "";
        readonly Label actionText = new WrapLabel { Margin = new Padding(0, 0, 0, 4) };
        readonly Label infoEmpty = new WrapLabel { Text = Lang.T("Noch nichts abgerufen. Wähle oben einen Drucker und klicke auf „Infos abrufen“.", "Nothing loaded yet. Choose a printer above and click “Get info”."), Margin = new Padding(0, 0, 0, 12) };
        string connectedHost;
        readonly Card logCard = new Card { Dock = DockStyle.Top, Height = 60 };
        readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, WordWrap = true };
        readonly FlatButton copyLogBtn = new FlatButton { Text = Lang.T("Kopieren", "Copy"), Glyph = "" };
        readonly FlatButton historyBtn = new FlatButton { Text = Lang.T("Zum Verlauf", "Go to history"), Glyph = "\uE81C" };
        string lastError;
        Exception lastException;
        IUsbLink usbLink;                 // offene USB-Verbindung, gehoert zum verbundenen Drucker
        const string UsbHost = "usb";
        SimulatedPrinter simulator;       // nur mit --fake-printer

        // Seite Druckerinfos
        readonly ListView infoList = new ListView { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, OwnerDraw = true, MultiSelect = true };
        readonly FlatButton infoRefreshBtn = new FlatButton { Text = Lang.T("Infos abrufen", "Get info"), Primary = true, Glyph = "" };
        readonly FlatButton infoCopyBtn = new FlatButton { Text = Lang.T("Kopieren", "Copy"), Glyph = "", Enabled = false };
        readonly FlatButton infoSaveBtn = new FlatButton { Text = Lang.T("Speichern …", "Save …"), Glyph = "", Enabled = false };
        readonly Label infoNote = new WrapLabel { Margin = new Padding(0, 0, 0, 8) };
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
            public override string ToString() { return Ip == UsbHost || Ip == SimulatedPrinter.Host ? Name + "  (" + Source + ")" : Name + "  ·  " + Ip + "  (" + Source + ")"; }
        }

        [STAThread]
        static void Main(string[] args)
        {
            // Visual Styles, Textdarstellung und DPI-Modus aus InkReset.csproj (ApplicationVisualStyles, ApplicationHighDpiMode)
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
                MessageBox.Show(Lang.T("Unerwarteter Fehler: ", "Unexpected error: ") + e.Exception.Message, "InkReset", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Lang.Init(args);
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
            // Ein Sprachwechsel baut das Fenster neu auf, weil alle Texte beim Aufbau gesetzt werden
            while (true)
            {
                var form = new MainForm(args);
                Application.Run(form);
                if (!form.restartForLanguage) break;
            }
        }

        void SwitchLanguage()
        {
            if (busy || writing) return;
            Lang.English = !Lang.English;
            Lang.Save(Lang.English);
            carryState = WindowState;
            carryBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            carryPrinter = printerBox.Text;
            carryPage = CurrentPage == navInfo ? "info" : CurrentPage == navHistory ? "history" : CurrentPage == navHelp ? "help" : null;
            restartForLanguage = true;
            Close();
        }

        public MainForm(string[] args)
        {
            startArgs = args;
            themeForced = args.Contains("--theme");
            Text = "InkReset";
            // --fake-printer [locked]: nachgebauter Drucker statt echter Geraete, Daten in einem eigenen Temp-Ordner
            if (args.Contains("--fake-printer"))
            {
                simulator = new SimulatedPrinter { Locked = args.Contains("locked") };
                DataFolder.Override = Path.Combine(Path.GetTempPath(), "InkReset-Simulator");
                Text = "InkReset – Simulator";
            }
            Font = new Font("Segoe UI", 10.5f);
            titleFont = new Font("Segoe UI Semibold", 20f);
            headingFont = new Font("Segoe UI Semibold", 12f);
            semiboldFont = new Font("Segoe UI Semibold", Font.Size);
            boldFont = new Font(Font, FontStyle.Bold);
            logFont = new Font("Consolas", Font.Size - 0.75f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(960, 820);
            MinimumSize = new Size(800, 600);
            Resize += (s, e) => CenterContent();
            Load += (s, e) =>
            {
                CenterContent();
                Rectangle area = Screen.FromControl(this).WorkingArea;
                if (Height > area.Height) Height = area.Height;
                if (Width > area.Width) Width = area.Width;
                if (logCard.Height > 0) { logOpen = !logOpen; ToggleLog(); }   // Protokollhoehe einmal skaliert berechnen
            };
            StartPosition = FormStartPosition.CenterScreen;
            if (!carryBounds.IsEmpty)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = carryBounds;
                WindowState = carryState;
                carryBounds = Rectangle.Empty;
            }
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            try { logo.Image = new Icon(Icon, 48, 48).ToBitmap(); } catch { }

            BuildLayout();
            WireEvents();
            ApplyTheme();
            SelectPage(navReset);
            ShowHint(false, Lang.T("Noch nicht verbunden", "Not connected yet"), Lang.T("Wähle oben deinen Drucker aus oder trage seine IP-Adresse ein und klicke auf „Verbinden“. Dabei wird nur gelesen.", "Choose your printer above or type its IP address and click “Connect”. This only reads."));
            UpdateButtons();
        }

        // ------------------------------------------------------------ Aufbau

        void BuildLayout()
        {
            var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(20, 16, 20, 4) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var titles = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            titles.Controls.Add(appTitle);
            titles.Controls.Add(appSub);
            subLabels.Add(appSub);
            header.Controls.Add(logo, 0, 0);
            header.Controls.Add(titles, 1, 0);
            langBtn.Margin = new Padding(8, 4, 0, 0);
            langBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tips.SetToolTip(langBtn, Lang.English ? "Oberfläche auf Deutsch umstellen" : "Switch the interface to English");
            header.Controls.Add(langBtn, 2, 0);

            var printerRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(20, 10, 20, 4) };
            printerRow.Controls.Add(new Label { Text = Lang.T("Drucker:", "Printer:"), AutoSize = true, Margin = new Padding(0, 9, 8, 0) });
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

            centered.AddRange(new Control[] { header, printerRow, nav, statusBar, pageReset, pageInfo, pageHistory, pageHelp });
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
            s.Controls.Add(Heading(Lang.T("Zustand", "State")));
            s.Controls.Add(stateHeadline);
            s.Controls.Add(deviceLabel);
            s.Controls.Add(deviceSub);
            subLabels.Add(deviceSub);
            s.Controls.Add(padsTable);
            stateCard.Controls.Add(s);
            cards.Add(stateCard);

            var a = Stack();
            a.Controls.Add(Heading("Reset"));
            actionText.Text = Messages.ActionText(false);
            subLabels.Add(actionText);
            a.Controls.Add(actionText);
            actionHint.Text = Lang.T("⚠  Ein Reset leert die Tintenkissen nicht. Tausche sie oder leite das Abwasser in eine externe Flasche, sonst kann Tinte auslaufen.", "⚠  A reset does not empty the ink pads. Replace them or route the waste ink into an external bottle, otherwise ink can leak.");
            a.Controls.Add(actionHint);
            a.Controls.Add(dryRunBox);
            a.Controls.Add(dryRunWarn);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
            foreach (var b in new[] { tempResetBtn, fullResetBtn, restoreBtn }) { b.Margin = new Padding(0, 0, 8, 4); row.Controls.Add(b); }
            a.Controls.Add(row);
            subLabels.Add(buttonsHint);
            a.Controls.Add(buttonsHint);
            a.Controls.Add(resultTitle);
            a.Controls.Add(resultBody);
            actionCard.Controls.Add(a);
            cards.Add(actionCard);

            var logHead = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Margin = new Padding(0) };
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var lh = Heading(Lang.T("Protokoll (Details)", "Log (details)"));
            lh.Margin = new Padding(0, 6, 0, 0);
            logHead.Controls.Add(lh, 0, 0);
            copyLogBtn.Margin = new Padding(0, 0, 8, 6);
            logToggleBtn.Margin = new Padding(0, 0, 0, 6);
            historyBtn.Margin = new Padding(0, 0, 8, 6);
            tips.SetToolTip(historyBtn, Lang.T("Alle bisherigen Resets und Wiederherstellungen, dauerhaft gespeichert", "All resets and restores so far, stored permanently"));
            logHead.Controls.Add(historyBtn, 1, 0);
            logHead.Controls.Add(copyLogBtn, 2, 0);
            logHead.Controls.Add(logToggleBtn, 3, 0);
            log.Visible = false;
            logCard.Controls.Add(log);
            logCard.Controls.Add(logHead);
            cards.Add(logCard);

            lockedBanner.Title.Text = HelpContent.LockedTitle;
            lockedBanner.Body.Text = HelpContent.LockedText;
            lockedBanner.Link.Text = Lang.T("Warum? – Hilfe", "Why? – Help");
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

        // Bei sehr breiten Fenstern steht der Inhalt mittig mit begrenzter Breite (lange Zeilen lesen sich schlecht)
        void CenterContent()
        {
            int max = Font.Height * 60, side = Math.Max(20, (ClientSize.Width - max) / 2);
            foreach (var c in centered)
            {
                int left = c.Padding.Left == c.Padding.Right ? side : side - (c.Padding.Right - c.Padding.Left);
                if (c.Padding.Left != left || c.Padding.Right != side) c.Padding = new Padding(left, c.Padding.Top, side, c.Padding.Bottom);
            }
        }

        void ToggleLog()
        {
            logOpen = !logOpen;
            log.Visible = logOpen;
            // Hoehe aus dem Inhalt statt fester Pixel, damit es bei 125/150 % Skalierung passt
            int head = logCard.Controls.OfType<TableLayoutPanel>().First().GetPreferredSize(Size.Empty).Height;
            logCard.Height = logCard.Padding.Vertical + head + (logOpen ? Font.Height * 14 : 0) + 2;
            logToggleBtn.Text = logOpen ? Lang.T("Ausblenden", "Hide") : Lang.T("Einblenden", "Show");
            if (logOpen) { log.SelectionStart = log.TextLength; log.ScrollToCaret(); pageReset.ScrollControlIntoView(slots[logCard]); }
        }

        void BuildInfoPage()
        {
            var top = Stack();
            top.Controls.Add(Heading(Lang.T("Was der Drucker über sich meldet", "What the printer reports about itself")));
            infoNote.Text = Lang.T("Es wird nur gelesen, nichts verändert. Die Tintenstände sind Schätzungen des Druckers. EcoTank-Modelle messen den Füllstand nicht.", "This only reads and changes nothing. Ink levels are the printer's estimates. EcoTank models do not measure the fill level.");
            subLabels.Add(infoNote);
            top.Controls.Add(infoNote);
            subLabels.Add(infoEmpty);
            top.Controls.Add(infoEmpty);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
            foreach (var b in new[] { infoRefreshBtn, infoCopyBtn, infoSaveBtn }) { b.Margin = new Padding(0, 0, 8, 0); row.Controls.Add(b); }
            top.Controls.Add(row);

            infoList.Columns.Add(Lang.T("Eigenschaft", "Property"), 200);
            infoList.Columns.Add(Lang.T("Wert", "Value"), 200);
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
            top.Controls.Add(Heading(Lang.T("Was InkReset am Drucker ausgeführt hat", "What InkReset has done on the printer")));
            historyNote.Text = Lang.T("Hier steht jeder echte Reset und jede Wiederherstellung mit Ergebnis. Doppelklick auf einen Eintrag zeigt alle Details. ", "Every real reset and restore is listed here with its result. Double-click an entry to see all details. ") +
                               Lang.T("Wie oft der temporäre Reset schon lief, zählt der Drucker selbst; das siehst du nach dem Verbinden unter „Übersicht & Reset“.", "The printer itself counts how often the temporary reset has run; you see that after connecting under “Overview & reset”.");
            subLabels.Add(historyNote);
            top.Controls.Add(historyNote);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
            foreach (var b in new[] { historyRefreshBtn, historyCopyBtn, historyFolderBtn }) { b.Margin = new Padding(0, 0, 8, 0); row.Controls.Add(b); }
            top.Controls.Add(row);

            foreach (var h in new[] { Lang.T("Zeit", "Time"), Lang.T("Aktion", "Action"), Lang.T("Ergebnis", "Result"), "Details" })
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
            if (folder != null) tips.SetToolTip(historyFolderBtn, Lang.T("Öffnet ", "Opens ") + folder);
            historyEntries = entries ?? new List<HistoryEntry>();
            historyList.BeginUpdate();
            historyList.Items.Clear();
            foreach (var e in historyEntries)
                historyList.Items.Add(new ListViewItem(new[] { e.Time, History.Show(e.Action) + (e.Backfilled ? Lang.T(" · nachgetragen", " · added later") : ""), History.Show(e.Result), e.Details })
                { Tag = e, ToolTipText = e.Backfilled ? Lang.T("Nachgetragen am ", "Added later on ") + e.Recorded + ". " + e.Details : e.Details });
            FitHistoryColumns();
            historyList.EndUpdate();
            historyEmpty.Text = error != null ? Lang.T("Der Verlauf ist nicht lesbar: ", "The history cannot be read: ") + error
                : Lang.T("Noch keine Einträge. Sobald du einen Reset oder eine Wiederherstellung wirklich ausführst (also ohne Probelauf), steht der Eintrag hier, auch wenn der Vorgang fehlschlägt.", "No entries yet. As soon as you really run a reset or restore (without dry run), the entry appears here, even if it fails.");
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
            historyCopyBtn.Text = historyList.SelectedItems.Count > 0 ? Lang.T("Auswahl kopieren", "Copy selection") : Lang.T("Alle kopieren", "Copy all");
        }

        void ShowHistoryEntry()
        {
            if (historyList.SelectedItems.Count != 1) return;
            var e = (HistoryEntry)historyList.SelectedItems[0].Tag;
            var t = Theme.Current;
            var size = new Size(Math.Min(Font.Height * 46, Math.Max(Font.Height * 30, Width - 40)), Math.Min(Font.Height * 36, Math.Max(Font.Height * 22, Height - 40)));
            using (var f = new Form
            {
                Text = Lang.T("Verlaufseintrag – ", "History entry – ") + History.Show(e.Action) + ", " + e.Time, StartPosition = FormStartPosition.CenterParent,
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
                var copy = new FlatButton { Text = Lang.T("Kopieren", "Copy"), Glyph = "\uE8C8", Margin = new Padding(0, 0, 8, 0) };
                var close = new FlatButton { Text = Lang.T("Schließen", "Close"), Primary = true, DialogResult = DialogResult.OK };
                copy.Click += (s, a) => { CopyText(box.Text, Lang.T("Eintrag kopiert", "Entry copied")); copy.Text = Lang.T("Kopiert", "Copied"); };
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
                sb.Append(Lang.T("NACHGETRAGEN am ", "ADDED LATER on ") + e.Recorded + Lang.T(": Dieser Eintrag wurde später von Hand ergänzt,\r\n", ": This entry was added by hand later,\r\n") +
                          Lang.T("nicht von InkReset während der Aktion aufgezeichnet.\r\n\r\n", "not recorded by InkReset during the action.\r\n\r\n"));
            sb.Append(Lang.T("Zeit:               ", "Time:               ") + e.Time + "\r\n");
            sb.Append(Lang.T("Aktion:             ", "Action:             ") + History.Show(e.Action) + "\r\n");
            sb.Append(Lang.T("Ergebnis:           ", "Result:             ") + History.Show(e.Result) + "\r\n");
            sb.Append(Lang.T("Drucker:            ", "Printer:            ") + e.Device + "\r\n");
            sb.Append(Lang.T("Anschluss:          ", "Connection:         ") + e.Address + "\r\n");
            sb.Append(Lang.T("Seriennummer:       ", "Serial number:      ") + e.Serial + "\r\n");
            sb.Append(Lang.T("Aufgezeichnet von:  ", "Recorded by:        ") + (e.Program == "inkreset-epc" ? Lang.T("Kommandozeilen-Werkzeug", "command-line tool") : e.Program) +
                      (e.Backfilled ? "" : Lang.T(", am ", ", on ") + e.Recorded) + "\r\n");
            Action<string, string> block = (title, text) =>
                sb.Append("\r\n" + title + "\r\n" + (string.IsNullOrEmpty(text) ? Lang.T("  (nicht gespeichert)", "  (not stored)") : "  " + text.Replace("\n", "\r\n  ")) + "\r\n");
            block("Details", e.Details);
            block(Lang.T("Zustand vorher", "State before"), e.Before);
            block(Lang.T("Antwort des Druckers (technisch)", "Printer reply (technical)"), e.Answer);
            block(Lang.T("Zustand nachher", "State after"), e.After);
            return sb.ToString();
        }

        void DrawHistorySubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            var t = Theme.Current;
            Color back = e.Item.Selected ? Theme.Blend(t.Surface, t.Accent, 0.25) : t.Surface;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            var entry = e.Item.Tag as HistoryEntry;
            bool failed = e.ColumnIndex == 2 && entry != null && entry.Result == History.Failed;
            bool unclear = e.ColumnIndex == 2 && entry != null && entry.Result == History.Unclear;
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
            var sb = new StringBuilder(Lang.T("Zeit\tAktion\tErgebnis\tDrucker\tAnschluss\tSeriennummer\tDetails\tNachgetragen\r\n", "Time\tAction\tResult\tPrinter\tConnection\tSerial number\tDetails\tAdded later\r\n"));
            foreach (var e in rows)
                sb.Append(string.Join("\t", new[] { e.Time, History.Show(e.Action), History.Show(e.Result), e.Device, e.Address, e.Serial, e.Details, e.Backfilled ? Lang.T("ja, am ", "yes, on ") + e.Recorded : "" })).Append("\r\n");
            CopyText(sb.ToString(), historyList.SelectedItems.Count > 0 ? Lang.T("Ausgewählte Einträge kopiert", "Selected entries copied") : Lang.T("Verlauf kopiert", "History copied"));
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
                catch (Exception ex) { SetStatus(Lang.T("Ordner nicht zu öffnen: ", "Cannot open folder: ") + ex.Message); }
            };
            lockedBanner.Link.LinkClicked += (s, e) => SelectPage(navHelp);
            langBtn.Click += (s, e) => SwitchLanguage();
            logToggleBtn.Click += (s, e) => ToggleLog();
            dryRunBox.CheckedChanged += (s, e) => UpdateButtons();
            printerBox.TextChanged += (s, e) => { if (printer != null && !busy && SelectedHost() != connectedHost) Disconnect(); UpdateButtons(); };
            searchBtn.Click += async (s, e) => await SearchAsync(true);
            connectBtn.Click += async (s, e) => await ConnectAsync();
            printerBox.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (!busy) await ConnectAsync(); } };
            tempResetBtn.Click += async (s, e) => await TempResetAsync();
            fullResetBtn.Click += async (s, e) => await FullResetAsync();
            restoreBtn.Click += async (s, e) => await RestoreAsync();
            copyLogBtn.Click += (s, e) => { if (log.TextLength > 0) CopyText(log.Text, Lang.T("Protokoll kopiert", "Log copied")); };
            historyBtn.Click += (s, e) => SelectPage(navHistory);
            infoRefreshBtn.Click += async (s, e) => await LoadInfoAsync();
            infoCopyBtn.Click += (s, e) => { if (lastInfo != null) CopyText(InfoSection.ToText(lastInfo), Lang.T("Druckerinfos kopiert", "Printer info copied")); };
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
                MessageBox.Show(this, Lang.T("InkReset schreibt gerade in den Speicher des Druckers. Bitte warte, bis der Vorgang fertig ist; ", "InkReset is writing to the printer's memory right now. Please wait until it has finished; ") +
                    Lang.T("ein Abbruch mittendrin hinterlässt halb geschriebene Zähler.", "stopping halfway leaves half-written counters."), Lang.T("Bitte warten", "Please wait"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                if (simulator != null)
                {
                    AddPrinter(SimulatedPrinter.Host, SimulatedPrinter.Description, "Simulator");
                    printerBox.SelectedIndex = 0;
                    Log(Lang.T("Simulator aktiv: kein echter Drucker, Daten in ", "Simulator active: no real printer, data in ") + DataFolder.Override);
                }
                else await LoadWindowsPrintersAsync();
                string page = carryPage, carried = carryPrinter;
                carryPage = carryPrinter = null;
                if (!string.IsNullOrEmpty(carried)) printerBox.Text = carried;
                if (page == "info") SelectPage(navInfo);
                if (page == "help") SelectPage(navHelp);
                if (page == "history") SelectPage(navHistory);
                bool winUsb = simulator == null && await Task.Run(() => WinUsbPipe.AnyPresent());
                if (IsDisposed) return;
                if (winUsb)
                {
                    AddPrinter(UsbHost, Lang.T("Drucker am USB-Kabel", "Printer on the USB cable"), Lang.T("über WinUSB", "via WinUSB"));
                    Log(Lang.T("USB verfügbar: Epson-Drucker mit WinUSB-Schnittstelle gefunden.", "USB available: Epson printer with a WinUSB interface found."));
                }
                else Log(Lang.T("USB nicht verfügbar: kein Epson-Drucker mit WinUSB-Schnittstelle gefunden. Über WLAN geht alles.", "USB not available: no Epson printer with a WinUSB interface found. Everything works over Wi-Fi."));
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
                    // --no-dry-run: nur mit dem Simulator, fuer Screenshots der scharfen Schaltflaechen
                    if (simulator != null && startArgs.Contains("--no-dry-run")) dryRunBox.Checked = false;
                }
                else if (printerBox.Items.Count == 0)
                {
                    await SearchAsync(false);
                    if (printerBox.Items.Count == 0)
                        ShowHint(false, Lang.T("Kein Drucker gefunden", "No printer found"), Lang.T("Im Netz hat kein Epson-Drucker geantwortet. Prüfe, ob er eingeschaltet und im selben WLAN ist, und klicke auf „Im Netz suchen“. Die IP-Adresse kannst du auch von Hand eintragen; sie steht im Druckermenü unter den WLAN-Einstellungen.", "No Epson printer answered on the network. Check that it is switched on and in the same Wi-Fi, then click “Search network”. You can also type the IP address; you find it in the printer menu under the Wi-Fi settings."));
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
            Log(err == null ? Lang.T("Im Verlauf gespeichert: ", "Saved in history: ") + History.Show(action) + " – " + History.Show(result) : Lang.T("Verlauf nicht speicherbar: ", "History cannot be saved: ") + err);
            if (err != null)
            {
                historyWarning = Lang.T("Hinweis: Dieser Vorgang konnte nicht im Verlauf gespeichert werden (", "Note: this action could not be saved in the history (") + err + ").";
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
                    catch (Exception ex) { levels.Clear(); return st.Summary(null) + Lang.T("\nZähler nicht lesbar: ", "\nCounters not readable: ") + ex.Message; }
                }
                return st.Summary(levels);
            }
            catch (Exception ex) { return Lang.T("Zustand nicht lesbar: ", "State not readable: ") + ex.Message; }
        }

        // Startet die USB-Verbindung (im Hintergrund aufgerufen). Eine alte Verbindung wird vorher geschlossen.
        Snmp OpenUsb()
        {
            CloseUsb();
            var s = UsbConnection.Open(Log);
            var b = (IUsbLink)s;
            Log("USB: " + b.Device + Lang.T(" über ", " via ") + b.Backend);
            usbLink = b;
            return s;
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
            connectBtn.Text = Lang.T("Verbinden", "Connect");
            connectBtn.Primary = true;
            ShowCard(stateCard, false);
            ShowCard(lockedBanner, false);
            HideResult();
            clearance = null;
            tempDryRunSerial = null;
            dryRunBox.Checked = true;      // neues Gerät: wieder mit Probelauf beginnen
            actionText.Text = Messages.ActionText(false);
            ShowHint(false, Lang.T("Noch nicht verbunden", "Not connected yet"), Lang.T("Klicke auf „Verbinden“, um den Zustand dieses Druckers zu lesen.", "Click “Connect” to read the state of this printer."));
            SetStatus(Lang.T("Bereit", "Ready"));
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
            statusText.Text = on ? what + " …" : searching ? Lang.T("Suche Drucker im Netz …", "Searching for printers on the network …")
                : printer != null && printer.Description != null ? Lang.T("Verbunden mit ", "Connected to ") + printer.Description + (connectedHost == UsbHost ? Lang.T(" (USB-Kabel)", " (USB cable)") : connectedHost == SimulatedPrinter.Host ? " (Simulator)" : " (" + connectedHost + ")") : Lang.T("Bereit", "Ready");
            UpdateButtons();
        }

        void UpdateButtons()
        {
            bool connected = printer != null && printer.Model != null && printer.Model.Tested;
            connectBtn.Enabled = !busy;
            langBtn.Enabled = !busy && !writing;
            searchBtn.Enabled = !busy && !searching;
            // rw braucht kein bekanntes Modell, nur die Seriennummer. Nach einem Versuch gesperrt bis zum Neu-Verbinden.
            // Temporaerer Reset nur bei vollem Kissen; echt nur nach Probelauf (ADR-020)
            bool padFull = WriteGuard.TempResetNeeded(status);
            string tempLock = Messages.TempResetLocked(printer != null, tempResetSent, status != null && !string.IsNullOrEmpty(status.SerialRaw), padFull, DryRun || TempDryRunValid());
            tempResetBtn.Enabled = !busy && tempLock == null;
            // Dauerhafter Reset und Wiederherstellen: echt nur mit Freigabe aus dem Probelauf
            fullResetBtn.Enabled = !busy && connected && eepromOk && (DryRun || ClearanceFor(WriteKind.FullReset));
            restoreBtn.Enabled = !busy && connected && eepromOk && (DryRun || ClearanceFor(WriteKind.Restore));
            // Ohne Speicherzugriff gibt es die beiden Aktionen nicht; der Hinweis oben erklaert warum.
            fullResetBtn.Visible = restoreBtn.Visible = connected && eepromOk;
            infoRefreshBtn.Enabled = !busy && printerBox.Text.Trim().Length > 0;
            infoCopyBtn.Enabled = infoSaveBtn.Enabled = !busy && lastInfo != null;
            // Ohne Probelauf sendet ein Klick wirklich: Text und Farbe sollen das deutlich zeigen
            tempResetBtn.Text = DryRun ? Lang.T("Temporärer Reset (Probelauf)", "Temporary reset (dry run)") : Lang.T("Temporären Reset JETZT ausführen …", "Run temporary reset NOW …");
            fullResetBtn.Text = DryRun ? Lang.T("Dauerhafter Reset (Probelauf)", "Permanent reset (dry run)") : Lang.T("Dauerhaften Reset JETZT ausführen …", "Run permanent reset NOW …");
            tempResetBtn.Danger = !DryRun;
            fullResetBtn.Primary = fullResetBtn.Danger = !DryRun;
            dryRunWarn.Visible = !DryRun;
            var hints = new List<string>();
            if (!busy && tempLock != null) hints.Add(tempLock);
            if (!busy && connected && eepromOk && !DryRun && !fullResetBtn.Enabled && !restoreBtn.Enabled && !hints.Contains(Messages.NeedDryRun)) hints.Add(Messages.NeedDryRun);
            buttonsHint.Text = string.Join("\n", hints);
            buttonsHint.Visible = buttonsHint.Text.Length > 0;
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
                Log(Lang.T("FEHLER bei ", "ERROR in ") + what + ": " + ex.Message);
                if (CurrentPage == navInfo)
                {
                    infoEmpty.Text = what + Lang.T(" fehlgeschlagen: ", " failed: ") + Messages.Friendly(ex);
                    infoEmpty.Visible = true;
                }
                else
                {
                    SelectPage(navReset);
                    ShowHint(true, what + Lang.T(" fehlgeschlagen", " failed"), Messages.Friendly(ex));
                }
                return false;
            }
            finally { if (!IsDisposed) SetBusy(false, what); }
        }

        bool Confirm(string text)
        {
            return MessageBox.Show(this, text, Lang.T("Bitte bestätigen", "Please confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        // IP aus der Auswahl oder aus dem eingetippten Text
        string SelectedHost()
        {
            string h = SelectedHostRaw();
            // Im Simulator-Modus nie ein echter Drucker: Backups liegen dann im Temp-Ordner (ADR-020)
            return simulator != null && h != SimulatedPrinter.Host ? null : h;
        }

        string SelectedHostRaw()
        {
            var e = printerBox.SelectedItem as PrinterEntry;
            if (e != null && printerBox.Text == e.ToString()) return e.Ip;
            string text = printerBox.Text.Trim();
            if (text.Equals("usb", StringComparison.OrdinalIgnoreCase)) return UsbHost;
            if (simulator != null && text.Equals(SimulatedPrinter.Host, StringComparison.OrdinalIgnoreCase)) return SimulatedPrinter.Host;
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
                if (found.Count > 0) Log(Lang.T("In Windows eingerichtet: ", "Set up in Windows: ") + found.Count + Lang.T(" Epson-Netzwerkdrucker.", " Epson network printer(s)."));
            }
            catch (Exception ex) { Log(Lang.T("Windows-Drucker konnten nicht gelesen werden: ", "Could not read the Windows printers: ") + ex.Message); }
        }

        async Task SearchAsync(bool userStarted)
        {
            if (searching) return;
            searching = true;
            searchBtn.Text = Lang.T("Suche …", "Searching …");
            SetBusy(busy, "");
            Log(Lang.T("Suche Drucker im lokalen Netz (SNMP) …", "Searching for printers on the local network (SNMP) …"));
            List<Snmp.Found> found = null;
            try { found = await Task.Run(() => Snmp.Discover()); }
            catch (Exception ex) { Log(Lang.T("Suche fehlgeschlagen: ", "Search failed: ") + ex.Message); }
            searching = false;
            searchBtn.Text = Lang.T("Im Netz suchen", "Search network");
            SetBusy(busy, "");
            if (found == null) return;
            var epson = found.Where(f => f.Description.IndexOf("EPSON", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            foreach (var f in epson) { AddPrinter(f.Address.ToString(), f.Description, Lang.T("im Netz gefunden", "found on the network")); Log(Lang.T("Gefunden: ", "Found: ") + f.Description + Lang.T(" unter ", " at ") + f.Address); }
            if (found.Count > epson.Count) Log((found.Count - epson.Count) + Lang.T(" weitere Geräte haben geantwortet, aber keins davon ist ein Epson-Drucker.", " other device(s) answered, but none of them is an Epson printer."));
            if (epson.Count == 0)
            {
                Log(Lang.T("Kein Epson-Drucker gefunden.", "No Epson printer found."));
                if (userStarted)
                    ShowHint(false, Lang.T("Kein Drucker gefunden", "No printer found"), Lang.T("Im Netz hat kein Epson-Drucker geantwortet. Prüfe, ob er eingeschaltet und im selben WLAN ist. Die IP-Adresse kannst du auch von Hand eintragen; sie steht im Druckermenü unter den WLAN-Einstellungen.", "No Epson printer answered on the network. Check that it is switched on and in the same Wi-Fi. You can also type the IP address; you find it in the printer menu under the Wi-Fi settings."));
            }
            else if (userStarted) printerBox.DroppedDown = true;
        }

        // ------------------------------------------------------------ Verbinden

        async Task ConnectAsync()
        {
            if (busy) return;
            string host = SelectedHost();
            if (host == null) { ShowHint(true, Lang.T("Kein Drucker gewählt", "No printer chosen"), Lang.T("Bitte oben einen Drucker auswählen oder eine IP-Adresse eintragen, z. B. 192.168.178.50.", "Please choose a printer above or type an IP address, e.g. 192.168.178.50.")); return; }
            printer = null; status = null; eepromOk = false;
            var levels = new List<Tuple<string, double>>();
            string firmware = null, eepromError = null;
            EpsonPrinter p = null;
            PrinterStatus st = null;

            connectBtn.Text = Lang.T("Verbinde …", "Connecting …");
            bool ok = await Run(Lang.T("Verbinden", "Connect"), () =>
            {
                Log(Lang.T("Verbinde mit ", "Connecting to ") + host + " …");
                p = host == UsbHost ? new EpsonPrinter(OpenUsb()) : host == SimulatedPrinter.Host && simulator != null ? new EpsonPrinter(simulator) : new EpsonPrinter(host);
                string desc = p.Connect();
                Log(Lang.T("Gerät: ", "Device: ") + desc);
                firmware = p.ReadFirmware();
                st = p.ReadStatus();
                if (p.Model == null) return;
                try
                {
                    foreach (var c in p.Model.Counters) levels.Add(Tuple.Create(c.Name, p.ReadPercent(c)));
                }
                catch (Exception ex) { eepromError = ex.Message; levels.Clear(); }
            });
            connectBtn.Text = Lang.T("Verbinden", "Connect");
            if (!ok || p == null || p.Description == null)
            {
                ShowCard(stateCard, false);
                ShowCard(lockedBanner, false);
                connectBtn.Primary = true;
                if (host == UsbHost && printer == null) CloseUsb();
                // Ist Run gescheitert, steht die genaue Meldung schon im Hinweis
                if (ok) ShowHint(true, Lang.T("Keine Verbindung", "No connection"), host == UsbHost ? Lang.T("Der Drucker am USB-Kabel meldet keinen Gerätenamen. Prüfe das Kabel und klicke erneut auf „Verbinden“.", "The printer on the USB cable reports no device name. Check the cable and click “Connect” again.")
                    : Lang.T("Der Drucker unter ", "The printer at ") + host + Lang.T(" meldet keinen Gerätenamen. Prüfe die Adresse und klicke erneut auf „Verbinden“.", " reports no device name. Check the address and click “Connect” again."));
                UpdateButtons();
                return;
            }
            connectBtn.Primary = false;
            connectBtn.Text = Lang.T("Neu verbinden", "Reconnect");
            printer = p;
            status = st;
            tempResetSent = false;
            clearance = null;          // jede Freigabe gehoert zu genau einer Verbindung
            tempDryRunSerial = null;
            dryRunBox.Checked = true;  // nach jedem Verbinden wieder mit Probelauf beginnen
            connectedHost = host;
            HideResult();
            eepromOk = p.Model != null && eepromError == null;
            lastFirmware = firmware;
            lastLevels = levels;
            if (eepromError != null)
            {
                Log(Lang.T("Speicher (EEPROM) nicht lesbar: ", "Memory (EEPROM) not readable: ") + eepromError);
                Log(Lang.T("Diese Firmware sperrt den Zugriff über das Netzwerk. Der temporäre Reset geht trotzdem.", "This firmware blocks access over the network. The temporary reset still works."));
            }
            foreach (var l in levels) Log(l.Item1 + ": " + l.Item2.ToString("0.00") + " %");
            if (status != null) foreach (var b in status.Boxes) Log(Lang.T("Tintenkissen ", "Ink pad ") + b.Index + ": " + b.StateText);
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
            stateHeadline.Text = full ? Lang.T("Tintenkissen voll – der Drucker sperrt deshalb", "Ink pads full – that is why the printer is locked") : status != null && status.Valid ? Lang.T("Drucker meldet: ", "Printer reports: ") + status.StatusText : "";
            stateHeadline.ForeColor = full ? t.Bad : t.Text;
            stateHeadline.Visible = stateHeadline.Text.Length > 0;
            string message = status == null || !status.Valid ? Lang.T("keine Statusmeldung", "no status message") : status.ErrorCode >= 0 ? status.ErrorName : status.StatusText;
            deviceLabel.Text = Lang.T("Meldung des Druckers: ", "Printer message: ") + message;
            // Nicht doppelt anzeigen, wenn die Kopfzeile schon dasselbe sagt
            deviceLabel.Visible = !full && stateHeadline.Text.IndexOf(message, StringComparison.Ordinal) < 0;
            var sub = new List<string> { printer.Description };
            if (lastFirmware != null) sub.Add("Firmware " + lastFirmware);
            if (status != null && status.Serial != null) sub.Add(Lang.T("Seriennummer ", "Serial number ") + status.Serial);
            deviceSub.Text = string.Join("  ·  ", sub);
            ShowCard(stateCard, true);

            if (printer.Model != null && !printer.Model.Tested)
            {
                ShowCard(lockedBanner, false);
                ShowHint(true, Lang.T("Modell nicht getestet", "Model not tested"), Lang.T("Die Speicheradressen für ", "The memory addresses for ") + printer.Model.Name +
                    Lang.T(" stammen aus der Modell-Liste von epson_print_conf und sind von InkReset nicht geprüft. Die Zähler werden nur angezeigt; geschrieben wird nichts. Getestet ist nur: ", " come from the model list of epson_print_conf and have not been checked by InkReset. The counters are only shown; nothing is written. Tested only: ") +
                    string.Join(", ", PrinterModel.Known.Select(m => m.Name)) + Lang.T(". Der temporäre Reset ist Epsons eigene Funktion und braucht nur die Seriennummer; er ist hier aber ungetestet.", ". The temporary reset is Epson's own function and only needs the serial number, but it is untested here."));
            }
            if (printer.Model == null)
            {
                ShowCard(lockedBanner, false);
                ShowHint(true, Lang.T("Modell nicht getestet", "Model not tested"), Lang.T("InkReset kennt den Speicheraufbau bisher nur für: ", "So far InkReset only knows the memory layout for: ") + string.Join(", ", PrinterModel.Known.Select(m => m.Name)) +
                    Lang.T(". Der temporäre Reset ist Epsons eigene Funktion und braucht nur die Seriennummer; er ist hier aber ungetestet. Die Druckerinfos lassen sich abrufen.", ". The temporary reset is Epson's own function and only needs the serial number, but it is untested here. You can get the printer info."));
            }
            if (status != null)
                foreach (var b in status.Boxes)
                    AddPadRow(Lang.T("Tintenkissen ", "Ink pad ") + b.Index, b.StateText, b.State >= 2 ? t.Bad : b.State == 1 ? t.Warn : t.Good,
                        b.ResetCount > 0 ? Lang.T("bisher ", "so far ") + MaintenanceBox.ResetsText(b.ResetCount) : "");
            foreach (var l in lastLevels)
                AddPadRow(l.Item1, l.Item2.ToString("0.0") + " %", l.Item2 >= 100 ? t.Bad : l.Item2 >= 90 ? t.Warn : t.Good,
                          printer.Model != null && printer.Model.Tested ? Lang.T("laut Speicher", "according to memory") : Lang.T("laut Speicher, Adressen ungeprüft", "according to memory, addresses unchecked"));
            padsTable.ResumeLayout();
            bool tested = printer.Model != null && printer.Model.Tested;
            ShowCard(lockedBanner, tested && !eepromOk);
            actionText.Text = Messages.ActionText(tested && eepromOk);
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

        // Probelauf des temporaeren Resets: gilt fuer diese Seriennummer 5 Minuten (ADR-020)
        string tempDryRunSerial;
        DateTime tempDryRunUtc;

        bool TempDryRunValid()
        {
            return status != null && tempDryRunSerial != null && tempDryRunSerial == status.SerialRaw && DateTime.UtcNow - tempDryRunUtc <= WriteClearance.Lifetime;
        }

        async Task TempResetAsync()
        {
            if (busy || printer == null || status == null || tempResetSent) return;
            bool dry = DryRun;
            string serial = status.SerialRaw, shown = status.Serial;
            if (!WriteGuard.TempResetNeeded(status))
            {
                ShowHint(true, Lang.T("Temporärer Reset nicht nötig", "Temporary reset not needed"), Messages.TempResetLocked(true, false, true, false));
                return;
            }
            if (dry)
            {
                byte[] payload = printer.TempResetPayload(serial);
                Log(Lang.T("PROBELAUF temporärer Reset:", "DRY RUN temporary reset:"));
                Log(Lang.T("  Befehl „rw“ mit Modus 01 00 und SHA-1 der Seriennummer ", "  Command “rw” with mode 01 00 and SHA-1 of serial number ") + shown);
                Log(Lang.T("  Daten: ", "  Data: ") + BitConverter.ToString(payload).Replace("-", " "));
                Log(Lang.T("  Es wurde nichts gesendet.", "  Nothing was sent."));
                tempDryRunSerial = serial;
                tempDryRunUtc = DateTime.UtcNow;
                ShowResult(Lang.T("Probelauf beendet – nichts gesendet", "Dry run finished – nothing sent"), Lang.T("Der temporäre Reset würde den Befehl „rw“ mit der Seriennummer ", "The temporary reset would send the command “rw” with serial number ") + shown +
                    Lang.T(" an ", " to ") + printer.Snmp.Target + Lang.T(" senden. Zum Ausführen den Haken bei „Probelauf“ entfernen und die Schaltfläche erneut drücken; das geht in den nächsten 5 Minuten. Details stehen im Protokoll.", ". To run it, untick “Dry run” and press the button again within the next 5 minutes. Details are in the log."));
                UpdateButtons();
                return;
            }
            if (!TempDryRunValid()) { AskForDryRun(); return; }
            string untested = printer.Model == null || !printer.Model.Tested ? Lang.T("Achtung: Dieses Modell ist mit InkReset nicht getestet.\n\n", "Caution: this model has not been tested with InkReset.\n\n") : "";
            if (!Confirm(untested + Lang.T("Epsons eingebauten temporären Reset jetzt ausführen?\n\n", "Run Epson's built-in temporary reset now?\n\n") + Messages.TargetText(printer, status, lastFirmware) + "\n\n" +
                         Lang.T("Der Drucker druckt danach wieder, laut epson_print_conf bis er ausgeschaltet wird. Epson begrenzt eventuell, wie oft das geht.\n\n", "The printer then prints again, according to epson_print_conf until it is switched off. Epson may limit how often this works.\n\n") +
                         Lang.T("Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.", "The pad stays full: please replace it or fit an external drain."))) return;
            if (!TempDryRunValid()) { AskForDryRun(); return; }   // der Dialog kann lange offen gewesen sein
            tempDryRunSerial = null;   // verbraucht
            int before = status.Boxes.Sum(b => Math.Max(0, b.ResetCount));
            var target = printer;
            PrinterStatus after = null, ignored;
            string beforeText = null, afterText = null;
            bool sent = false, withCounters = eepromOk;
            tempResetSent = true;   // auch bei Fehler oder unklarem Ausgang nicht direkt erneut senden
            writing = true;
            bool ok;
            try
            {
                ok = await Run(Lang.T("Temporärer Reset", "Temporary reset"), () =>
                {
                    using (WriteLock.Enter())
                    {
                        beforeText = Snapshot(target, withCounters, out ignored);   // vor der Geraetepruefung: kein Abstand zum Senden
                        // Unmittelbar vor dem Senden: noch ein volles Kissen? Sonst ist ein Reset schon angekommen.
                        if (!WriteGuard.TempResetNeeded(target.ReadStatus()))
                            throw new WriteRefusedException(Messages.TempResetLocked(true, false, true, false) + Lang.T(" Es wurde nichts gesendet.", " Nothing was sent."));
                        target.CheckSameDevice(serial);
                        Log(Lang.T("Sende temporären Reset (einmalig, ohne Wiederholung) …", "Sending temporary reset (once, no retry) …"));
                        sent = true;
                        bool unclear = false;
                        try
                        {
                            target.TempReset(serial);
                            Log(Lang.T("Der Drucker hat den Reset bestätigt.", "The printer confirmed the reset."));
                        }
                        catch (TempResetUnclearException) { unclear = true; throw; }
                        // Nach „keine Antwort“ nicht noch einmal warten: die Meldung „unklar, nicht wiederholen“ soll sofort kommen
                        finally { afterText = unclear ? Lang.T("Nicht gelesen: Der Drucker hat nicht geantwortet. Nach „Neu verbinden“ zeigt die Übersicht den aktuellen Stand.", "Not read: the printer did not answer. After “Reconnect” the overview shows the current state.") : Snapshot(target, withCounters, out after); }
                        if (after == null) Log(Lang.T("Status danach nicht lesbar.", "Status afterwards not readable."));
                    }
                });
            }
            finally { writing = false; dryRunBox.Checked = true; }
            UpdateButtons();
            string addr = target.Snmp.Target, dev = target.Description, answer = sent ? target.LastReply ?? Lang.T("(keine)", "(none)") : Lang.T("(nicht gesendet)", "(not sent)");
            if (!ok)
            {
                await RecordHistory(History.TempReset, lastException is TempResetUnclearException ? History.Unclear : History.Failed, dev, addr, shown, lastError,
                                    answer, beforeText, afterText);
                return;
            }
            await RecordHistory(History.TempReset, History.Confirmed, dev, addr, shown,
                Lang.T("Reset-Zähler vorher ", "Reset counter before ") + before + (after != null && after.Valid ? Lang.T(", danach ", ", after ") + after.Boxes.Sum(b => Math.Max(0, b.ResetCount)) + Lang.T("; Kissen ", "; pads ") +
                string.Join(", ", after.Boxes.Select(b => b.StateText)) : ""), answer, beforeText, afterText);
            if (after != null && after.Valid && printer == target)
            {
                status = after;
                RenderPads();
                int now = after.Boxes.Sum(b => Math.Max(0, b.ResetCount));
                Log(Lang.T("Reset-Zähler vorher ", "Reset counter before ") + before + Lang.T(", jetzt ", ", now ") + now + Lang.T("; Kissen: ", "; pads: ") + string.Join(", ", after.Boxes.Select(b => b.StateText)));
                if (now <= before) Log(Lang.T("Hinweis: Der Reset-Zähler hat sich nicht erhöht. Klicke später auf „Neu verbinden“, um den Zustand erneut zu lesen.", "Note: the reset counter has not gone up. Click “Reconnect” later to read the state again."));
            }
            ShowResult(Lang.T("Reset bestätigt – Drucker eingeschaltet lassen", "Reset confirmed – leave the printer switched on"), Lang.T("Der Drucker hat den temporären Reset bestätigt und sollte wieder drucken. ", "The printer confirmed the temporary reset and should print again. ") +
                Lang.T("Laut epson_print_conf gilt er nur bis zum nächsten Ausschalten; danach sperrt der Drucker wieder und du kannst den Reset erneut ausführen. An einem getesteten ET-4800 hielt er auch nach dem Aus- und Einschalten. ", "According to epson_print_conf it only lasts until the printer is next switched off; then it locks again and you can run the reset again. On one tested ET-4800 it still held after switching off and on. ") +
                Lang.T("Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.", "The pad stays full: please replace it or fit an external drain."));
        }

        // Echter Lauf ohne gueltigen Probelauf: Probelauf wieder einschalten und erklaeren
        void AskForDryRun()
        {
            dryRunBox.Checked = true;
            ShowHint(true, Lang.T("Zuerst Probelauf", "Dry run first"), Messages.NeedDryRun);
            UpdateButtons();
        }

        // ------------------------------------------------------------ Dauerhafter Reset und Wiederherstellen (EEPROM)

        // Freigabe aus dem letzten bestandenen Probelauf (ADR-020); null = keine
        WriteClearance clearance;

        bool ClearanceFor(WriteKind kind)
        {
            return clearance != null && clearance.Kind == kind && !clearance.Used && !clearance.Expired(DateTime.UtcNow) && printer != null && clearance.Matches(printer, kind, clearance.SourceHash, DateTime.UtcNow);
        }

        void LogPlan(string title, WriteClearance c)
        {
            Log(title + ", " + c.Plan.Count + Lang.T(" Bytes ändern sich:", " bytes change:"));
            foreach (var kv in c.Current)
            {
                var w = c.Plan.FirstOrDefault(t => t.Item1 == kv.Key);
                Log(w == null ? string.Format(Lang.T("  Adresse {0,4}: {1,3} (unverändert)", "  Address {0,4}: {1,3} (unchanged)"), kv.Key, kv.Value)
                              : string.Format(Lang.T("  Adresse {0,4}: jetzt {1,3}, würde {2,3} schreiben", "  Address {0,4}: now {1,3}, would write {2,3}"), w.Item1, w.Item3, w.Item2));
            }
            foreach (var kv in c.SignatureValues) Log(string.Format(Lang.T("  Kennbyte {0,4}: {1,3} (wird nie geschrieben)", "  Marker byte {0,4}: {1,3} (never written)"), kv.Key, kv.Value));
            Log(Lang.T("  Freigabe ", "  Clearance ") + c.Id + Lang.T(", gültig 5 Minuten. Es wurde nichts geschrieben.", ", valid for 5 minutes. Nothing was written."));
        }

        static string PlanText(WriteClearance c)
        {
            return string.Join("\n", c.Plan.Select(w => string.Format(Lang.T("  Adresse {0}: {1} → {2}", "  Address {0}: {1} → {2}"), w.Item1, w.Item3, w.Item2)));
        }

        // Probelauf fuer beide Aktionen: liest, prueft und haelt die Freigabe fest
        async Task<bool> DryRunWrite(EpsonPrinter target, WriteKind kind, IDictionary<int, byte> targets, string file, string title)
        {
            WriteClearance c = null;
            clearance = null;
            bool ok = await Run(title, () => { c = WriteGuard.DryRun(target, kind, targets, file); });
            if (!ok || c == null || target != printer) { UpdateButtons(); return false; }
            LogPlan(title, c);
            if (c.Plan.Count == 0)
            {
                ShowResult(Lang.T("Nichts zu tun", "Nothing to do"), kind == WriteKind.FullReset ? Lang.T("Die Zähler stehen schon auf null.", "The counters are already at zero.") : Lang.T("Der Speicher enthält bereits die Werte aus dem Backup.", "The memory already holds the values from the backup."));
                UpdateButtons();
                return false;
            }
            clearance = c;
            ShowResult(Lang.T("Probelauf bestanden – nichts geschrieben", "Dry run passed – nothing written"), Messages.DryRunPassed(c.Plan.Count));
            UpdateButtons();
            return true;
        }

        // Echter Lauf mit Freigabe: Sperre, Zustand vorher, Freigabe einloesen (alles neu lesen), Backup mit Zuruecklesen,
        // dann Byte fuer Byte. Liefert (ok, Backup-Datei).
        async Task<Tuple<bool, string>> WriteWithClearance(EpsonPrinter target, WriteClearance c, WriteKind kind, string sourceHash, string serial, string reason,
                                                           List<string> replies, Action<string, string> texts)
        {
            string beforeText = null, afterText = null, backupFile = null;
            PrinterStatus ignored;
            bool withCounters = eepromOk;
            clearance = null;   // verbraucht, egal wie es ausgeht
            writing = true;
            bool ok;
            try
            {
                ok = await Run(kind == WriteKind.FullReset ? Lang.T("Dauerhafter Reset", "Permanent reset") : Lang.T("Wiederherstellen", "Restore"), () =>
                {
                    using (WriteLock.Enter())
                    {
                        beforeText = Snapshot(target, withCounters, out ignored);
                        WriteGuard.Redeem(target, c, kind, sourceHash, DateTime.UtcNow);
                        backupFile = VerifiedBackup.Save(DataFolder.ForWriting(), target, serial, c.Current, reason);
                        Log(Lang.T("Backup gespeichert und zurückgelesen: ", "Backup saved and read back: ") + backupFile);
                        bool unclear = false;
                        try { WriteAll(target, c.SerialRaw, c.Plan, backupFile, replies); }
                        catch (WriteUnclearException) { unclear = true; throw; }
                        finally { afterText = unclear ? Lang.T("Nicht gelesen: Der Drucker hat nicht geantwortet. Nach „Neu verbinden“ zeigt die Übersicht den aktuellen Stand.", "Not read: the printer did not answer. After “Reconnect” the overview shows the current state.") : Snapshot(target, withCounters, out ignored); }
                        Log(Lang.T("Fertig.", "Done."));
                    }
                });
            }
            finally { writing = false; dryRunBox.Checked = true; }
            texts(beforeText, afterText);
            return Tuple.Create(ok, backupFile);
        }

        async Task FullResetAsync()
        {
            if (busy || printer == null || printer.Model == null || !printer.Model.Tested || status == null) return;
            var target = printer;   // Ziel festhalten: ein Neu-Verbinden aendert es nicht mehr
            var targets = target.Model.ResetValues.ToDictionary(kv => kv.Key, kv => kv.Value);
            if (DryRun) { await DryRunWrite(target, WriteKind.FullReset, targets, null, Lang.T("PROBELAUF dauerhafter Reset", "DRY RUN permanent reset")); return; }
            var c = clearance;
            if (c == null || !c.Matches(target, WriteKind.FullReset, null, DateTime.UtcNow)) { AskForDryRun(); return; }
            string serial = status.Serial;
            if (!Confirm(Lang.T("Den dauerhaften Reset jetzt ausführen? Die Zähler im Speicher des Druckers werden auf null gesetzt.\n\n", "Run the permanent reset now? The counters in the printer's memory are set to zero.\n\n") + Messages.TargetText(printer, status, lastFirmware) +
                         Lang.T("\n\nÄnderungen:\n", "\n\nChanges:\n") + PlanText(c) + Lang.T("\n\nFreigabe aus dem Probelauf: ", "\n\nClearance from the dry run: ") + c.Id + "\n\n" +
                         Lang.T("Vorher wird automatisch ein Backup in ", "A backup is saved automatically to ") + DataFolder.ForReading() + Lang.T(" gespeichert und zurückgelesen.\n\n", " and read back first.\n\n") +
                         Lang.T("Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.", "The pad stays full: please replace it or fit an external drain."))) return;
            if (target != printer || !c.Matches(target, WriteKind.FullReset, null, DateTime.UtcNow)) { AskForDryRun(); return; }
            var replies = new List<string>();
            string beforeText = null, afterText = null;
            var r = await WriteWithClearance(target, c, WriteKind.FullReset, null, serial, Lang.T("vor dauerhaftem Reset", "before permanent reset"), replies, (b, a) => { beforeText = b; afterText = a; });
            bool ok = r.Item1;
            await RecordHistory(History.FullReset, ok ? History.Done : lastException is WriteUnclearException ? History.Unclear : History.Failed,
                                target.Description, target.Snmp.Target, serial,
                                (ok ? c.Plan.Count + Lang.T(" Bytes geschrieben und zurückgelesen, Backup vorher: ", " bytes written and read back, backup before: ") + Path.GetFileName(r.Item2) : lastError) +
                                Lang.T(" (Freigabe ", " (clearance ") + c.Id + ")",
                                string.Join("\n", replies), beforeText, afterText);
            await RefreshAfterWrite(target);
            if (ok) ShowResult(Lang.T("Dauerhafter Reset erledigt", "Permanent reset done"), Lang.T("Schalte den Drucker jetzt aus und wieder ein und klicke danach auf „Neu verbinden“.", "Now switch the printer off and on again, then click “Reconnect”."));
        }

        async Task RestoreAsync()
        {
            if (busy || printer == null || printer.Model == null || !printer.Model.Tested || status == null) return;
            var target = printer;
            string serial = status.Serial;
            string file;
            using (var dlg = new OpenFileDialog { InitialDirectory = DataFolder.ForReading(), Filter = Lang.T("InkReset-Backup (*.txt)|*.txt", "InkReset backup (*.txt)|*.txt"), Title = Lang.T("Backup auswählen", "Choose backup") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            Backup.Data data;
            string hash;
            try { data = Backup.Load(file, target.Model.BackupAddresses()); hash = WriteGuard.FileHash(file); }
            catch (Exception ex) { Log(Lang.T("Backup nicht verwendbar: ", "Backup not usable: ") + ex.Message); ShowHint(true, Lang.T("Backup nicht verwendbar", "Backup not usable"), ex.Message); return; }
            string problem = data.Model != target.Model.Name ? Lang.T("Das Backup gehört zu Modell ", "The backup belongs to model ") + (data.Model ?? "?") + Lang.T(", verbunden ist ", ", connected is ") + target.Model.Name + "."
                           : data.Serial != serial ? Lang.T("Das Backup stammt von einem anderen Gerät (Seriennummer ", "The backup comes from a different device (serial number ") + (data.Serial ?? "?") + Lang.T(", verbunden ist ", ", connected is ") + (serial ?? "?") + ")."
                           : null;
            if (problem != null)
            {
                Log(problem + Lang.T(" Abgebrochen.", " Cancelled."));
                ShowHint(true, Lang.T("Backup passt nicht", "Backup does not match"), problem + Lang.T(" Es wurde nichts geschrieben.", " Nothing was written."));
                return;
            }
            if (DryRun)
            {
                await DryRunWrite(target, WriteKind.Restore, data.Values, file, Lang.T("PROBELAUF Wiederherstellen aus ", "DRY RUN restore from ") + Path.GetFileName(file));
                return;
            }
            var c = clearance;
            if (c == null || !c.Matches(target, WriteKind.Restore, hash, DateTime.UtcNow))
            {
                if (c != null && c.Kind == WriteKind.Restore && c.SourceHash != hash)
                {
                    dryRunBox.Checked = true;
                    ShowHint(true, Lang.T("Andere Datei als im Probelauf", "Different file than in the dry run"), Lang.T("Der Probelauf wurde mit einer anderen Backup-Datei gemacht. Mach den Probelauf mit dieser Datei.", "The dry run was done with a different backup file. Do the dry run with this file."));
                    UpdateButtons();
                }
                else AskForDryRun();
                return;
            }
            // Die Aenderungen stehen im Dialog selbst, nicht nur im eingeklappten Protokoll
            if (!Confirm(Lang.T("Backup ", "Write backup ") + Path.GetFileName(file) + Lang.T(" zurückschreiben?\n\n", " back?\n\n") + Messages.TargetText(printer, status, lastFirmware) + Lang.T("\n\nÄnderungen:\n", "\n\nChanges:\n") + PlanText(c) +
                         Lang.T("\n\nFreigabe aus dem Probelauf: ", "\n\nClearance from the dry run: ") + c.Id + Lang.T("\n\nDer jetzige Stand wird vorher gesichert und zurückgelesen.", "\n\nThe current state is saved and read back first."))) return;
            if (target != printer || !c.Matches(target, WriteKind.Restore, hash, DateTime.UtcNow)) { AskForDryRun(); return; }
            var replies = new List<string>();
            string beforeText = null, afterText = null;
            var r = await WriteWithClearance(target, c, WriteKind.Restore, hash, serial, Lang.T("vor Wiederherstellung von ", "before restoring ") + Path.GetFileName(file), replies, (b, a) => { beforeText = b; afterText = a; });
            bool ok = r.Item1;
            await RecordHistory(History.Restored, ok ? History.Done : lastException is WriteUnclearException ? History.Unclear : History.Failed,
                          target.Description, target.Snmp.Target, serial,
                          (ok ? c.Plan.Count + Lang.T(" Bytes aus ", " bytes from ") + Path.GetFileName(file) + Lang.T(" geschrieben und zurückgelesen, Stand vorher: ", " written and read back, state before: ") + Path.GetFileName(r.Item2) : lastError) +
                          Lang.T(" (Freigabe ", " (clearance ") + c.Id + ")",
                          string.Join("\n", replies), beforeText, afterText);
            await RefreshAfterWrite(target);
            if (ok) ShowResult(Lang.T("Backup wiederhergestellt", "Backup restored"), Lang.T("Schalte den Drucker aus und wieder ein und klicke danach auf „Neu verbinden“.", "Switch the printer off and on again, then click “Reconnect”."));
        }

        // Liest nach einem Schreibvorgang Status und Zaehler neu, damit die Anzeige stimmt (auch nach einem Abbruch)
        async Task RefreshAfterWrite(EpsonPrinter target)
        {
            if (IsDisposed || target == null || target != printer) return;
            PrinterStatus st = null;
            var levels = new List<Tuple<string, double>>();
            SetBusy(true, Lang.T("Zustand neu lesen", "Reading state again"));
            try
            {
                await Task.Run(() =>
                {
                    st = target.ReadStatus();
                    foreach (var c in target.Model.Counters) levels.Add(Tuple.Create(c.Name, target.ReadPercent(c)));
                });
            }
            catch (Exception ex) { Log(Lang.T("Zustand nach dem Schreiben nicht lesbar: ", "State after writing not readable: ") + ex.Message); }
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
                            ? string.Format(Lang.T("Adresse {0}: {1} → {2} nicht übernommen. Antwort: {3}", "Address {0}: {1} → {2} not applied. Reply: {3}"), w.Item1, w.Item3, w.Item2, target.LastReply ?? Lang.T("(keine)", "(none)"))
                            : string.Format(Lang.T("Adresse {0}: {1} → {2} Ausgang unklar (keine Antwort oder Zurücklesen gescheitert). Letzte Antwort: {3}", "Address {0}: {1} → {2} outcome unclear (no reply or read-back failed). Last reply: {3}"),
                                            w.Item1, w.Item3, w.Item2, target.LastReply ?? Lang.T("(keine)", "(none)")));
                        throw;
                    }
                    replies.Add(string.Format(Lang.T("Adresse {0}: {1} → {2} zurückgelesen. Antwort: {3}", "Address {0}: {1} → {2} read back. Reply: {3}"), w.Item1, w.Item3, w.Item2, (target.LastReply ?? "").Split('\n')[0]));
                    done++;
                    Log(string.Format(Lang.T("  Adresse {0,4}: {1,3} → {2,3} geprüft", "  Address {0,4}: {1,3} → {2,3} checked"), w.Item1, w.Item3, w.Item2));
                }
            }
            catch (Exception ex)
            {
                string next = "";
                if (done < writes.Count)
                {
                    int a = writes[done].Item1;
                    next = !sending ? Lang.T(" Adresse ", " Address ") + a + Lang.T(" wurde nicht mehr geschrieben.", " was not written any more.")
                         : ex is WriteNotAppliedException ? Lang.T(" Adresse ", " Address ") + a + Lang.T(" hat den neuen Wert nicht übernommen.", " did not take the new value.")
                         : Lang.T(" Ob Adresse ", " Whether address ") + a + Lang.T(" noch geschrieben wurde, ist unklar.", " was still written is unclear.");
                }
                string msg = ex.Message + Lang.T("\n\nAbgebrochen nach ", "\n\nCancelled after ") + done + Lang.T(" von ", " of ") + writes.Count + Lang.T(" Bytes.", " bytes.") + next +
                             Lang.T(" Den vorherigen Stand kannst du mit „Backup wiederherstellen“ und der Datei ", " You can write the previous state back with “Restore backup” and the file ") + Path.GetFileName(backupFile) + Lang.T(" zurückschreiben.", ".");
                if (sending && !(ex is WriteNotAppliedException) && !(ex is NotSentException)) throw new WriteUnclearException(msg, ex);
                throw new IOException(msg, ex);
            }
        }

        // ------------------------------------------------------------ Druckerinfos

        async Task LoadInfoAsync()
        {
            if (busy) return;
            string host = SelectedHost();
            if (host == null) { MessageBox.Show(this, Lang.T("Bitte oben zuerst einen Drucker auswählen oder eine IP-Adresse eintragen.", "Please choose a printer above or type an IP address first."), Lang.T("Kein Drucker gewählt", "No printer chosen"), MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            List<InfoSection> info = null;
            infoRefreshBtn.Text = Lang.T("Rufe ab …", "Loading …");
            bool ok = await Run(Lang.T("Druckerinfos abrufen", "Get printer info"), () =>
            {
                // USB: die bestehende Verbindung nutzen, sonst eine neue oeffnen (nur lesen)
                var p = host == UsbHost && printer != null && printer.Snmp == usbLink && usbLink != null ? printer
                      : host == UsbHost ? new EpsonPrinter(OpenUsb())
                      : host == SimulatedPrinter.Host && simulator != null ? new EpsonPrinter(simulator) : new EpsonPrinter(host);
                p.Connect();
                info = p.CollectInfo();
            });
            infoRefreshBtn.Text = Lang.T("Infos abrufen", "Get info");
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
            Log(Lang.T("Druckerinfos abgerufen (", "Printer info loaded (") + info.Sum(s => s.Items.Count) + Lang.T(" Werte).", " values)."));
            UpdateButtons();
        }

        // Erste Spalte nach Inhalt (begrenzt), die zweite fuellt den Rest: keine waagerechte Bildlaufleiste, auch leer nicht
        void FitInfoColumns()
        {
            if (infoList.Columns.Count < 2 || infoList.ClientSize.Width <= 0) return;
            int w = TextRenderer.MeasureText(infoList.Columns[0].Text, Font).Width;
            foreach (ListViewItem item in infoList.Items)
                if (!"section".Equals(item.Tag)) w = Math.Max(w, TextRenderer.MeasureText(item.Text, Font).Width);
            infoList.Columns[0].Width = Math.Min(w + 36, Math.Max(Font.Height * 8, infoList.ClientSize.Width * 2 / 5));
            infoList.Columns[1].Width = Math.Max(0, infoList.ClientSize.Width - infoList.Columns[0].Width - 2);
            // wie beim Verlauf: eine alte waagerechte Leiste bleibt nach dem Verkleinern manchmal stehen
            if (infoList.IsHandleCreated) infoList.BeginInvoke(new Action(() => ShowScrollBar(infoList.Handle, 0 /* SB_HORZ */, false)));
        }

        void CopyText(string text, string done)
        {
            try { Clipboard.SetText(text); SetStatus(done); }
            catch (Exception ex) { SetStatus(Lang.T("Kopieren fehlgeschlagen: ", "Copy failed: ") + ex.Message); }
        }

        void SaveInfo()
        {
            if (lastInfo == null) return;
            using (var dlg = new SaveFileDialog { Filter = Lang.T("Textdatei (*.txt)|*.txt", "Text file (*.txt)|*.txt"), FileName = Lang.T("druckerinfos-", "printer-info-") + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt", Title = Lang.T("Druckerinfos speichern", "Save printer info") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, Lang.T("InkReset – Druckerinfos vom ", "InkReset – printer info from ") + DateTime.Now.ToString("g") + Environment.NewLine + Environment.NewLine + InfoSection.ToText(lastInfo));
                    SetStatus(Lang.T("Gespeichert: ", "Saved: ") + dlg.FileName);
                }
                catch (Exception ex) { SetStatus(Lang.T("Speichern fehlgeschlagen: ", "Save failed: ") + ex.Message); }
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
