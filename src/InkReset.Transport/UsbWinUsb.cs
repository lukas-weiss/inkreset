// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// SPDX-FileCopyrightText: 2026 Onur Kesim and Ircama (D4 code, MIT, see Licenses/epson-usb.txt)
// InkReset: USB ueber WinUSB (ADR-018, ADR-019).
// Manche Epson-Drucker haben eine herstellereigene USB-Schnittstelle, an die Windows von sich aus den Microsoft-Treiber
// WinUSB bindet (beim ET-4800 Schnittstelle 2, „EPSON Utility“). Darueber spricht InkReset D4 (IEEE 1284.4) und auf
// Kanal 2 EPSON-CTRL, also dieselben Befehle wie in den OIDs ueber das Netz. Kein Treibertausch, keine Adminrechte.
//
// Der D4-Teil (D4Session) ist eine Portierung aus epson-usb 0.1.2, d4.py (MIT, Copyright (c) 2026 Onur Kesim und
// Ircama; Lizenztext in Licenses/epson-usb.txt, eingebettet in die exe). Bytes, Reihenfolge und Wartezeiten wie dort.
// Eigener Zusatz: Leere USB-Pakete (Zero-Length Packets) zaehlen nicht als Antwort. Der ET-4800 schickt beim Warten
// auf eine Antwort weit ueber tausend davon; wer sie als „nichts angekommen“ liest, bricht den Aufbau ab.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace InkReset.Transport
{
    // Der Befehl hat den Drucker sicher nicht erreicht (Verbindung schon beendet)
    public class NotSentException : IOException
    {
        public NotSentException(string message) : base(message) { }
    }

    // Was die Oberflaeche zur USB-Verbindung anzeigt
    public interface IUsbLink : IDisposable
    {
        string Device { get; }
        string Backend { get; }
    }

    // Eine Byte-Leitung zum Drucker (WinUSB oder ein Test-Double)
    internal interface IUsbPipe : IDisposable
    {
        void Write(byte[] data, int timeoutMs);
        byte[] Read(int maxLength, int timeoutMs);   // leer = in der Zeit nichts angekommen
    }

    internal class D4Exception : IOException
    {
        public D4Exception(string message) : base(message) { }
    }

    internal class D4Packet
    {
        public byte Psid, Ssid, Credit, Control;
        public int Length;
        public byte[] Payload;
    }

    // Wartezeiten in ms, wie in epson-usb (Timeouts). Scale verkuerzt sie fuer Tests.
    internal class D4Timeouts
    {
        public int StaleMs = 30, DrainMs = 300, EnterMs = 2500, InitMs = 2500, OpenMs = 2500, CreditMs = 1500, CreditAckMs = 1200,
            ReplyMs = 2000, WriteMs = 3000, ReadMax = 1024, Tries = 14, ServiceTries = 20, EnterPauseMs = 200,
            IdleMs = 5000;   // longest time to read until the line is quiet, or for one packet beyond its wait

        public static D4Timeouts Scale(double factor)
        {
            var t = new D4Timeouts();
            int S(int ms) { return Math.Max(1, (int)(ms * factor)); }
            t.StaleMs = S(t.StaleMs); t.DrainMs = S(t.DrainMs); t.EnterMs = S(t.EnterMs); t.InitMs = S(t.InitMs); t.OpenMs = S(t.OpenMs);
            t.CreditMs = S(t.CreditMs); t.CreditAckMs = S(t.CreditAckMs); t.ReplyMs = S(t.ReplyMs); t.WriteMs = S(t.WriteMs);
            t.IdleMs = S(t.IdleMs);
            t.EnterPauseMs = (int)(t.EnterPauseMs * factor);
            return t;
        }
    }

    // D4-Sitzung mit EPSON-CTRL auf Kanal 2 (Portierung aus epson-usb, d4.py)
    internal class D4Session
    {
        public const byte CtrlSocket = 0x02;
        public const byte InitialRevision = 0x20, Revision10 = 0x10;
        // „Paketmodus verlassen / D4 betreten“ (EJL). Die ersten vier Bytes sind der Laengenkopf des Windows-Druckkanals.
        public static readonly byte[] EnterSequence = Encoding.ASCII.GetBytes("\0\0\0\u001b\u0001@EJL 1284.4\n@EJL\n@EJL\n");

        readonly IUsbPipe pipe;
        readonly D4Timeouts t;
        byte[] buf = new byte[0];

        public byte Revision { get; private set; } = InitialRevision;
        public bool Connected { get; private set; }

        public D4Session(IUsbPipe pipe, D4Timeouts timeouts = null)
        {
            this.pipe = pipe;
            t = timeouts ?? new D4Timeouts();
        }

        public D4Timeouts Timeouts { get { return t; } }

        public static byte[] BuildPacket(byte psid, byte ssid, byte[] payload, byte credit = 0, byte control = 0)
        {
            int len = 6 + payload.Length;
            var p = new byte[len];
            p[0] = psid; p[1] = ssid; p[2] = (byte)(len >> 8); p[3] = (byte)len; p[4] = credit; p[5] = control;
            Array.Copy(payload, 0, p, 6, payload.Length);
            return p;
        }

        // Erstes Paket aus buf; null = noch nicht genug Bytes. Laenge unter 6: Kopf verbrauchen, leere Nutzlast.
        public static D4Packet ParsePacket(byte[] data, out byte[] rest)
        {
            rest = data;
            if (data.Length < 6) return null;
            int length = (data[2] << 8) | data[3];
            var p = new D4Packet { Psid = data[0], Ssid = data[1], Length = length, Credit = data[4], Control = data[5] };
            if (length < 6) { p.Payload = new byte[0]; rest = data.Skip(6).ToArray(); return p; }
            if (data.Length < length) return null;
            p.Payload = data.Skip(6).Take(length - 6).ToArray();
            rest = data.Skip(length).ToArray();
            return p;
        }

        bool Fill(int timeoutMs)
        {
            byte[] chunk = pipe.Read(t.ReadMax, timeoutMs);
            if (chunk == null || chunk.Length == 0) return false;
            buf = buf.Concat(chunk).ToArray();
            return true;
        }

        // A device that never stops sending must not hang InkReset or fill the memory: both loops that read until
        // the line is quiet stop after MaxIdleBytes or IdleMs.
        internal const int MaxIdleBytes = 64 * 1024;

        void CheckIdleLimit(long bytes, Stopwatch watch)
        {
            if (bytes > MaxIdleBytes || watch.ElapsedMilliseconds > t.IdleMs)
                throw new D4Exception(Lang.T("USB: Der Drucker sendet ununterbrochen Daten.", "USB: The printer keeps sending data."));
        }

        void CheckPacketTime(Stopwatch watch, int timeoutMs)
        {
            if (watch.ElapsedMilliseconds > (long)timeoutMs + t.IdleMs)
                throw new D4Exception(Lang.T("USB: Der Drucker sendet ein Paket zu langsam.", "USB: The printer sends a packet too slowly."));
        }

        void Drain(int ms)
        {
            var watch = Stopwatch.StartNew();
            long total = 0;
            while (true)
            {
                var c = pipe.Read(t.ReadMax, ms);
                if (c == null || c.Length == 0) break;
                total += c.Length;
                CheckIdleLimit(total, watch);
            }
            buf = new byte[0];
        }

        void Send(byte psid, byte ssid, byte[] payload, byte credit = 0, byte control = 0)
        {
            pipe.Write(BuildPacket(psid, ssid, payload, credit, control), t.WriteMs);
        }

        // null = in der Frist kam nichts. Ein angefangenes, nicht vollstaendiges Paket ist ein Fehler (ADR-020): danach
        // liesse sich der Anfang des naechsten Pakets nicht mehr sicher finden.
        // A device that sends one byte per wait must not hold a request for minutes: one packet may take at most the
        // wait plus IdleMs (reviews of PR #4).
        D4Packet Recv(int timeoutMs)
        {
            var watch = Stopwatch.StartNew();
            while (buf.Length < 6)
            {
                if (!Fill(timeoutMs))
                {
                    if (buf.Length == 0) return null;
                    throw new D4Exception("D4: abgeschnittenes Paket (" + buf.Length + " Byte)");
                }
                CheckPacketTime(watch, timeoutMs);
            }
            byte[] rest;
            var p = ParsePacket(buf, out rest);
            while (p == null)   // der Kopf kuendigt mehr Nutzlast an
            {
                if (!Fill(timeoutMs)) throw new D4Exception("D4: abgeschnittenes Paket (" + buf.Length + " Byte)");
                CheckPacketTime(watch, timeoutMs);
                p = ParsePacket(buf, out rest);
            }
            buf = rest;
            return p;
        }

        // Vor jeder Anfrage: Liegt noch eine Antwort auf Kanal 2 in der Leitung, gehoert sie zu keiner Anfrage mehr.
        // Dann ist die Sitzung nicht mehr eindeutig und wird abgebrochen (ADR-020). Steuerpakete auf Kanal 0 sind harmlos.
        void CheckNoStaleReply()
        {
            var watch = Stopwatch.StartNew();
            while (Fill(t.StaleMs)) CheckIdleLimit(buf.Length, watch);
            while (buf.Length > 0)
            {
                var p = Recv(0);
                if (p == null) break;
                if (p.Psid == CtrlSocket && p.Payload.Length > 0)
                    throw new D4Exception("D4: unerwartete Antwort auf Kanal 2 vor der Anfrage");
            }
        }

        public byte Connect()
        {
            Drain(t.DrainMs);
            pipe.Write(EnterSequence, t.WriteMs);
            if (t.EnterPauseMs > 0) Thread.Sleep(t.EnterPauseMs);
            Recv(t.EnterMs);   // Antwort auf den Einstieg, wird nicht ausgewertet
            byte rev = InitialRevision;
            bool ok = false;
            for (int i = 0; i < 3; i++)
            {
                Send(0, 0, new byte[] { 0x00, rev }, 1);
                var reply = Recv(t.InitMs);
                byte[] pl = reply == null ? new byte[0] : reply.Payload;
                if (pl.Length >= 3 && pl[0] == 0x80)
                {
                    if (pl[1] == 0x00) { ok = true; break; }
                    if (pl[2] != 0 && pl[2] != rev) { rev = pl[2]; continue; }   // der Drucker nennt seine Revision
                }
                break;
            }
            if (!ok) throw new D4Exception(string.Format("D4 Init failed (the printer did not answer D4). Tried revision 0x{0:x2}.", rev));
            Revision = rev;
            OpenChannel();
            Connected = true;
            return rev;
        }

        void OpenChannel()
        {
            byte[] payload = Revision == Revision10
                ? new byte[] { 0x01, 0x02, CtrlSocket, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 }   // 0x10: mit initCredit
                : new byte[] { 0x01, 0x02, CtrlSocket, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00 };
            Send(0, 0, payload, 1);
            var reply = Recv(t.OpenMs);
            byte[] pl = reply == null ? new byte[0] : reply.Payload;
            if (!(pl.Length >= 2 && pl[0] == 0x81 && pl[1] == 0x00))
                throw new D4Exception("D4 OpenChannel failed on socket 2: " + BitConverter.ToString(pl));
        }

        void CreditRequest()
        {
            byte[] payload = Revision == Revision10
                ? new byte[] { 0x04, 0x02, CtrlSocket, 0x00, 0x80, 0xFF, 0xFF }
                : new byte[] { 0x04, 0x02, CtrlSocket, 0x00, 0x08 };
            Send(0, 0, payload, 1);
            for (int i = 0; i < 4; i++)
            {
                var reply = Recv(t.CreditMs);
                if (reply == null) break;
                if (reply.Payload.Length > 0 && reply.Payload[0] == 0x84) break;
            }
        }

        // Ein EPSON-CTRL-Frame (Name, Laenge little endian, Nutzlast) auf Kanal 2; null = keine Antwort
        public byte[] Request(byte[] frame, int tries = -1)
        {
            if (tries < 0) tries = t.Tries;
            CheckNoStaleReply();
            CreditRequest();
            Send(0, 0, new byte[] { 0x03, 0x02, CtrlSocket, 0x00, 0x08 }, 1);   // dem Drucker Antwort-Credit geben
            Recv(t.CreditAckMs);
            Send(CtrlSocket, CtrlSocket, frame, 8);
            for (int i = 0; i < tries; i++)
            {
                var p = Recv(t.ReplyMs);
                if (p == null) continue;
                if (p.Psid == CtrlSocket && p.Payload.Length > 0) return p.Payload;
            }
            return null;
        }
    }

    // WinUSB-Leitung zu einer herstellereigenen Schnittstelle eines Epson-Druckers
    internal sealed class WinUsbPipe : IUsbPipe
    {
        const uint GenericReadWrite = 0xC0000000, ShareReadWrite = 3, OpenExisting = 3, FlagsOverlappedNormal = 0x40000080;
        const uint PipeTransferTimeout = 0x03;
        const int ErrorSemTimeout = 121;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct InterfaceDescriptor
        {
            public byte Length, DescriptorType, InterfaceNumber, AlternateSetting, NumEndpoints, InterfaceClass,
                InterfaceSubClass, InterfaceProtocol, Interface;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PipeInformation
        {
            public int PipeType;
            public byte PipeId;
            public ushort MaximumPacketSize;
            public byte Interval;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_Initialize(SafeFileHandle device, out IntPtr handle);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_Free(IntPtr handle);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_QueryInterfaceSettings(IntPtr handle, byte alternate, out InterfaceDescriptor descriptor);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_QueryPipe(IntPtr handle, byte alternate, byte index, out PipeInformation info);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_SetPipePolicy(IntPtr handle, byte pipe, uint policy, uint length, ref uint value);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_WritePipe(IntPtr handle, byte pipe, byte[] buffer, uint length, out uint transferred, IntPtr overlapped);
        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_ReadPipe(IntPtr handle, byte pipe, byte[] buffer, uint length, out uint transferred, IntPtr overlapped);

        readonly SafeFileHandle file;
        IntPtr usb;
        readonly byte endpointIn, endpointOut;
        public string Path { get; private set; }
        public int EmptyPackets { get; private set; }   // gezaehlte Zero-Length Packets, fuer die Diagnose

        public WinUsbPipe(string path)
        {
            Path = path;
            file = CreateFileW(path, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, FlagsOverlappedNormal, IntPtr.Zero);
            if (file.IsInvalid) throw new IOException("WinUSB: CreateFile " + Marshal.GetLastWin32Error());
            if (!WinUsb_Initialize(file, out usb)) { int e = Marshal.GetLastWin32Error(); file.Dispose(); throw new IOException("WinUSB: Initialize " + e); }
            InterfaceDescriptor d;
            if (WinUsb_QueryInterfaceSettings(usb, 0, out d))
                for (byte i = 0; i < d.NumEndpoints; i++)
                {
                    PipeInformation p;
                    if (!WinUsb_QueryPipe(usb, 0, i, out p) || p.PipeType != 2) continue;   // nur Bulk
                    if ((p.PipeId & 0x80) != 0) endpointIn = p.PipeId; else endpointOut = p.PipeId;
                }
            if (endpointIn == 0 || endpointOut == 0) { Dispose(); throw new IOException("WinUSB: keine Bulk-Endpunkte"); }
        }

        void SetTimeout(byte pipe, int ms)
        {
            uint v = (uint)Math.Max(1, ms);
            // Ohne Frist koennte ReadPipe ewig warten, auch mitten im Schreiben
            if (!WinUsb_SetPipePolicy(usb, pipe, PipeTransferTimeout, 4, ref v))
                throw new IOException("WinUSB: SetPipePolicy " + Marshal.GetLastWin32Error());
        }

        public void Write(byte[] data, int timeoutMs)
        {
            SetTimeout(endpointOut, timeoutMs);
            uint n;
            if (!WinUsb_WritePipe(usb, endpointOut, data, (uint)data.Length, out n, IntPtr.Zero))
                throw new IOException("WinUSB: WritePipe " + Marshal.GetLastWin32Error());
            if (n != data.Length) throw new IOException("WinUSB: nur " + n + " von " + data.Length + " Bytes gesendet");
        }

        public byte[] Read(int maxLength, int timeoutMs)
        {
            return ReadSkippingEmpty(left =>
            {
                SetTimeout(endpointIn, left);
                var b = new byte[maxLength];
                uint n;
                if (!WinUsb_ReadPipe(usb, endpointIn, b, (uint)maxLength, out n, IntPtr.Zero))
                {
                    int e = Marshal.GetLastWin32Error();
                    if (e == ErrorSemTimeout) return null;
                    throw new IOException("WinUSB: ReadPipe " + e);
                }
                if (n == 0) EmptyPackets++;
                return b.Take((int)n).ToArray();
            }, timeoutMs);
        }

        // Liest, bis Daten kommen oder die Zeit um ist. rawRead(restMs): null = Zeitueberschreitung, leer = leeres Paket.
        public static byte[] ReadSkippingEmpty(Func<int, byte[]> rawRead, int timeoutMs)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                int left = timeoutMs - (int)watch.ElapsedMilliseconds;
                if (left <= 0) return new byte[0];
                byte[] b = rawRead(left);
                if (b == null) return new byte[0];
                if (b.Length > 0) return b;
            }
        }

        public void Dispose()
        {
            if (usb != IntPtr.Zero) { WinUsb_Free(usb); usb = IntPtr.Zero; }
            file.Dispose();
        }

        // Geraetepfade aller Epson-Schnittstellen mit WinUSB-Treiber, aus der Registrierung (lesbar ohne Adminrechte).
        // Auch Eintraege nicht angeschlossener Geraete stehen dort; deren Pfad laesst sich nur nicht oeffnen.
        public static List<string> FindEpson()
        {
            var result = new List<string>();
            if (!OperatingSystem.IsWindows()) return result;
            try
            {
                using var usbKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
                if (usbKey == null) return result;
                foreach (string dev in usbKey.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(dev, @"^VID_04B8&PID_[0-9A-F]{4}&MI_[0-9A-F]{2}$", RegexOptions.IgnoreCase)) continue;
                    using var devKey = usbKey.OpenSubKey(dev);
                    if (devKey == null) continue;
                    foreach (string inst in devKey.GetSubKeyNames())
                    {
                        using var instKey = devKey.OpenSubKey(inst);
                        if (instKey == null || !"WINUSB".Equals(instKey.GetValue("Service") as string, StringComparison.OrdinalIgnoreCase)) continue;
                        using var par = instKey.OpenSubKey("Device Parameters");
                        string guid = par == null ? null : par.GetValue("DeviceInterfaceGUID") as string
                            ?? (par.GetValue("DeviceInterfaceGUIDs") as string[] ?? new string[0]).FirstOrDefault();
                        if (string.IsNullOrEmpty(guid) || !Regex.IsMatch(guid, @"^\{[0-9A-Fa-f-]{36}\}$")) continue;
                        result.Add(@"\\?\USB#" + dev + "#" + inst + "#" + guid.ToLowerInvariant());
                    }
                }
            }
            catch (Exception) { }   // Registrierung nicht lesbar: dann eben kein WinUSB
            return result;
        }

        // Ein angeschlossener Epson-Drucker mit WinUSB-Schnittstelle? (fuer die Druckerauswahl beim Start)
        public static bool AnyPresent()
        {
            foreach (string path in FindEpson())
            {
                try { using (new WinUsbPipe(path)) return true; }
                catch (IOException) { }
            }
            return false;
        }
    }

    // Einstieg fuer „Drucker am USB-Kabel“: nur WinUSB (ADR-018, ADR-019). Ohne WinUSB-Schnittstelle gibt es kein USB.
    public static class UsbConnection
    {
        // Gibt es einen Epson-Drucker mit WinUSB-Schnittstelle? Nur lesen, oeffnet nichts.
        public static bool AnyPresent() { return WinUsbPipe.AnyPresent(); }

        public static Snmp Open(Action<string> log)
        {
            var errors = new List<string>();
            var w = WinUsbSnmp.Open(errors);
            if (w != null) return w;
            foreach (string e in errors) log("WinUSB: " + e);
            if (errors.Count > 0) throw new IOException(Lang.T("USB: Der Drucker antwortet über WinUSB nicht (", "USB: The printer does not answer via WinUSB (") + errors[0] + ").");
            throw new IOException(Lang.T("Kein Epson-Drucker mit WinUSB-Schnittstelle am USB-Kabel gefunden. Ist er angeschlossen, eingeschaltet und am Drucker die PC-Verbindung über USB eingeschaltet? Ohne diese Schnittstelle geht nur das WLAN.",
                                         "No Epson printer with a WinUSB interface found on the USB cable. Is it connected, switched on and is the PC connection via USB enabled on the printer? Without this interface only Wi-Fi works."));
        }
    }

    // USB ueber WinUSB: nimmt dieselben OIDs wie das Netz und schickt die EPSON-CTRL-Befehle darin ueber D4
    internal class WinUsbSnmp : Snmp, IUsbLink, ITransportHealth
    {
        public const string HrDeviceDescr = "1.3.6.1.2.1.25.3.2.1.3.1", SysDescr = "1.3.6.1.2.1.1.1.0";
        static readonly uint[] CtrlPrefix = ParseOid("1.3.6.1.4.1.1248.1.2.2.44.1.1.2.1");

        readonly IUsbPipe pipe;
        readonly D4Session session;
        readonly object gate = new object();
        bool disposed;
        string broken;

        // Nach jeder Stoerung (Fehler, keine Antwort, unerwartete Daten) gesperrt, bis neu verbunden wird (ADR-020)
        public string BrokenReason { get { lock (gate) return broken; } }

        public string Device { get; private set; }
        public string Backend { get { return "WinUSB"; } }
        public override string Target { get { return "USB (WinUSB)"; } }
        public override string TargetLabel { get { return Lang.T("Anschluss", "Connection"); } }

        // Uebernimmt die Leitung: baut D4 auf und fragt den Geraetenamen ab. Bei Fehlern wird die Leitung geschlossen.
        public WinUsbSnmp(IUsbPipe pipe, D4Timeouts timeouts = null)
        {
            this.pipe = pipe;
            try
            {
                session = new D4Session(pipe, timeouts);
                session.Connect();
                Device = DeviceName(session.Request(Frame("di", new byte[] { 0x01 })));
                if (Device == null) throw new IOException(Lang.T("Der Drucker am USB-Kabel meldet keinen Gerätenamen.", "The printer on the USB cable reports no device name."));
            }
            catch (Exception) { pipe.Dispose(); throw; }
        }

        // Erster Drucker, der ueber WinUSB auf D4 antwortet; null, wenn es keine WinUSB-Schnittstelle von Epson gibt
        // Sind mehrere angeschlossen, wird keiner genommen: welcher gemeint ist, waere sonst Zufall (ADR-020).
        public static WinUsbSnmp Open(List<string> errors)
        {
            var found = new List<WinUsbSnmp>();
            foreach (string path in WinUsbPipe.FindEpson())
            {
                WinUsbPipe p;
                try { p = new WinUsbPipe(path); }
                catch (IOException) { continue; }   // nicht angeschlossen
                try { found.Add(new WinUsbSnmp(p)); }
                catch (IOException ex) { errors.Add(ex.Message); }
            }
            return Single(found);
        }

        internal static WinUsbSnmp Single(List<WinUsbSnmp> found)
        {
            if (found.Count <= 1) return found.FirstOrDefault();
            string names = string.Join(", ", found.Select(f => f.Device));
            foreach (var f in found) f.Dispose();
            throw new IOException(Lang.T("Am USB hängen mehrere Epson-Drucker (", "Several Epson printers are connected via USB (") + names +
                                  Lang.T("). Schließe nur den an, den du zurücksetzen willst.", "). Connect only the one you want to reset."));
        }

        static byte[] Frame(string name, byte[] payload)
        {
            var f = new List<byte> { (byte)name[0], (byte)name[1], (byte)(payload.Length & 0xFF), (byte)(payload.Length >> 8) };
            f.AddRange(payload);
            return f.ToArray();
        }

        // Geraetename aus der Geraete-ID (di): MDL:ET-4800 Series; → EPSON ET-4800 Series
        public static string DeviceName(byte[] reply)
        {
            if (reply == null) return null;
            var m = Regex.Match(Encoding.GetEncoding("ISO-8859-1").GetString(reply), "MDL:([^;]*);");
            if (!m.Success) return null;
            string name = new string(m.Groups[1].Value.Where(c => c >= 0x20 && c < 0x7F).ToArray()).Trim();
            if (name.Length > 100) name = name.Substring(0, 100);
            return name.Length == 0 ? null : name.StartsWith("EPSON", StringComparison.OrdinalIgnoreCase) ? name : "EPSON " + name;
        }

        // Kein eigenes Wiederholen (retries wird ignoriert), D4 wartet selbst auf die Antwort
        internal override SnmpValue GetValue(uint[] oid, int retries)
        {
            lock (gate)
            {
                if (disposed) throw new NotSentException(Lang.T("USB: Die Verbindung zum Drucker ist beendet.", "USB: The connection to the printer has ended."));
                if (broken != null) throw new NotSentException(Lang.T("USB: Die Verbindung war gestört (", "USB: The connection was disturbed (") + broken + Lang.T("). Bitte neu verbinden.", "). Please reconnect."));
                string text = string.Join(".", oid);
                if (text == HrDeviceDescr || text == SysDescr) return new SnmpValue { Tag = 0x04, Data = Encoding.ASCII.GetBytes(Device) };
                if (oid.Length < CtrlPrefix.Length + 4 || !oid.Take(CtrlPrefix.Length).SequenceEqual(CtrlPrefix) || oid.Skip(CtrlPrefix.Length).Any(x => x > 255))
                    return new SnmpValue { Tag = 0x80, Data = new byte[0] };   // Standard-MIB gibt es ueber USB nicht
                byte[] frame = oid.Skip(CtrlPrefix.Length).Select(x => (byte)x).ToArray();
                if (frame.Length != 4 + (frame[2] | frame[3] << 8)) throw new IOException(Lang.T("USB: ungültiger Befehl.", "USB: Invalid command."));
                int tries = frame[0] == 'r' && frame[1] == 'w' ? session.Timeouts.ServiceTries : session.Timeouts.Tries;
                byte[] reply;
                try { reply = session.Request(frame, tries); }
                // Any failure leaves the session in an unknown state, not only an IOException (ADR-020). NotSentException
                // means nothing was sent, so the session is still clear.
                catch (Exception ex) when (!(ex is NotSentException))
                {
                    broken = ex.Message;
                    throw new IOException(Lang.T("USB: Verbindung zum Drucker gestört (", "USB: Connection to the printer disturbed (") + ex.Message + Lang.T("). Bitte neu verbinden.", "). Please reconnect."), ex);
                }
                if (reply == null)
                {
                    broken = Lang.T("keine Antwort", "no reply");
                    throw new IOException(Lang.T("Keine Antwort vom Drucker über USB. Bitte neu verbinden.", "No reply from the printer over USB. Please reconnect."));
                }
                return new SnmpValue { Tag = 0x04, Data = reply };
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                pipe.Dispose();
            }
        }
    }
}
