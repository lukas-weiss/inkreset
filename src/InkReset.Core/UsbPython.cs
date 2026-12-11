// InkReset: USB ueber die Library epson-usb im installierten Python.
// Die Library (Wheel von PyPI, Version und Hash in usb/requirements.txt) und usb/host.py stecken als Ressourcen in InkReset.Core (in der exe). InkReset startet
// python -I mit einem kurzen Lader und schickt beides ueber stdin; Python importiert die Library aus dem Speicher.
// Nichts wird entpackt, installiert oder auf die Platte geschrieben.
// host.py ist nur die Leitung: Es bekommt dieselben OIDs wie ueber das Netz und schickt die Antwort zurueck.
// Probelauf, Bestaetigung, Backup, Geraetepruefung und Zuruecklesen bleiben unveraendert in InkReset.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace InkReset
{
    // Ein installiertes Python ab 3.9 (py-Launcher, python.exe oder python3.exe aus PATH)
    public class PythonRuntime
    {
        public const int MinVersion = 309;
        public string Exe, PrefixArgs;
        public int Version;

        public string VersionText { get { return (Version / 100) + "." + (Version % 100); } }

        static readonly object Gate = new object();
        static bool searched;
        static PythonRuntime found;

        // Sucht einmal und merkt sich das Ergebnis; null, wenn kein passendes Python da ist
        public static PythonRuntime Find()
        {
            lock (Gate)
            {
                if (!searched) { found = Search(); searched = true; }
                return found;
            }
        }

        static PythonRuntime Search()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var name in new[] { "py.exe", "python.exe", "python3.exe" })
            {
                foreach (string dir in path.Split(';'))
                {
                    string d = dir.Trim().Trim('"');
                    if (d.Length == 0) continue;
                    try { if (!Path.IsPathRooted(d) || d.StartsWith("\\\\")) continue; }   // keine relativen Eintraege, keine Netzfreigaben
                    catch (ArgumentException) { continue; }
                    string exe;
                    try { exe = Path.Combine(d, name); } catch (ArgumentException) { continue; }
                    if (!seen.Add(exe) || !File.Exists(exe)) continue;
                    var py = new PythonRuntime { Exe = exe, PrefixArgs = name == "py.exe" ? "-3" : "" };
                    int v = py.Probe();
                    if (v >= MinVersion) { py.Version = v; return py; }
                }
            }
            return null;
        }

        // Version als 313 fuer 3.13; 0, wenn es kein echtes Python ist (z.B. der Store-Platzhalter ohne Python)
        int Probe()
        {
            try
            {
                var psi = new ProcessStartInfo(Exe, (PrefixArgs + " -I -c \"import sys;print(sys.version_info[0]*100+sys.version_info[1])\"").Trim())
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                };
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch (Exception) { } return 0; }
                    int v;
                    return p.ExitCode == 0 && output.Wait(2000) && int.TryParse(output.Result.Trim(), out v) ? v : 0;
                }
            }
            catch (Exception) { return 0; }
        }
    }

    // Der Befehl hat den Drucker sicher nicht erreicht (Senden an Python gescheitert)
    public class NotSentException : IOException
    {
        public NotSentException(string message) : base(message) { }
    }

    public class UsbSnmp : Snmp, IDisposable
    {
        public int StartTimeoutMs = 30000;
        public int RequestTimeoutMs = 60000;    // rw wartet in epson-usb bis zu 20 Antworten lang

        // Laedt host.py aus der ersten stdin-Zeile; keine Anfuehrungszeichen, damit die Kommandozeile eindeutig bleibt
        // LOADER-BEGIN
        public const string Loader =
            "import sys,json;sys.dont_write_bytecode=True;" +
            "[s.reconfigure(encoding='utf-8') for s in (sys.stdin,sys.stdout)];" +
            "b=json.loads(sys.stdin.readline());" +
            "exec(compile(b['host'],'InkReset.exe/host.py','exec'),{'__name__':'__main__','BUNDLE':b})";
        // LOADER-END

        readonly Process process;
        readonly object gate = new object();
        Task<string> pendingLine;
        int nextId;
        bool disposed;
        readonly Queue<string> stderrTail = new Queue<string>();   // letzte Zeilen von Python, fuer Fehlermeldungen

        public string Device { get; private set; }
        public string Backend { get; private set; }

        public override string Target { get { return "USB (" + Backend + ")"; } }
        public override string TargetLabel { get { return Lang.T("Anschluss", "Connection"); } }

        // device: null = Drucker am USB suchen; "mock" = der Test-Drucker aus epson-usb
        public UsbSnmp(PythonRuntime python, string device = null)
        {
            if (python == null)
                throw new IOException(Lang.T("Für USB wird Python ab Version 3.9 gebraucht. Installiere es (z.B. aus dem Microsoft Store) und starte InkReset neu. Über WLAN geht alles auch ohne Python.", "USB needs Python 3.9 or later. Install it (e.g. from the Microsoft Store) and restart InkReset. Over Wi-Fi everything works without Python."));
            var psi = new ProcessStartInfo
            {
                FileName = python.Exe,
                Arguments = (python.PrefixArgs + " -I -u -c \"" + Loader + "\"").Trim(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
            };
            process = Process.Start(psi);
            process.ErrorDataReceived += (s, e) =>   // stderr leeren (Puffer laeuft nie voll), letzte Zeilen merken
            {
                if (e.Data == null) return;
                lock (stderrTail) { stderrTail.Enqueue(e.Data); while (stderrTail.Count > 8) stderrTail.Dequeue(); }
            };
            process.BeginErrorReadLine();
            Dictionary<string, object> hello;
            try
            {
                string bundle = Ascii(JsonSerializer.Serialize(Bundle(device)));
                var send = Task.Run(() => { process.StandardInput.WriteLine(bundle); process.StandardInput.Flush(); });
                if (!send.Wait(StartTimeoutMs)) throw new IOException(Lang.T("USB: Python nimmt keine Daten an (Zeitüberschreitung beim Start).", "USB: Python does not accept data (timed out at start)."));
                hello = ReadMessage(StartTimeoutMs);
            }
            catch (AggregateException ex) { string t = StderrText(); Dispose(); throw new IOException(Lang.T("USB: Python ließ sich nicht starten (", "USB: Python could not be started (") + ex.InnerException.Message + ")" + t); }
            catch (Exception) { Dispose(); throw; }
            object ready;
            if (hello == null || !hello.TryGetValue("ready", out ready) || !(ready is bool) || !(bool)ready)
            {
                string err = hello != null && hello.ContainsKey("error") ? Clean(Convert.ToString(hello["error"])) : Lang.T("Python hat nicht geantwortet.", "Python did not answer.") + StderrText();
                Dispose();
                throw new IOException(err.StartsWith("USB") ? err : "USB: " + err);
            }
            Device = Clean(Convert.ToString(hello["device"]));
            Backend = hello.ContainsKey("backend") ? Clean(Convert.ToString(hello["backend"])) : "usb";
        }

        // host.py und die Module von epson-usb aus den Ressourcen dieser exe
        public static Dictionary<string, object> Bundle(string device)
        {
            var asm = Assembly.GetExecutingAssembly();
            var modules = new Dictionary<string, object>();
            var packages = new List<string>();
            string host = null;
            foreach (string res in asm.GetManifestResourceNames())
            {
                bool pkg = res.StartsWith("pkg/"), mod = res.StartsWith("py/");
                if (!pkg && !mod && res != "host.py") continue;
                string text;
                using (var s = asm.GetManifestResourceStream(res))
                using (var r = new StreamReader(s, Encoding.UTF8)) text = r.ReadToEnd();
                if (res == "host.py") { host = text; continue; }
                string name = res.Substring(pkg ? 4 : 3);
                modules[name] = text;
                if (pkg) packages.Add(name);
            }
            if (host == null || !modules.ContainsKey("epson_usb")) throw new IOException(Lang.T("USB: Die Library fehlt in dieser InkReset.exe.", "USB: The library is missing from this InkReset.exe."));
            return new Dictionary<string, object> { { "host", host }, { "modules", modules }, { "packages", packages }, { "device", device } };
        }

        string StderrText()
        {
            System.Threading.Thread.Sleep(100);   // letzte Zeilen nach dem Prozessende noch einsammeln
            lock (stderrTail) return stderrTail.Count == 0 ? "" : Lang.T(" Python meldet: ", " Python reports: ") + Clean(string.Join(" | ", stderrTail));
        }

        // Nur ASCII ueber stdin: Die Kodierung der Leitung ist dann egal
        static string Ascii(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                if (c < 128) sb.Append(c); else sb.Append("\\u").Append(((int)c).ToString("x4"));
            return sb.ToString();
        }

        // Kein eigenes Wiederholen: retries wird bewusst ignoriert, epson-usb wartet selbst auf die Antwort
        public override SnmpValue GetValue(uint[] oid, int retries)
        {
            lock (gate)
            {
                if (disposed || process.HasExited) throw new NotSentException(Lang.T("USB: Die Verbindung zum Drucker ist beendet.", "USB: The connection to the printer has ended."));
                int id = ++nextId;
                try
                {
                    process.StandardInput.WriteLine("{\"id\":" + id + ",\"oid\":\"" + string.Join(".", oid) + "\"}");
                    process.StandardInput.Flush();
                }
                catch (Exception ex) { throw new NotSentException(Lang.T("USB: Senden nicht möglich (", "USB: Sending not possible (") + ex.Message + ")."); }
                var deadline = DateTime.UtcNow.AddMilliseconds(RequestTimeoutMs);
                while (true)
                {
                    int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) throw new IOException(Lang.T("Keine Antwort vom Drucker über USB (Zeitüberschreitung).", "No reply from the printer over USB (timed out)."));
                    var msg = ReadMessage(left);
                    if (msg == null) throw new IOException(Lang.T("USB: Die Verbindung zum Drucker ist beendet.", "USB: The connection to the printer has ended."));
                    object rid;
                    if (!msg.TryGetValue("id", out rid) || rid == null)
                        throw new IOException("USB: " + Clean(Convert.ToString(msg.ContainsKey("error") ? msg["error"] : Lang.T("unerwartete Antwort", "unexpected reply"))));
                    if (Convert.ToInt32(rid) != id) continue;   // verspaetete Antwort auf eine abgelaufene Anfrage
                    if (msg.ContainsKey("timeout")) throw new IOException(Lang.T("Keine Antwort vom Drucker über USB.", "No reply from the printer over USB."));
                    if (msg.ContainsKey("missing")) return new SnmpValue { Tag = 0x80, Data = new byte[0] };
                    if (msg.ContainsKey("hex")) return new SnmpValue { Tag = 0x04, Data = FromHex(Convert.ToString(msg["hex"])) };
                    throw new IOException("USB: " + Clean(Convert.ToString(msg.ContainsKey("error") ? msg["error"] : Lang.T("unerwartete Antwort", "unexpected reply"))));
                }
            }
        }

        // Liest eine JSON-Zeile; null wenn der Prozess endet. Eine Zeile, die beim Timeout noch unterwegs ist, wird
        // beim naechsten Aufruf weiterverwendet, damit nichts verloren geht.
        Dictionary<string, object> ReadMessage(int timeoutMs)
        {
            if (pendingLine == null) pendingLine = process.StandardOutput.ReadLineAsync();
            string line;
            try
            {
                if (!pendingLine.Wait(timeoutMs)) throw new IOException(Lang.T("Keine Antwort vom Drucker über USB (Zeitüberschreitung).", "No reply from the printer over USB (timed out)."));
                line = pendingLine.Result;
                pendingLine = null;
            }
            catch (AggregateException ex)
            {
                pendingLine = null;   // eine gescheiterte Leseoperation nicht wiederverwenden
                throw new IOException(Lang.T("USB: Die Verbindung zu Python ist abgebrochen (", "USB: The connection to Python was lost (") + ex.InnerException.Message + ").");
            }
            if (line == null) return null;
            if (line.Length > 1 << 20) throw new IOException(Lang.T("USB: Antwort zu groß.", "USB: Reply too large."));
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException();
                return (Dictionary<string, object>)Plain(doc.RootElement);
            }
            catch (Exception) { throw new IOException(Lang.T("USB: unverständliche Antwort von Python.", "USB: Unreadable reply from Python.")); }
        }

        // JSON als einfache .NET-Werte: Objekt, Liste, string, bool, long/double oder null
        static object Plain(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object: return e.EnumerateObject().ToDictionary(p => p.Name, p => Plain(p.Value));
                case JsonValueKind.Array: return e.EnumerateArray().Select(Plain).ToList();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: return e.TryGetInt64(out long l) ? l : e.GetDouble();
                default: return null;
            }
        }

        static byte[] FromHex(string hex)
        {
            string h = hex ?? "";
            if (h.Length % 2 != 0 || h.Length > 1 << 16 || !h.All(Uri.IsHexDigit)) throw new IOException(Lang.T("USB: kaputte Antwort.", "USB: Broken reply."));
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(2 * i, 2), 16);
            return b;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { if (!process.HasExited) { process.StandardInput.Close(); if (!process.WaitForExit(3000)) process.Kill(); } }
            catch (Exception) { }
            process.Dispose();
        }
    }
}
