// InkReset: Verlauf echter Aktionen in einer SQLite-Datenbank (Dokumente\InkReset\verlauf.db).
// SQLite kommt aus Windows selbst (winsqlite3.dll, ab Windows 10), angesprochen per P/Invoke: keine fremde DLL.
// Jeder Eintrag ist eine Transaktion: entweder ganz gespeichert oder gar nicht, auch bei Absturz oder Stromausfall.
// Die Windows-App und der Python-Wrapper (python/inkreset_epc/history.py) schreiben dieselbe Datenbank;
// SQLite sperrt beim Schreiben, damit sich gleichzeitige Eintraege nicht vermischen.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace InkReset
{
    // Wo Verlauf und Backups liegen: im Ordner InkReset-Daten neben der exe (portabel). Darf dort nicht geschrieben
    // werden (z.B. unter „Programme“), weicht InkReset auf Dokumente\InkReset aus. Angelegt wird erst beim Schreiben.
    public static class DataFolder
    {
        public const string PortableName = "InkReset-Daten";

        public static string ExeFolder
        {
            get { return Path.GetDirectoryName(System.Reflection.Assembly.GetEntryAssembly() != null
                    ? System.Reflection.Assembly.GetEntryAssembly().Location : System.Reflection.Assembly.GetExecutingAssembly().Location); }
        }

        public static string Documents
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "InkReset"); }
        }

        // Zum Lesen und Anzeigen: legt nichts an
        public static string ForReading() { return ForReading(ExeFolder, Documents); }

        // Zum Schreiben: legt den Ordner an und prueft, ob dort wirklich geschrieben werden darf
        public static string ForWriting() { return ForWriting(ExeFolder, Documents); }

        public static string ForReading(string exeFolder, string documents)
        {
            string portable = Path.Combine(exeFolder, PortableName);
            if (Directory.Exists(portable)) return portable;
            if (Directory.Exists(documents) && !CanWrite(exeFolder)) return documents;
            return portable;
        }

        public static string ForWriting(string exeFolder, string documents)
        {
            string portable = Path.Combine(exeFolder, PortableName);
            bool existed = Directory.Exists(portable);
            try
            {
                Directory.CreateDirectory(portable);
                if (WriteTest(portable)) return portable;
            }
            catch (Exception) { }
            if (!existed) { try { Directory.Delete(portable); } catch (Exception) { } }
            Directory.CreateDirectory(documents);
            return documents;
        }

        // Ob im exe-Ordner geschrieben werden darf, ohne dort etwas zu hinterlassen
        static bool CanWrite(string folder)
        {
            try { return WriteTest(folder); } catch (Exception) { return false; }
        }

        static bool WriteTest(string folder)
        {
            string probe = Path.Combine(folder, ".inkreset-schreibtest-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    public class HistoryEntry
    {
        public long Id;
        public string Time, Action, Result, Device, Address, Serial, Details, Program;
    }

    public static class History
    {
        public const string FileName = "verlauf.db";
        public const int SchemaVersion = 1;

        // Gleiches Schema in python/inkreset_epc/history.py; ein Test dort vergleicht beide.
        // SCHEMA-BEGIN
        public const string Schema =
            "CREATE TABLE IF NOT EXISTS verlauf (" +
            " id INTEGER PRIMARY KEY," +
            " zeit TEXT NOT NULL," +
            " aktion TEXT NOT NULL," +
            " ergebnis TEXT NOT NULL CHECK (ergebnis IN ('bestätigt', 'unklar', 'fehlgeschlagen', 'erledigt'))," +
            " drucker TEXT NOT NULL DEFAULT ''," +
            " adresse TEXT NOT NULL DEFAULT ''," +
            " seriennummer TEXT NOT NULL DEFAULT ''," +
            " details TEXT NOT NULL DEFAULT ''," +
            " programm TEXT NOT NULL DEFAULT ''" +
            ")";
        // SCHEMA-END

        const int MaxField = 500;

        public static string PathIn(string folder) { return Path.Combine(folder, FileName); }

        public static void Add(string folder, string action, string result, string device, string address, string serial, string details)
        {
            Directory.CreateDirectory(folder);
            using (var db = Sqlite.Open(PathIn(folder), false))
            {
                Prepare(db);
                db.Exec("BEGIN IMMEDIATE");
                try
                {
                    db.Run("INSERT INTO verlauf (zeit, aktion, ergebnis, drucker, adresse, seriennummer, details, programm) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), F(action), F(result), F(device), F(address), F(serial), F(details), "InkReset");
                    db.Exec("COMMIT");
                }
                catch (Exception) { try { db.Exec("ROLLBACK"); } catch (Exception) { } throw; }
            }
        }

        // Fehler beim Verlauf duerfen eine Aktion nie stoeren
        public static string TryAdd(string folder, string action, string result, string device, string address, string serial, string details)
        {
            try { Add(folder, action, result, device, address, serial, details); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        // Neueste zuerst. Fehlt die Datenbank, ist der Verlauf leer (es wird nichts angelegt).
        public static List<HistoryEntry> Load(string folder, int limit)
        {
            var list = new List<HistoryEntry>();
            string file = PathIn(folder);
            if (!File.Exists(file)) return list;
            using (var db = Sqlite.Open(file, true))
            {
                if (db.ScalarInt("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'verlauf'") == 0) return list;
                db.Query("SELECT id, zeit, aktion, ergebnis, drucker, adresse, seriennummer, details, programm FROM verlauf ORDER BY id DESC LIMIT ?",
                    r => list.Add(new HistoryEntry
                    {
                        Id = r.Int64(0), Time = r.Text(1), Action = r.Text(2), Result = r.Text(3), Device = r.Text(4),
                        Address = r.Text(5), Serial = r.Text(6), Details = r.Text(7), Program = r.Text(8),
                    }), limit);
            }
            return list;
        }

        static void Prepare(Sqlite db)
        {
            db.Exec("PRAGMA journal_mode = DELETE");   // kein WAL: Dokumente kann von OneDrive synchronisiert werden
            db.Exec("PRAGMA synchronous = FULL");
            long version = db.ScalarInt("PRAGMA user_version");
            if (version > SchemaVersion)
                throw new IOException("Der Verlauf stammt von einer neueren InkReset-Version und wird nicht verändert.");
            db.Exec(Schema);
            if (version < SchemaVersion) db.Exec("PRAGMA user_version = " + SchemaVersion);
        }

        static string F(string s)
        {
            string c = Snmp.Clean(s ?? "");
            return c.Length > MaxField ? c.Substring(0, MaxField) : c;
        }
    }

    // Duenne Huelle um winsqlite3.dll. Nur gebundene Parameter, nie Werte im SQL-Text.
    public sealed class Sqlite : IDisposable
    {
        const string Dll = "winsqlite3.dll";
        const int OK = 0, ROW = 100, DONE = 101;
        const int OPEN_READONLY = 0x1, OPEN_READWRITE = 0x2, OPEN_CREATE = 0x4, OPEN_FULLMUTEX = 0x10000;
        static readonly IntPtr Transient = new IntPtr(-1);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_open_v2(byte[] filenameUtf8, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int nBytes, out IntPtr stmt, IntPtr tail);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        static extern int sqlite3_bind_text16(IntPtr stmt, int index, string value, int nBytes, IntPtr destructor);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern IntPtr sqlite3_column_text16(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern long sqlite3_column_int64(IntPtr stmt, int col);

        IntPtr db;

        Sqlite(IntPtr handle) { db = handle; }

        public static Sqlite Open(string file, bool readOnly)
        {
            IntPtr h;
            int flags = (readOnly ? OPEN_READONLY : OPEN_READWRITE | OPEN_CREATE) | OPEN_FULLMUTEX;
            byte[] name = System.Text.Encoding.UTF8.GetBytes(file + "\0");
            int rc;
            try { rc = sqlite3_open_v2(name, out h, flags, IntPtr.Zero); }
            catch (DllNotFoundException) { throw new IOException("SQLite fehlt in diesem Windows (winsqlite3.dll gibt es ab Windows 10)."); }
            var s = new Sqlite(h);
            if (rc != OK) { string m = s.Error(); s.Dispose(); throw new IOException("Verlauf nicht zu öffnen: " + m); }
            sqlite3_busy_timeout(h, 5000);   // wartet, wenn gerade der Python-Wrapper schreibt
            return s;
        }

        public void Exec(string sql) { Query(sql, null); }

        public void Run(string sql, params object[] args) { Query(sql, null, args); }

        public long ScalarInt(string sql)
        {
            long v = 0;
            Query(sql, r => v = r.Int64(0));
            return v;
        }

        public void Query(string sql, Action<Row> onRow, params object[] args)
        {
            IntPtr stmt;
            Check(sqlite3_prepare16_v2(db, sql, -1, out stmt, IntPtr.Zero));
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    object a = args[i];
                    if (a is int || a is long) Check(sqlite3_bind_int64(stmt, i + 1, Convert.ToInt64(a)));
                    else Check(sqlite3_bind_text16(stmt, i + 1, Convert.ToString(a) ?? "", -1, Transient));
                }
                var row = new Row(stmt);
                while (true)
                {
                    int rc = sqlite3_step(stmt);
                    if (rc == DONE) break;
                    if (rc != ROW) Check(rc);
                    if (onRow != null) onRow(row);
                }
            }
            finally { sqlite3_finalize(stmt); }
        }

        void Check(int rc)
        {
            if (rc != OK && rc != ROW && rc != DONE) throw new IOException("SQLite: " + Error());
        }

        string Error()
        {
            IntPtr p = db == IntPtr.Zero ? IntPtr.Zero : sqlite3_errmsg16(db);
            return p == IntPtr.Zero ? "unbekannter Fehler" : Marshal.PtrToStringUni(p);
        }

        public void Dispose()
        {
            if (db != IntPtr.Zero) { sqlite3_close_v2(db); db = IntPtr.Zero; }
        }

        public sealed class Row
        {
            readonly IntPtr stmt;
            internal Row(IntPtr s) { stmt = s; }
            public string Text(int col) { IntPtr p = sqlite3_column_text16(stmt, col); return p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p); }
            public long Int64(int col) { return sqlite3_column_int64(stmt, col); }
        }
    }
}
