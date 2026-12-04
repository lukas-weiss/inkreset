// InkReset: USB ueber die Library epson-usb im installierten Python.
// Die Library (usb/epson_usb, unveraendert) und usb/host.py stecken als Ressourcen in der exe. InkReset startet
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
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace InkReset
{
    // Ein installiertes Python ab 3.9 (py-Launcher, python.exe oder python3.exe aus PATH)
    public class PythonRuntime
    {
        public const int MinVersion = 309;
        public string Exe, PrefixArgs;
        public int Version;

        public string VersionText { get { return (Version / 100) + "." + (Version % 100); } }

        static readonly object gate = new object();
        static bool searched;
        static PythonRuntime found;

        // Sucht einmal und merkt sich das Ergebnis; null, wenn kein passendes Python da ist
        public static PythonRuntime Find()
        {
            lock (gate)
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
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 1 << 24 };
        readonly object gate = new object();
        Task<string> pendingLine;
        int nextId;

        public string Device { get; private set; }
        public string Backend { get; private set; }

        public override string Target { get { return "USB (" + Backend + ")"; } }
        public override string TargetLabel { get { return "Anschluss"; } }

        // device: null = Drucker am USB suchen; "mock" = der Test-Drucker aus epson-usb
        public UsbSnmp(PythonRuntime python, string device = null)
        {
            if (python == null)
                throw new IOException("Für USB wird Python ab Version 3.9 gebraucht. Installiere es (z.B. aus dem Microsoft Store) und starte InkReset neu. Über WLAN geht alles auch ohne Python.");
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
            process.ErrorDataReceived += (s, e) => { };   // stderr leeren, damit der Puffer nie voll laeuft
            process.BeginErrorReadLine();
            Dictionary<string, object> hello;
            try
            {
                process.StandardInput.WriteLine(Ascii(json.Serialize(Bundle(device))));
                process.StandardInput.Flush();
                hello = ReadMessage(StartTimeoutMs);
            }
            catch (Exception) { Dispose(); throw; }
            object ready;
            if (hello == null || !hello.TryGetValue("ready", out ready) || !(ready is bool) || !(bool)ready)
            {
                string err = hello != null && hello.ContainsKey("error") ? Clean(Convert.ToString(hello["error"])) : "Python hat nicht geantwortet.";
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
            if (host == null || !modules.ContainsKey("epson_usb")) throw new IOException("USB: Die Library fehlt in dieser InkReset.exe.");
            return new Dictionary<string, object> { { "host", host }, { "modules", modules }, { "packages", packages }, { "device", device } };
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
                if (process.HasExited) throw new IOException("USB: Die Verbindung zum Drucker ist beendet.");
                int id = ++nextId;
                try
                {
                    process.StandardInput.WriteLine("{\"id\":" + id + ",\"oid\":\"" + string.Join(".", oid) + "\"}");
                    process.StandardInput.Flush();
                }
                catch (Exception ex) { throw new IOException("USB: Senden nicht möglich (" + ex.Message + ")."); }
                var deadline = DateTime.UtcNow.AddMilliseconds(RequestTimeoutMs);
                while (true)
                {
                    int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) throw new IOException("Keine Antwort vom Drucker über USB (Zeitüberschreitung).");
                    var msg = ReadMessage(left);
                    if (msg == null) throw new IOException("USB: Die Verbindung zum Drucker ist beendet.");
                    object rid;
                    if (!msg.TryGetValue("id", out rid) || rid == null)
                        throw new IOException("USB: " + Clean(Convert.ToString(msg.ContainsKey("error") ? msg["error"] : "unerwartete Antwort")));
                    if (Convert.ToInt32(rid) != id) continue;   // verspaetete Antwort auf eine abgelaufene Anfrage
                    if (msg.ContainsKey("timeout")) throw new IOException("Keine Antwort vom Drucker über USB.");
                    if (msg.ContainsKey("missing")) return new SnmpValue { Tag = 0x80, Data = new byte[0] };
                    if (msg.ContainsKey("hex")) return new SnmpValue { Tag = 0x04, Data = FromHex(Convert.ToString(msg["hex"])) };
                    throw new IOException("USB: " + Clean(Convert.ToString(msg.ContainsKey("error") ? msg["error"] : "unerwartete Antwort")));
                }
            }
        }

        // Liest eine JSON-Zeile; null wenn der Prozess endet. Eine Zeile, die beim Timeout noch unterwegs ist, wird
        // beim naechsten Aufruf weiterverwendet, damit nichts verloren geht.
        Dictionary<string, object> ReadMessage(int timeoutMs)
        {
            if (pendingLine == null) pendingLine = process.StandardOutput.ReadLineAsync();
            if (!pendingLine.Wait(timeoutMs)) throw new IOException("Keine Antwort vom Drucker über USB (Zeitüberschreitung).");
            string line = pendingLine.Result;
            pendingLine = null;
            if (line == null) return null;
            if (line.Length > 1 << 20) throw new IOException("USB: Antwort zu groß.");
            try { return json.Deserialize<Dictionary<string, object>>(line); }
            catch (Exception) { throw new IOException("USB: unverständliche Antwort von Python."); }
        }

        static byte[] FromHex(string hex)
        {
            string h = new string((hex ?? "").Where(Uri.IsHexDigit).ToArray());
            if (h.Length % 2 != 0) throw new IOException("USB: kaputte Antwort.");
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(2 * i, 2), 16);
            return b;
        }

        public void Dispose()
        {
            try { if (!process.HasExited) { process.StandardInput.Close(); if (!process.WaitForExit(3000)) process.Kill(); } }
            catch (Exception) { }
            process.Dispose();
        }
    }
}
