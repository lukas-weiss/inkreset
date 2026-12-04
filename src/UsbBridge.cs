// InkReset: USB ueber den Python-Wrapper (inkreset-epc bridge, epson_print_conf + epson-usb).
// Die Bruecke ist nur die Leitung: Sie bekommt dieselben OIDs wie ueber das Netz und schickt die Antwort zurueck.
// Probelauf, Bestaetigung, Backup, Geraetepruefung und Ruecklesen bleiben unveraendert in InkReset.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace InkReset
{
    public class UsbBridgeSnmp : Snmp, IDisposable
    {
        public const string HelperName = "inkreset-epc.exe";
        public int StartTimeoutMs = 60000;     // PyInstaller-Einzeldatei entpackt sich beim ersten Start
        public int RequestTimeoutMs = 15000;

        readonly Process process;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly object gate = new object();
        Task<string> pendingLine;
        int nextId;

        public string Device { get; private set; }
        public string Backend { get; private set; }

        public override string Target { get { return "USB (" + Backend + ")"; } }
        public override string TargetLabel { get { return "Anschluss"; } }

        // Pfad der Hilfsdatei neben InkReset.exe, oder null wenn sie fehlt
        public static string FindHelper()
        {
            string dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            string path = Path.Combine(dir ?? ".", HelperName);
            return File.Exists(path) ? path : null;
        }

        // exe: Hilfsprogramm; prefixArgs: z.B. "-m inkreset_epc" wenn exe python.exe ist; options: z.B. "--device mock"
        public UsbBridgeSnmp(string exe, string prefixArgs = null, string options = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = ((prefixArgs ?? "") + " " + (options ?? "") + " bridge").Trim(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            process = Process.Start(psi);
            process.ErrorDataReceived += (s, e) => { };   // stderr leeren, damit der Puffer nie voll laeuft
            process.BeginErrorReadLine();
            Dictionary<string, object> hello;
            try { hello = ReadMessage(StartTimeoutMs); }
            catch (Exception) { Dispose(); throw; }
            object ready;
            if (hello == null || !hello.TryGetValue("ready", out ready) || !(ready is bool) || !(bool)ready)
            {
                string err = hello != null && hello.ContainsKey("error") ? Convert.ToString(hello["error"]) : "keine Antwort";
                Dispose();
                err = Clean(err);
                throw new IOException(err.StartsWith("USB") ? err : "USB: " + err);
            }
            Device = Clean(Convert.ToString(hello["device"]));
            Backend = hello.ContainsKey("backend") ? Clean(Convert.ToString(hello["backend"])) : "usb";
        }

        // Kein eigenes Wiederholen: retries wird bewusst ignoriert (USB wiederholt nichts von sich aus)
        public override SnmpValue GetValue(uint[] oid, int retries)
        {
            lock (gate)
            {
                if (process.HasExited) throw new IOException("USB: Die Verbindung zum Drucker ist beendet.");
                int id = ++nextId;
                string req = "{\"id\":" + id + ",\"oid\":\"" + string.Join(".", oid) + "\"}";
                try
                {
                    process.StandardInput.WriteLine(req);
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
                    if (msg.ContainsKey("timeout"))
                        throw new IOException("Keine Antwort vom Drucker über USB (" + Clean(Convert.ToString(msg["error"])) + ").");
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
            catch (Exception) { throw new IOException("USB: unverständliche Antwort der Hilfsdatei."); }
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
