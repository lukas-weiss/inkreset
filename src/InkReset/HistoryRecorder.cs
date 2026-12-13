// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: verbindet die Wartung mit dem Verlauf. Die Module kennen sich nicht; erst die Oberflaeche (Composition Root)
// steckt sie zusammen. Jedes Ergebnis einer echten Aktion wird gespeichert, und die Oberflaeche erfaehrt danach, ob das
// geklappt hat.
using System;

namespace InkReset
{
    sealed class HistoryRecorder : IMaintenanceListener
    {
        readonly object gate = new object();
        MaintenanceRecord last;
        string lastError;
        bool pending;

        // Aufgerufen im Thread der Aktion (Hintergrund): eine gesperrte Datenbank haelt die Oberflaeche nicht an
        public void Recorded(MaintenanceRecord record)
        {
            string err;
            try
            {
                err = HistoryLog.TryAdd(DataFolder.ForWriting(), ActionText(record.Action), ResultText(record.Result), record.Device, record.Address,
                                     record.Serial, record.Details, record.Answer, record.Before, record.After);
            }
            catch (Exception ex) { err = HistoryLog.Explain(ex); }
            lock (gate) { last = record; lastError = err; pending = true; }
        }

        // Der letzte gespeicherte Eintrag und ob es geklappt hat (err = null); danach ist er abgeholt
        public bool Take(out MaintenanceRecord record, out string err)
        {
            lock (gate)
            {
                record = last;
                err = lastError;
                bool had = pending;
                pending = false;
                last = null;
                lastError = null;
                return had;
            }
        }

        // Aktion und Ergebnis stehen im Verlauf immer deutsch (HistoryLog.TempReset usw.)
        public static string ActionText(MaintenanceAction a)
        {
            switch (a)
            {
                case MaintenanceAction.TempReset: return HistoryLog.TempReset;
                case MaintenanceAction.FullReset: return HistoryLog.FullReset;
                case MaintenanceAction.Restore: return HistoryLog.Restored;
                default: throw new ArgumentOutOfRangeException(nameof(a));
            }
        }

        public static string ResultText(MaintenanceResult r)
        {
            switch (r)
            {
                case MaintenanceResult.Confirmed: return HistoryLog.Confirmed;
                case MaintenanceResult.Done: return HistoryLog.Done;
                case MaintenanceResult.Failed: return HistoryLog.Failed;
                case MaintenanceResult.Unclear: return HistoryLog.Unclear;
                default: throw new ArgumentOutOfRangeException(nameof(r));
            }
        }
    }
}
