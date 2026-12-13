// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: die Wartungsablaeufe (temporaerer Reset, dauerhafter Reset, Wiederherstellen) ohne Oberflaeche.
// Eine Instanz gehoert zu genau einer Verbindung. Sie haelt die Freigaben aus dem Probelauf (ADR-020), nimmt die Sperre,
// liest den Zustand vorher und nachher, sichert, schreibt Byte fuer Byte und meldet jedes Ergebnis an die Zuhoerer
// (der Verlauf ist einer davon). Rueckfragen an den Nutzer stellt die Oberflaeche vorher; die Pruefungen hier gelten
// trotzdem, auch wenn ein Aufrufer sie vergisst.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace InkReset.Maintenance
{
    public enum MaintenanceAction { TempReset, FullReset, Restore }

    public enum MaintenanceResult { Confirmed, Done, Failed, Unclear }

    // Ergebnis einer echten Aktion (nie eines Probelaufs), fuer den Verlauf
    public sealed class MaintenanceRecord
    {
        public MaintenanceAction Action { get; init; }
        public MaintenanceResult Result { get; init; }
        public string Device { get; init; }
        public string Address { get; init; }
        public string Serial { get; init; }
        public string Details { get; init; }
        public string Answer { get; init; }
        public string Before { get; init; }
        public string After { get; init; }
    }

    // Wird nach jeder echten Aktion aufgerufen, im selben Thread wie die Aktion. Darf nicht werfen.
    public interface IMaintenanceListener
    {
        void Recorded(MaintenanceRecord record);
    }

    public sealed class TempResetOutcome
    {
        public int ResetsBefore { get; init; }
        public PrinterStatus After { get; init; }   // null, wenn der Status danach nicht lesbar war
    }

    // Eine geladene und zum verbundenen Geraet passende Backup-Datei
    // Only LoadRestore creates one, so model, serial number and completeness are always checked (reviews of PR #4)
    public sealed class RestoreSource
    {
        internal RestoreSource() { }
        public string File { get; internal init; }
        public string Hash { get; internal init; }
        public IReadOnlyDictionary<int, byte> Values { get; internal init; }
        public string Name { get { return Path.GetFileName(File); } }
    }

    // Die Backup-Datei gehoert zu einem anderen Modell oder Geraet
    public class BackupMismatchException : NotSentException
    {
        public BackupMismatchException(string message) : base(message) { }
    }

    public sealed class MaintenanceService
    {
        readonly Func<string> backupFolder;
        readonly Action<string> log;
        readonly IMaintenanceListener listener;
        readonly object gate = new object();

        string tempDryRunSerial;
        DateTime tempDryRunUtc;
        WriteClearance clearance;

        // backupFolder: wohin Backups vor dem Schreiben gehen; log: Protokollzeilen (aus jedem Thread)
        public MaintenanceService(EpsonPrinter printer, Func<string> backupFolder, Action<string> log, IMaintenanceListener listener)
        {
            Printer = printer ?? throw new ArgumentNullException(nameof(printer));
            this.backupFolder = backupFolder ?? throw new ArgumentNullException(nameof(backupFolder));
            this.log = log ?? (_ => { });
            this.listener = listener;
        }

        public EpsonPrinter Printer { get; }

        // Ein temporaerer Reset wurde auf dieser Verbindung schon versucht: erst nach „Neu verbinden“ wieder
        public bool TempResetSent { get; private set; }

        // Freigabe aus dem letzten bestandenen Probelauf des dauerhaften Resets oder Wiederherstellens; null = keine
        public WriteClearance Clearance { get { lock (gate) return clearance; } }

        // ------------------------------------------------------------ Temporärer Reset (rw)

        // Probelauf: sendet nichts, gibt den temporaeren Reset fuer diese Seriennummer 5 Minuten frei. Liefert die Daten,
        // die gesendet wuerden.
        public byte[] TempResetDryRun(PrinterStatus status)
        {
            CheckTempResetPossible(status);
            byte[] payload = Printer.TempResetPayload(status.SerialRaw);
            log(Lang.T("PROBELAUF temporärer Reset:", "DRY RUN temporary reset:"));
            log(Lang.T("  Befehl „rw“ mit Modus 01 00 und SHA-1 der Seriennummer ", "  Command “rw” with mode 01 00 and SHA-1 of serial number ") + status.Serial);
            log(Lang.T("  Daten: ", "  Data: ") + BitConverter.ToString(payload).Replace("-", " "));
            log(Lang.T("  Es wurde nichts gesendet.", "  Nothing was sent."));
            lock (gate)
            {
                tempDryRunSerial = status.SerialRaw;
                tempDryRunUtc = DateTime.UtcNow;
            }
            return payload;
        }

        // Meldet der Drucker ein volles Kissen? Nur dann gibt es den temporaeren Reset (sonst ist einer schon angekommen).
        public static bool TempResetNeeded(PrinterStatus status) { return WriteGuard.TempResetNeeded(status); }

        // Gibt es fuer dieses Geraet einen gueltigen Probelauf des temporaeren Resets?
        public bool TempResetCleared(PrinterStatus status)
        {
            lock (gate)
                return status != null && tempDryRunSerial != null && tempDryRunSerial == status.SerialRaw &&
                       DateTime.UtcNow - tempDryRunUtc <= WriteClearance.Lifetime && DateTime.UtcNow >= tempDryRunUtc;
        }

        void CheckTempResetPossible(PrinterStatus status)
        {
            bool sent;
            lock (gate) sent = TempResetSent;
            string locked = Messages.TempResetLocked(true, sent, status != null && !string.IsNullOrEmpty(status.SerialRaw), WriteGuard.TempResetNeeded(status));
            if (locked != null) throw new WriteRefusedException(locked);
        }

        // Echter temporaerer Reset, einmal und ohne Wiederholung. status: der angezeigte Zustand, zu dem der Probelauf gehoert.
        // Wirft bei Ablehnung (nichts gesendet), Fehler oder unklarem Ausgang; das Ergebnis steht dann trotzdem im Verlauf.
        public TempResetOutcome TempReset(PrinterStatus status, bool withCounters)
        {
            CheckTempResetPossible(status);
            lock (gate)
            {
                if (!TempResetCleared(status)) throw new WriteRefusedException(Messages.NeedDryRun);
                tempDryRunSerial = null;   // verbraucht
                TempResetSent = true;      // auch bei Fehler oder unklarem Ausgang nicht direkt erneut senden
            }
            string serial = status.SerialRaw;
            int before = status.Boxes.Sum(b => Math.Max(0, b.ResetCount));
            PrinterStatus after = null;
            string beforeText = null, afterText = null;
            bool sent = false;
            try
            {
                using (WriteLock.Enter())
                {
                    beforeText = Snapshot(withCounters, out _);   // vor der Geraetepruefung: kein Abstand zum Senden
                    // Unmittelbar vor dem Senden: noch ein volles Kissen? Sonst ist ein Reset schon angekommen.
                    if (!WriteGuard.TempResetNeeded(Printer.ReadStatus()))
                        throw new WriteRefusedException(Messages.TempResetLocked(true, false, true, false) + Lang.T(" Es wurde nichts gesendet.", " Nothing was sent."));
                    Printer.CheckSameDevice(serial);
                    log(Lang.T("Sende temporären Reset (einmalig, ohne Wiederholung) …", "Sending temporary reset (once, no retry) …"));
                    sent = true;
                    bool unclear = false;
                    try
                    {
                        Printer.TempReset(serial);
                        log(Lang.T("Der Drucker hat den Reset bestätigt.", "The printer confirmed the reset."));
                    }
                    catch (TempResetUnclearException) { unclear = true; throw; }
                    // Nach „keine Antwort“ nicht noch einmal warten: die Meldung „unklar, nicht wiederholen“ soll sofort kommen
                    finally { afterText = unclear ? NotReadAfter() : Snapshot(withCounters, out after); }
                    if (after == null) log(Lang.T("Status danach nicht lesbar.", "Status afterwards not readable."));
                }
            }
            catch (Exception ex)
            {
                Record(MaintenanceAction.TempReset, ex is TempResetUnclearException ? MaintenanceResult.Unclear : MaintenanceResult.Failed, status.Serial,
                       ex.Message, Answer(sent), beforeText, afterText);
                throw;
            }
            Record(MaintenanceAction.TempReset, MaintenanceResult.Confirmed, status.Serial,
                Lang.T("Reset-Zähler vorher ", "Reset counter before ") + before + (after != null && after.Valid ? Lang.T(", danach ", ", after ") + after.Boxes.Sum(b => Math.Max(0, b.ResetCount)) + Lang.T("; Kissen ", "; pads ") +
                string.Join(", ", after.Boxes.Select(b => b.StateText)) : ""), Answer(sent), beforeText, afterText);
            if (after != null && after.Valid)
            {
                int now = after.Boxes.Sum(b => Math.Max(0, b.ResetCount));
                log(Lang.T("Reset-Zähler vorher ", "Reset counter before ") + before + Lang.T(", jetzt ", ", now ") + now + Lang.T("; Kissen: ", "; pads: ") + string.Join(", ", after.Boxes.Select(b => b.StateText)));
                if (now <= before) log(Lang.T("Hinweis: Der Reset-Zähler hat sich nicht erhöht. Klicke später auf „Neu verbinden“, um den Zustand erneut zu lesen.", "Note: the reset counter has not gone up. Click “Reconnect” later to read the state again."));
            }
            return new TempResetOutcome { ResetsBefore = before, After = after };
        }

        string Answer(bool sent)
        {
            return sent ? Printer.LastReply ?? Lang.T("(keine)", "(none)") : Lang.T("(nicht gesendet)", "(not sent)");
        }

        // ------------------------------------------------------------ Dauerhafter Reset und Wiederherstellen (EEPROM)

        // Zielwerte des dauerhaften Resets: die festen Reset-Werte des Modells
        public Dictionary<int, byte> FullResetTargets()
        {
            if (Printer.Model == null) throw new WriteRefusedException(Lang.T("Das Modell ist unbekannt. Es wird nichts geschrieben.", "The model is unknown. Nothing is written."));
            return Printer.Model.ResetValues.ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        // Laedt eine Backup-Datei und prueft, ob sie zu diesem Geraet gehoert. Wirft FormatException (Datei unbrauchbar)
        // oder BackupMismatchException (anderes Modell oder Geraet).
        public RestoreSource LoadRestore(string file, string serial)
        {
            var model = Printer.Model;
            if (model == null || !model.Tested) throw new WriteRefusedException(Lang.T("Dieses Modell ist nicht getestet. InkReset schreibt nur bei getesteten Modellen in den Speicher.", "This model is not tested. InkReset only writes to the memory of tested models."));
            byte[] bytes = Backup.Read(file);
            var data = Backup.Parse(bytes, model.BackupAddresses());
            string hash = WriteGuard.Hash(bytes);
            if (data.Model != model.Name)
                throw new BackupMismatchException(Lang.T("Das Backup gehört zu Modell ", "The backup belongs to model ") + (data.Model ?? "?") + Lang.T(", verbunden ist ", ", connected is ") + model.Name + ".");
            if (data.Serial != serial)
                throw new BackupMismatchException(Lang.T("Das Backup stammt von einem anderen Gerät (Seriennummer ", "The backup comes from a different device (serial number ") + (data.Serial ?? "?") + Lang.T(", verbunden ist ", ", connected is ") + (serial ?? "?") + ").");
            // A partial file would restore only some bytes of a 2-byte counter: every backup address must be present.
            var missing = model.BackupAddresses().Where(a => !data.Values.ContainsKey(a)).ToList();
            if (missing.Count > 0)
                throw new FormatException(Lang.T("Im Backup fehlen Werte (Adresse ", "Values are missing from the backup (address ") + string.Join(", ", missing) +
                                          Lang.T("). Die Datei ist unvollständig und wird nicht verwendet.", "). The file is incomplete and is not used."));
            return new RestoreSource { File = file, Hash = hash, Values = data.Values };
        }

        // Der Pflicht-Probelauf (nur lesend). Bestanden und mit Aenderungen: die Freigabe gilt danach 5 Minuten und einmal.
        // Ohne Aenderungen gibt es keine Freigabe. Wirft WriteRefusedException mit dem Grund.
        public WriteClearance DryRun(WriteKind kind, IReadOnlyDictionary<int, byte> targets, RestoreSource source = null)
        {
            lock (gate) clearance = null;
            if (kind == WriteKind.Restore && source == null) throw new ArgumentNullException(nameof(source));
            // A restore writes exactly the values of the loaded backup, nothing else (reviews of PR #4)
            if (kind == WriteKind.Restore && (targets.Count != source.Values.Count ||
                                              targets.Any(kv => !source.Values.TryGetValue(kv.Key, out byte v) || v != kv.Value)))
                throw new ArgumentException(Lang.T("Beim Wiederherstellen sind die Zielwerte die Werte aus dem Backup.", "A restore writes the values of the backup."), nameof(targets));
            var c = WriteGuard.DryRun(Printer, kind, targets.ToDictionary(kv => kv.Key, kv => kv.Value), source == null ? null : source.File);
            LogPlan(c, kind == WriteKind.FullReset ? Lang.T("PROBELAUF dauerhafter Reset", "DRY RUN permanent reset") : Lang.T("PROBELAUF Wiederherstellen aus ", "DRY RUN restore from ") + source.Name);
            if (c.Plan.Count > 0) lock (gate) clearance = c;
            return c;
        }

        // Ist der echte Lauf dieser Aktion jetzt freigegeben? Liest nichts.
        public bool Cleared(WriteKind kind, string sourceHash = null)
        {
            var c = Clearance;
            return c != null && c.Matches(Printer, kind, kind == WriteKind.Restore ? sourceHash : null, DateTime.UtcNow);
        }

        // Freigabe fuer Wiederherstellen gibt es, aber mit einer anderen Datei
        public bool ClearedForOtherFile(string sourceHash)
        {
            var c = Clearance;
            return c != null && c.Kind == WriteKind.Restore && c.SourceHash != sourceHash;
        }

        void LogPlan(WriteClearance c, string title)
        {
            log(title + ", " + c.Plan.Count + Lang.T(" Bytes ändern sich:", " bytes change:"));
            foreach (var kv in c.Current)
            {
                var w = c.Plan.FirstOrDefault(t => t.Item1 == kv.Key);
                log(w == null ? string.Format(Lang.T("  Adresse {0,4}: {1,3} (unverändert)", "  Address {0,4}: {1,3} (unchanged)"), kv.Key, kv.Value)
                              : string.Format(Lang.T("  Adresse {0,4}: jetzt {1,3}, würde {2,3} schreiben", "  Address {0,4}: now {1,3}, would write {2,3}"), w.Item1, w.Item3, w.Item2));
            }
            foreach (var kv in c.SignatureValues) log(string.Format(Lang.T("  Kennbyte {0,4}: {1,3} (wird nie geschrieben)", "  Marker byte {0,4}: {1,3} (never written)"), kv.Key, kv.Value));
            log(Lang.T("  Freigabe ", "  Clearance ") + c.Id + Lang.T(", gültig 5 Minuten. Es wurde nichts geschrieben.", ", valid for 5 minutes. Nothing was written."));
        }

        // Die geplanten Aenderungen als Text fuer Rueckfragen
        public static string PlanText(WriteClearance c)
        {
            return string.Join("\n", c.Plan.Select(w => string.Format(Lang.T("  Adresse {0}: {1} → {2}", "  Address {0}: {1} → {2}"), w.Item1, w.Item3, w.Item2)));
        }

        // Echter Lauf mit Freigabe: Sperre, Zustand vorher, Freigabe einloesen (alles neu lesen), Backup mit Zuruecklesen,
        // dann Byte fuer Byte. Liefert die Backup-Datei mit dem Stand vorher. Die Freigabe ist danach verbraucht, egal wie es
        // ausgeht. Wirft bei Ablehnung, Fehler oder unklarem Ausgang; das Ergebnis steht dann trotzdem im Verlauf.
        public string Write(WriteKind kind, bool withCounters, RestoreSource source = null)
        {
            if (kind == WriteKind.Restore && source == null) throw new ArgumentNullException(nameof(source));
            string sourceHash = source == null ? null : source.Hash;
            WriteClearance c;
            lock (gate)
            {
                c = clearance;
                if (c == null || !c.Matches(Printer, kind, sourceHash, DateTime.UtcNow)) throw new WriteRefusedException(Messages.NeedDryRun);
                clearance = null;   // verbraucht, egal wie es ausgeht
            }
            string reason = kind == WriteKind.FullReset ? Lang.T("vor dauerhaftem Reset", "before permanent reset") : Lang.T("vor Wiederherstellung von ", "before restoring ") + source.Name;
            var action = kind == WriteKind.FullReset ? MaintenanceAction.FullReset : MaintenanceAction.Restore;
            var replies = new List<string>();
            string beforeText = null, afterText = null, backupFile = null;
            try
            {
                using (WriteLock.Enter())
                {
                    beforeText = Snapshot(withCounters, out _);
                    WriteGuard.Redeem(Printer, c, kind, sourceHash, DateTime.UtcNow);
                    backupFile = VerifiedBackup.Save(backupFolder(), Printer, c.Serial, c.Current, reason);
                    log(Lang.T("Backup gespeichert und zurückgelesen: ", "Backup saved and read back: ") + backupFile);
                    bool unclear = false;
                    try { WriteAll(c.SerialRaw, c.Plan, backupFile, replies); }
                    catch (WriteUnclearException) { unclear = true; throw; }
                    finally { afterText = unclear ? NotReadAfter() : Snapshot(withCounters, out _); }
                    log(Lang.T("Fertig.", "Done."));
                }
            }
            catch (Exception ex)
            {
                Record(action, ex is WriteUnclearException ? MaintenanceResult.Unclear : MaintenanceResult.Failed, c.Serial,
                       ex.Message + Lang.T(" (Freigabe ", " (clearance ") + c.Id + ")", string.Join("\n", replies), beforeText, afterText);
                throw;
            }
            string done = kind == WriteKind.FullReset
                ? c.Plan.Count + Lang.T(" Bytes geschrieben und zurückgelesen, Backup vorher: ", " bytes written and read back, backup before: ") + Path.GetFileName(backupFile)
                : c.Plan.Count + Lang.T(" Bytes aus ", " bytes from ") + source.Name + Lang.T(" geschrieben und zurückgelesen, Stand vorher: ", " written and read back, state before: ") + Path.GetFileName(backupFile);
            Record(action, MaintenanceResult.Done, c.Serial, done + Lang.T(" (Freigabe ", " (clearance ") + c.Id + ")", string.Join("\n", replies), beforeText, afterText);
            return backupFile;
        }

        // Schreibt (Adresse, neuer Wert, alter Wert) der Reihe nach und prueft vor jedem Byte, ob noch dasselbe Geraet
        // antwortet. Bricht es mittendrin ab, sagt die Meldung, wie es zurueckgeht.
        void WriteAll(string serialRaw, List<Tuple<int, byte, byte>> writes, string backupFile, List<string> replies)
        {
            var target = Printer;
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
                    log(string.Format(Lang.T("  Adresse {0,4}: {1,3} → {2,3} geprüft", "  Address {0,4}: {1,3} → {2,3} checked"), w.Item1, w.Item3, w.Item2));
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

        // ------------------------------------------------------------ Hilfen

        static string NotReadAfter()
        {
            return Lang.T("Nicht gelesen: Der Drucker hat nicht geantwortet. Nach „Neu verbinden“ zeigt die Übersicht den aktuellen Stand.", "Not read: the printer did not answer. After “Reconnect” the overview shows the current state.");
        }

        // Liest den Zustand fuer den Verlauf (nur lesend). Scheitert das, steht der Grund im Text.
        string Snapshot(bool withCounters, out PrinterStatus st)
        {
            st = null;
            try
            {
                st = Printer.ReadStatus();
                var levels = new List<Tuple<string, double>>();
                if (withCounters && Printer.Model != null)
                {
                    try { foreach (var c in Printer.Model.Counters) levels.Add(Tuple.Create(c.Name, Printer.ReadPercent(c))); }
                    catch (Exception ex) { return st.Summary(null) + Lang.T("\nZähler nicht lesbar: ", "\nCounters not readable: ") + ex.Message; }
                }
                return st.Summary(levels);
            }
            catch (Exception ex) { return Lang.T("Zustand nicht lesbar: ", "State not readable: ") + ex.Message; }
        }

        void Record(MaintenanceAction action, MaintenanceResult result, string serial, string details, string answer, string before, string after)
        {
            if (listener == null) return;
            var r = new MaintenanceRecord
            {
                Action = action, Result = result, Device = Printer.Description, Address = Printer.Snmp.Target, Serial = serial,
                Details = details, Answer = answer, Before = before, After = after,
            };
            try { listener.Recorded(r); }
            catch (Exception ex) { log(Lang.T("Verlauf nicht speicherbar: ", "History cannot be saved: ") + ex.Message); }
        }
    }
}
