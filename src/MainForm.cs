// InkReset: GUI (WinForms). Probelauf ist standardmaessig an; dann wird nur gelesen.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace InkReset
{
    public class MainForm : Form
    {
        readonly TextBox ipBox = new TextBox { Width = 150 };
        readonly Button searchBtn = new Button { Text = "Suchen", AutoSize = true };
        readonly Button connectBtn = new Button { Text = "Verbinden && auslesen", AutoSize = true };
        readonly Label infoLabel = new Label { AutoSize = true, Text = "Noch nicht verbunden." };
        readonly TableLayoutPanel padsTable = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
        readonly CheckBox dryRunBox = new CheckBox { Text = "Probelauf (Dry Run): nur anzeigen, was passieren würde, nichts an den Drucker schreiben", Checked = true, AutoSize = true };
        readonly Button tempResetBtn = new Button { Text = "Temporärer Reset (Epson-Funktion)", AutoSize = true, Enabled = false };
        readonly Button fullResetBtn = new Button { Text = "Zähler dauerhaft zurücksetzen", AutoSize = true, Enabled = false };
        readonly Button restoreBtn = new Button { Text = "Backup wiederherstellen …", AutoSize = true, Enabled = false };
        readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), BackColor = Color.White };

        EpsonPrinter printer;
        PrinterStatus status;
        bool eepromOk;

        static readonly string BackupFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "InkReset");

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        public MainForm()
        {
            Text = "InkReset – Tintenkissen-Zähler für Epson";
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(760, 600);
            MinimumSize = new Size(640, 480);
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // 1. Verbindung
            var conn = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = false };
            conn.Controls.Add(new Label { Text = "Drucker-IP:", AutoSize = true, Margin = new Padding(0, 7, 4, 0) });
            conn.Controls.Add(ipBox);
            conn.Controls.Add(searchBtn);
            conn.Controls.Add(connectBtn);
            root.Controls.Add(conn);

            // 2. Zustand
            var stateGroup = new GroupBox { Text = "Drucker", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10) };
            var stateInner = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            stateInner.Controls.Add(infoLabel);
            stateInner.Controls.Add(padsTable);
            stateGroup.Controls.Add(stateInner);
            root.Controls.Add(stateGroup);

            // 3. Aktionen
            var actGroup = new GroupBox { Text = "Zurücksetzen", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10) };
            var act = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            act.Controls.Add(dryRunBox);
            var btns = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            btns.Controls.Add(tempResetBtn);
            btns.Controls.Add(fullResetBtn);
            btns.Controls.Add(restoreBtn);
            act.Controls.Add(btns);
            act.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(700, 0),
                ForeColor = Color.DimGray,
                Text = "Wichtig: Ein Reset leert die Kissen nicht. Tausche sie oder leite das Abwasser in eine externe Flasche, sonst kann Tinte auslaufen. Den Drucker danach aus- und wieder einschalten.",
            });
            actGroup.Controls.Add(act);
            root.Controls.Add(actGroup);

            root.Controls.Add(new Label { Text = "Protokoll", AutoSize = true, Margin = new Padding(3, 8, 3, 2) });
            root.Controls.Add(log);
            Controls.Add(root);

            dryRunBox.CheckedChanged += (s, e) => UpdateButtons();
            searchBtn.Click += (s, e) => FindPrinterIp(true);
            connectBtn.Click += async (s, e) => await ConnectAsync();
            tempResetBtn.Click += async (s, e) => await TempResetAsync();
            fullResetBtn.Click += async (s, e) => await FullResetAsync();
            restoreBtn.Click += async (s, e) => await RestoreAsync();
            Shown += async (s, e) =>
            {
                FindPrinterIp(false);
                // --autoconnect: direkt verbinden und auslesen (nur lesen, fuer Tests)
                if (Environment.GetCommandLineArgs().Contains("--autoconnect")) await ConnectAsync();
            };
            UpdateButtons();
        }

        // ------------------------------------------------------------ Hilfen

        void Log(string text)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), text); return; }
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
        }

        bool DryRun { get { return dryRunBox.Checked; } }

        void SetBusy(bool busy)
        {
            UseWaitCursor = busy;
            connectBtn.Enabled = searchBtn.Enabled = ipBox.Enabled = !busy;
            if (busy) tempResetBtn.Enabled = fullResetBtn.Enabled = restoreBtn.Enabled = false;
            else UpdateButtons();
        }

        void UpdateButtons()
        {
            bool connected = printer != null && printer.Model != null;
            tempResetBtn.Enabled = connected && status != null && !string.IsNullOrEmpty(status.Serial);
            fullResetBtn.Enabled = connected && eepromOk;
            restoreBtn.Enabled = connected && eepromOk;
            string suffix = DryRun ? " (Probelauf)" : "";
            tempResetBtn.Text = "Temporärer Reset (Epson-Funktion)" + suffix;
            fullResetBtn.Text = "Zähler dauerhaft zurücksetzen" + suffix;
        }

        async Task Run(string what, Action work)
        {
            SetBusy(true);
            try { await Task.Run(work); }
            catch (Exception ex)
            {
                Log("FEHLER bei " + what + ": " + ex.Message);
                MessageBox.Show(this, ex.Message, "Fehler bei " + what, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { SetBusy(false); }
        }

        bool Confirm(string text)
        {
            return MessageBox.Show(this, text, "Bitte bestätigen", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        // Sucht die IP des Epson-Druckers aus den in Windows eingerichteten Druckerports.
        void FindPrinterIp(bool verbose)
        {
            try
            {
                var ports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                using (var q = new ManagementObjectSearcher("SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort"))
                    foreach (ManagementObject o in q.Get())
                        ports[(string)o["Name"]] = (string)o["HostAddress"];
                using (var q = new ManagementObjectSearcher("SELECT Name, PortName FROM Win32_Printer"))
                    foreach (ManagementObject o in q.Get())
                    {
                        string name = (string)o["Name"], port = (string)o["PortName"] ?? "";
                        if (name == null || name.IndexOf("EPSON", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string ip;
                        if (!ports.TryGetValue(port, out ip))
                        {
                            Match m = Regex.Match(port, @"\d+\.\d+\.\d+\.\d+");
                            ip = m.Success ? m.Value : null;
                        }
                        if (string.IsNullOrEmpty(ip)) continue;
                        ipBox.Text = ip;
                        Log("Drucker gefunden: " + name + " unter " + ip);
                        return;
                    }
                if (verbose) Log("Kein Epson-Netzwerkdrucker in Windows gefunden. Bitte IP von Hand eintragen (steht im Druckermenü unter WLAN-Einstellungen).");
            }
            catch (Exception ex)
            {
                if (verbose) Log("Suche fehlgeschlagen: " + ex.Message);
            }
        }

        // ------------------------------------------------------------ Verbinden

        async Task ConnectAsync()
        {
            string ip = ipBox.Text.Trim();
            if (ip.Length == 0) { Log("Bitte zuerst eine IP eintragen."); return; }
            printer = null; status = null; eepromOk = false;
            var levels = new List<Tuple<string, double>>();
            string firmware = null, eepromError = null;
            EpsonPrinter p = null;

            await Run("Verbinden", () =>
            {
                Log("Verbinde mit " + ip + " …");
                p = new EpsonPrinter(ip);
                string desc = p.Connect();
                Log("Gerät: " + desc);
                firmware = p.ReadFirmware();
                status = p.ReadStatus();
                if (p.Model == null) return;
                try
                {
                    foreach (var c in p.Model.Counters) levels.Add(Tuple.Create(c.Name, p.ReadPercent(c)));
                    eepromOk = true;
                }
                catch (Exception ex) { eepromError = ex.Message; }
            });
            if (p == null || p.Description == null) return;
            printer = p;
            ShowState(firmware, levels, eepromError);
            UpdateButtons();
        }

        void ShowState(string firmware, List<Tuple<string, double>> levels, string eepromError)
        {
            padsTable.Controls.Clear();
            padsTable.RowStyles.Clear();
            var lines = new List<string>();
            lines.Add("Gerät: " + printer.Description + (firmware != null ? "   Firmware: " + firmware : ""));
            if (printer.Model == null)
            {
                lines.Add("Dieses Modell kennt InkReset noch nicht. Unterstützt: " + string.Join(", ", PrinterModel.Known.Select(m => m.Name)));
                infoLabel.Text = string.Join(Environment.NewLine, lines);
                Log("Modell nicht unterstützt.");
                return;
            }
            if (status != null)
                lines.Add("Status: " + status.StatusText + (status.ErrorCode >= 0 ? " (Fehlercode " + status.ErrorCode + ")" : "") + "   Seriennummer: " + (status.Serial ?? "?"));
            infoLabel.Text = string.Join(Environment.NewLine, lines);

            if (status != null)
                foreach (var b in status.Boxes)
                {
                    string extra = b.ResetCount >= 0 ? ", Epson-Reset-Zähler " + b.ResetCount : "";
                    AddPadRow("Kissen " + b.Index + " (laut Drucker)", b.StateText + extra, b.State >= 2 ? Color.Firebrick : b.State == 1 ? Color.DarkOrange : Color.SeaGreen);
                    Log("Kissen " + b.Index + ": " + b.StateText + extra);
                }
            foreach (var l in levels)
            {
                AddPadRow(l.Item1 + " (EEPROM)", l.Item2.ToString("0.0") + " %", l.Item2 >= 100 ? Color.Firebrick : l.Item2 >= 90 ? Color.DarkOrange : Color.SeaGreen);
                Log(l.Item1 + ": " + l.Item2.ToString("0.00") + " %");
            }
            if (!eepromOk)
            {
                AddPadRow("EEPROM-Zugriff", "gesperrt: nur der temporäre Reset ist möglich", Color.DimGray);
                Log("EEPROM nicht lesbar: " + eepromError);
                Log("Diese Firmware sperrt den Zugriff über WLAN. Der temporäre Reset (Epson-Funktion) geht trotzdem.");
            }
        }

        void AddPadRow(string name, string value, Color color)
        {
            padsTable.Controls.Add(new Label { Text = name + ":", AutoSize = true, Margin = new Padding(0, 4, 12, 0) });
            padsTable.Controls.Add(new Label { Text = value, AutoSize = true, ForeColor = color, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 4, 0, 0) });
        }

        // ------------------------------------------------------------ Temporärer Reset (rw)

        async Task TempResetAsync()
        {
            string serial = status.Serial;
            if (DryRun)
            {
                byte[] payload = printer.TempResetPayload(serial);
                Log("PROBELAUF temporärer Reset:");
                Log("  Befehl \"rw\" mit Modus 01 00 und SHA-1 der Seriennummer " + serial);
                Log("  Daten: " + BitConverter.ToString(payload).Replace("-", " "));
                Log("  Es wurde nichts gesendet. Haken bei Probelauf entfernen, um es wirklich auszuführen.");
                return;
            }
            if (!Confirm("Epsons eingebauten temporären Reset jetzt ausführen?\n\n" +
                         "Der Drucker läuft danach wieder eine Weile, aber Epson begrenzt, wie oft das geht. " +
                         "Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.")) return;
            await Run("temporärer Reset", () =>
            {
                Log("Sende temporären Reset …");
                printer.TempReset(serial);
                Log("Der Drucker hat den Reset bestätigt. Bitte den Drucker aus- und wieder einschalten, dann neu verbinden.");
            });
        }

        // ------------------------------------------------------------ Dauerhafter Reset (EEPROM)

        async Task FullResetAsync()
        {
            bool dry = DryRun;
            if (!dry && !Confirm("Die Zähler im EEPROM jetzt dauerhaft zurücksetzen?\n\n" +
                                 "Vorher wird automatisch ein Backup in " + BackupFolder + " gespeichert.\n" +
                                 "Das Kissen bleibt voll: bitte tauschen oder einen externen Abfluss legen.")) return;
            await Run("Zurücksetzen", () =>
            {
                var model = printer.Model;
                var current = new Dictionary<int, byte>();
                foreach (int a in model.BackupAddresses()) current[a] = printer.ReadByte(a);
                if (dry)
                {
                    Log("PROBELAUF dauerhafter Reset, " + model.ResetValues.Count + " Bytes:");
                    foreach (var kv in model.ResetValues)
                        Log(string.Format("  Adresse {0,4}: jetzt {1,3}, würde {2,3} schreiben{3}", kv.Key, current[kv.Key], kv.Value, current[kv.Key] == kv.Value ? " (unverändert)" : ""));
                    Log("  Es wurde nichts geschrieben.");
                    return;
                }
                string file = Backup.Save(BackupFolder, printer, current);
                Log("Backup gespeichert: " + file);
                foreach (var kv in model.ResetValues)
                {
                    printer.WriteByte(kv.Key, kv.Value);
                    Log(string.Format("  Adresse {0,4}: {1,3} -> {2,3} geprüft", kv.Key, current[kv.Key], kv.Value));
                }
                Log("Fertig. Bitte den Drucker aus- und wieder einschalten, dann neu verbinden.");
            });
        }

        async Task RestoreAsync()
        {
            string file;
            using (var dlg = new OpenFileDialog { InitialDirectory = BackupFolder, Filter = "InkReset-Backup (*.txt)|*.txt" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            string model;
            Dictionary<int, byte> values;
            try { values = Backup.Load(file, printer.Model.BackupAddresses(), out model); }
            catch (Exception ex) { Log("Backup nicht lesbar: " + ex.Message); return; }
            if (model != printer.Model.Name)
            {
                Log("Das Backup gehört zu Modell " + (model ?? "?") + ", verbunden ist " + printer.Model.Name + ". Abgebrochen.");
                return;
            }
            bool dry = DryRun;
            if (!dry && !Confirm("Backup " + Path.GetFileName(file) + " zurückschreiben (" + values.Count + " Bytes)?")) return;
            await Run("Wiederherstellen", () =>
            {
                foreach (var kv in values)
                {
                    if (dry) { Log(string.Format("PROBELAUF  Adresse {0,4}: würde {1,3} schreiben", kv.Key, kv.Value)); continue; }
                    printer.WriteByte(kv.Key, kv.Value);
                    Log(string.Format("  Adresse {0,4}: {1,3} geprüft", kv.Key, kv.Value));
                }
                Log(dry ? "  Es wurde nichts geschrieben." : "Backup wiederhergestellt.");
            });
        }
    }
}
