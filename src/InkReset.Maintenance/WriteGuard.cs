// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Freigabe fuer echtes Schreiben (ADR-020).
// Ohne bestandenen Probelauf wird nichts geschrieben. Der Probelauf liest alles, was der echte Lauf braucht, prueft es
// und haelt das Ergebnis als WriteClearance fest: Geraet (Seriennummer, Firmware, Verbindung), Modell und Plan
// (Adresse, jetzt, neu). Die Freigabe gilt 5 Minuten und genau einmal. Direkt vor dem ersten Byte liest InkReset alles
// neu; weicht etwas ab, wird nichts geschrieben.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace InkReset.Maintenance
{
    public enum WriteKind { FullReset, Restore }

    // Entsteht nur im Probelauf (WriteGuard.DryRun) und wird beim Einloesen verbraucht. Von aussen nur lesbar: niemand
    // ausserhalb von Maintenance kann eine Freigabe bauen oder veraendern.
    public sealed class WriteClearance
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        internal WriteClearance() { }

        public WriteKind Kind { get; internal set; }
        public string Id { get; internal set; }
        public string SerialRaw { get; internal set; }
        public string Serial { get; internal set; }
        public string Firmware { get; internal set; }
        public string ModelName { get; internal set; }
        public string SourceHash { get; internal set; }   // nur Restore: SHA-256 der Backup-Datei
        public DateTime CreatedUtc { get; internal set; }
        public bool Used { get; internal set; }
        internal Snmp Link;
        // (Adresse, neuer Wert, jetziger Wert), nur was sich aendert
        public List<Tuple<int, byte, byte>> Plan { get; internal set; }
        // Alle schreibbaren Adressen mit ihrem jetzigen Wert, fuer das Backup und den Vergleich vor dem Schreiben
        public Dictionary<int, byte> Current { get; internal set; }
        public Dictionary<int, byte> SignatureValues { get; internal set; }

        public bool Expired(DateTime nowUtc) { return nowUtc - CreatedUtc > Lifetime || nowUtc < CreatedUtc; }

        // Passt die Freigabe zu dieser Aktion auf diesem verbundenen Geraet? Liest nichts.
        public bool Matches(EpsonPrinter p, WriteKind kind, string sourceHash, DateTime nowUtc)
        {
            return !Used && Kind == kind && p != null && ReferenceEquals(p.Snmp, Link) && p.Model != null && p.Model.Name == ModelName &&
                   !Expired(nowUtc) && (kind != WriteKind.Restore || sourceHash == SourceHash) && Plan.Count > 0;
        }
    }

    internal static class WriteGuard
    {
        static string Refuse(string de, string en) { throw new WriteRefusedException(Lang.T(de, en)); }

        static void CheckLink(EpsonPrinter p)
        {
            var h = p.Snmp as ITransportHealth;
            if (h != null && h.BrokenReason != null)
                Refuse("Die Verbindung zum Drucker war gestört (" + h.BrokenReason + "). Bitte neu verbinden und den Probelauf wiederholen.",
                       "The connection to the printer was disturbed (" + h.BrokenReason + "). Please reconnect and repeat the dry run.");
        }

        public static string FileHash(string file)
        {
            using (var sha = SHA256.Create())
            using (var s = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        public static string Hash(byte[] data) { return BitConverter.ToString(SHA256.HashData(data)).Replace("-", "").ToLowerInvariant(); }

        // Der Pflicht-Probelauf. targets: Adresse -> gewuenschter Wert. Sendet keinen Schreibbefehl.
        // Wirft WriteRefusedException mit dem Grund, wenn etwas nicht stimmt.
        public static WriteClearance DryRun(EpsonPrinter p, WriteKind kind, IDictionary<int, byte> targets, string sourceFile = null)
        {
            var m = p.Model;
            if (m == null || !m.Tested)
                Refuse("Dieses Modell ist nicht getestet. InkReset schreibt nur bei getesteten Modellen in den Speicher.",
                       "This model is not tested. InkReset only writes to the memory of tested models.");
            string problem = m.Problem();
            if (problem != null) Refuse("Die Modellwerte sind fehlerhaft (" + problem + "). Es wird nichts geschrieben.", "The model values are faulty (" + problem + "). Nothing is written.");
            CheckLink(p);
            if (targets == null || targets.Count == 0) Refuse("Es gibt nichts zu schreiben.", "There is nothing to write.");
            foreach (int a in targets.Keys)
                if (!m.CanWriteTo(a)) Refuse("Adresse " + a + " gehört nicht zu den schreibbaren Adressen dieses Modells.", "Address " + a + " is not one of this model's writable addresses.");

            string fw = p.ReadFirmware();
            if (fw == null || !m.TestedFirmware.Contains(fw))
                Refuse("Firmware " + (fw ?? "?") + " ist mit InkReset nicht getestet (getestet: " + string.Join(", ", m.TestedFirmware) + "). Nur lesen und der temporäre Reset sind möglich.",
                       "Firmware " + (fw ?? "?") + " has not been tested with InkReset (tested: " + string.Join(", ", m.TestedFirmware) + "). Only reading and the temporary reset are possible.");
            var st = p.ReadStatus();
            if (st == null || !st.Valid || string.IsNullOrEmpty(st.SerialRaw))
                Refuse("Der Drucker meldet keinen gültigen Status mit Seriennummer.", "The printer reports no valid status with a serial number.");

            var sig = new Dictionary<int, byte>();
            foreach (var kv in m.Signature)
            {
                byte v = p.ReadByte(kv.Key);
                if (!kv.Value.Contains(v))
                    Refuse("Kennbyte " + kv.Key + " hat den Wert " + v + ", erwartet " + string.Join(" oder ", kv.Value) + ". Das Gerät passt nicht zu den geprüften Werten; es wird nichts geschrieben.",
                           "Marker byte " + kv.Key + " has the value " + v + ", expected " + string.Join(" or ", kv.Value) + ". The device does not match the checked values; nothing is written.");
                sig[kv.Key] = v;
            }
            var current = new Dictionary<int, byte>();
            foreach (int a in m.BackupAddresses()) current[a] = p.ReadByte(a);

            // Plausibel ist ein Zaehler zwischen 0 und MaxPlausiblePercent, jetzt und nach dem Schreiben
            var after = new Dictionary<int, byte>(current);
            foreach (var kv in targets) after[kv.Key] = kv.Value;
            foreach (var c in m.Counters)
            {
                foreach (var state in new[] { current, after })
                {
                    double pct = Percent(c, state);
                    if (pct < 0 || pct > m.MaxPlausiblePercent)
                        Refuse(c.Name + ": " + pct.ToString("0.0") + " % ist nicht plausibel (erlaubt 0 bis " + m.MaxPlausiblePercent + " %). Es wird nichts geschrieben.",
                               c.Name + ": " + pct.ToString("0.0") + " % is not plausible (allowed 0 to " + m.MaxPlausiblePercent + " %). Nothing is written.");
                }
            }

            var plan = targets.Where(kv => current[kv.Key] != kv.Value).Select(kv => Tuple.Create(kv.Key, kv.Value, current[kv.Key])).OrderBy(t => t.Item1).ToList();
            var id = new byte[4];
            RandomNumberGenerator.Fill(id);
            return new WriteClearance
            {
                Kind = kind, Id = BitConverter.ToString(id).Replace("-", ""), SerialRaw = st.SerialRaw, Serial = st.Serial, Firmware = fw,
                ModelName = m.Name, SourceHash = sourceFile == null ? null : FileHash(sourceFile), CreatedUtc = DateTime.UtcNow,
                Link = p.Snmp, Plan = plan, Current = current, SignatureValues = sig,
            };
        }

        static double Percent(WasteCounter c, Dictionary<int, byte> values)
        {
            long raw = 0;
            for (int i = c.Addresses.Length - 1; i >= 0; i--) raw = (raw << 8) | values[c.Addresses[i]];
            return raw / c.Divider;
        }

        // Direkt vor dem ersten Byte: Freigabe pruefen, alles neu lesen und vergleichen, dann verbrauchen.
        public static void Redeem(EpsonPrinter p, WriteClearance c, WriteKind kind, string sourceHash, DateTime nowUtc)
        {
            if (c == null) Refuse("Zuerst einen Probelauf machen. Ohne bestandenen Probelauf schreibt InkReset nichts.", "Do a dry run first. Without a passed dry run InkReset writes nothing.");
            if (c.Used) Refuse("Diese Freigabe wurde schon verwendet. Bitte den Probelauf wiederholen.", "This clearance has already been used. Please repeat the dry run.");
            if (c.Kind != kind) Refuse("Der Probelauf gehört zu einer anderen Aktion. Bitte den Probelauf für diese Aktion machen.", "The dry run belongs to a different action. Please do the dry run for this action.");
            if (c.Expired(nowUtc)) Refuse("Der Probelauf ist älter als 5 Minuten. Bitte wiederholen.", "The dry run is older than 5 minutes. Please repeat it.");
            if (!ReferenceEquals(p.Snmp, c.Link) || p.Model == null || p.Model.Name != c.ModelName)
                Refuse("Der Probelauf gehört zu einer anderen Verbindung. Bitte wiederholen.", "The dry run belongs to a different connection. Please repeat it.");
            if (kind == WriteKind.Restore && sourceHash != c.SourceHash)
                Refuse("Die Backup-Datei ist nicht dieselbe wie beim Probelauf. Bitte den Probelauf mit dieser Datei machen.", "The backup file is not the same as in the dry run. Please do the dry run with this file.");
            if (c.Plan.Count == 0) Refuse("Es gibt nichts zu schreiben.", "There is nothing to write.");
            CheckLink(p);
            c.Used = true;   // ab hier verbraucht, auch wenn der Vergleich scheitert

            string fw = p.ReadFirmware();
            var st = p.ReadStatus();
            if (fw != c.Firmware || st == null || st.SerialRaw != c.SerialRaw)
                Refuse("Seit dem Probelauf meldet der Drucker eine andere Firmware oder Seriennummer. Es wurde nichts geschrieben.", "Since the dry run the printer reports a different firmware or serial number. Nothing was written.");
            foreach (var kv in c.SignatureValues)
                if (p.ReadByte(kv.Key) != kv.Value) Refuse("Kennbyte " + kv.Key + " hat sich seit dem Probelauf geändert. Es wurde nichts geschrieben.", "Marker byte " + kv.Key + " has changed since the dry run. Nothing was written.");
            foreach (var kv in c.Current)
                if (p.ReadByte(kv.Key) != kv.Value) Refuse("Adresse " + kv.Key + " hat sich seit dem Probelauf geändert. Es wurde nichts geschrieben. Bitte den Probelauf wiederholen.", "Address " + kv.Key + " has changed since the dry run. Nothing was written. Please repeat the dry run.");
            CheckLink(p);
        }

        // Temporaerer Reset nur, wenn der Drucker ein volles Kissen meldet. Nach einem angekommenen Reset meldet er „nicht
        // voll“; so wird er auch nach „Neu verbinden“ oder einem Neustart von InkReset nicht doppelt gesendet.
        public static bool TempResetNeeded(PrinterStatus st)
        {
            return st != null && st.Valid && !string.IsNullOrEmpty(st.SerialRaw) && st.Boxes.Any(b => b.State >= 2);
        }
    }

    // Backup schreiben, auf die Platte zwingen, neu laden und vergleichen. Erst dann darf geschrieben werden.
    internal static class VerifiedBackup
    {
        public static string Save(string folder, EpsonPrinter p, string serial, Dictionary<int, byte> values, string reason)
        {
            string file = Backup.Save(folder, p, serial, values, reason);
            Backup.Data back;
            try { back = Backup.Load(file, p.Model.BackupAddresses()); }
            catch (FormatException ex) { throw new WriteRefusedException(Lang.T("Das Backup ließ sich nicht zurücklesen (", "The backup could not be read back (") + ex.Message + Lang.T("). Es wurde nichts geschrieben.", "). Nothing was written.")); }
            bool same = back.Model == p.Model.Name && back.Serial == Snmp.Clean(serial ?? "?") && back.Values.Count == values.Count &&
                        values.All(kv => back.Values.ContainsKey(kv.Key) && back.Values[kv.Key] == kv.Value);
            if (!same) throw new WriteRefusedException(Lang.T("Das Backup weicht beim Zurücklesen ab. Es wurde nichts geschrieben.", "The backup differs when read back. Nothing was written."));
            return file;
        }
    }

    // Nur eine InkReset-Instanz schreibt gleichzeitig (Netz oder USB). Muss im selben Thread betreten und verlassen werden.
    internal sealed class WriteLock : IDisposable
    {
        public const string Name = "Local\\InkReset-Schreiben";
        Mutex mutex;

        WriteLock(Mutex m) { mutex = m; }

        // null, wenn gerade eine andere Instanz schreibt
        public static WriteLock TryEnter(string name = Name)
        {
            var m = new Mutex(false, name);
            bool got;
            try { got = m.WaitOne(0); }
            catch (AbandonedMutexException) { got = true; }   // die andere Instanz ist abgestuerzt: Sperre uebernehmen
            if (!got) { m.Dispose(); return null; }
            return new WriteLock(m);
        }

        public static WriteLock Enter()
        {
            var l = TryEnter();
            if (l == null) throw new WriteRefusedException(Lang.T("Eine andere InkReset-Instanz schreibt gerade. Es wurde nichts gesendet.", "Another InkReset instance is writing right now. Nothing was sent."));
            return l;
        }

        public void Dispose()
        {
            if (mutex == null) return;
            mutex.ReleaseMutex();
            mutex.Dispose();
            mutex = null;
        }
    }
}
