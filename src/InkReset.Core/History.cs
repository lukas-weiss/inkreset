// InkReset: Verlauf echter Aktionen in einer SQLite-Datenbank (verlauf.db im Datenordner, siehe DataFolder).
// Zugriff ueber Microsoft.Data.Sqlite; SQLite selbst kommt aus Windows (winsqlite3.dll aus System32, ab Windows 10).
// Jeder Eintrag ist eine Transaktion: entweder ganz gespeichert oder gar nicht, auch bei Absturz oder Stromausfall.
// Das Kommandozeilen-Werkzeug (python/inkreset_epc/history.py) nutzt dasselbe Schema; in dieselbe Datei schreibt es
// mit --history-dir <Datenordner>. SQLite sperrt beim Schreiben, gleichzeitige Eintraege vermischen sich nicht.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace InkReset
{
    // Wo Verlauf und Backups liegen. Eine Entscheidung fuer Lesen und Schreiben:
    // 1. InkReset-Daten neben der exe, wenn es den Ordner gibt und dort geschrieben werden darf
    // 2. Dokumente\InkReset, wenn es den Ordner schon gibt (aeltere Version oder frueheres Ausweichen)
    // 3. InkReset-Daten neben der exe, wenn dort geschrieben werden darf (portabel)
    // 4. sonst Dokumente\InkReset (z.B. exe unter „Programme“ oder auf schreibgeschuetztem Laufwerk)
    // Der Schreibtest hinterlaesst nichts; angelegt wird ein Ordner erst beim ersten echten Schreiben (Reset, Backup,
    // Sprachwechsel).
    public static class DataFolder
    {
        public const string PortableName = "InkReset-Daten";

        public static string ExeFolder
        {
            // Ordner der exe; stimmt auch in der veroeffentlichten Einzeldatei (dort ist Assembly.Location leer)
            get { return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        }

        public static string Documents
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "InkReset"); }
        }

        // Fester Ordner statt der Suche unten, z.B. fuer den Simulator (echte Daten bleiben unberuehrt)
        public static string Override;

        public static string ForReading() { return Override ?? Resolve(ExeFolder, Documents); }

        public static string ForWriting()
        {
            if (Override == null) return ForWriting(ExeFolder, Documents);
            Directory.CreateDirectory(Override);
            return Override;
        }
        public static string ForReading(string exeFolder, string documents) { return Resolve(exeFolder, documents); }

        public static string Resolve(string exeFolder, string documents)
        {
            string portable = Path.Combine(exeFolder, PortableName);
            if (Directory.Exists(portable)) return CanWrite(portable) ? portable : documents;
            if (Directory.Exists(documents)) return documents;
            return CanWrite(exeFolder) ? portable : documents;
        }

        public static string ForWriting(string exeFolder, string documents)
        {
            string folder = Resolve(exeFolder, documents);
            try { Directory.CreateDirectory(folder); if (folder == documents || CanWrite(folder)) return folder; }
            catch (Exception) { if (folder == documents) throw; }
            Directory.CreateDirectory(documents);   // z.B. Rechte haben sich zwischen Pruefung und Anlegen geaendert
            return documents;
        }

        static bool CanWrite(string folder)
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
        public string Answer, Before, After;   // Originalantwort des Druckers, Zustand vorher und nachher (mehrzeilig)
        public bool Backfilled;                // spaeter von Hand nachgetragen, nicht waehrend der Aktion aufgezeichnet
        public string Recorded;                // wann der Eintrag geschrieben wurde
    }

    public static class History
    {
        public const string FileName = "verlauf.db";
        public const int SchemaVersion = 2;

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
            " programm TEXT NOT NULL DEFAULT ''," +
            " antwort TEXT NOT NULL DEFAULT ''," +
            " vorher TEXT NOT NULL DEFAULT ''," +
            " nachher TEXT NOT NULL DEFAULT ''," +
            " nachgetragen INTEGER NOT NULL DEFAULT 0 CHECK (nachgetragen IN (0, 1))," +
            " eingetragen TEXT NOT NULL DEFAULT ''" +
            ")";
        // Spalten, die Version 2 zu einer Datenbank aus Version 1 hinzufuegt
        public static readonly string[][] Upgrades =
        {
            new[] { "antwort", "TEXT NOT NULL DEFAULT ''" },
            new[] { "vorher", "TEXT NOT NULL DEFAULT ''" },
            new[] { "nachher", "TEXT NOT NULL DEFAULT ''" },
            new[] { "nachgetragen", "INTEGER NOT NULL DEFAULT 0 CHECK (nachgetragen IN (0, 1))" },
            new[] { "eingetragen", "TEXT NOT NULL DEFAULT ''" },
        };
        // SCHEMA-END

        const int MaxField = 300, MaxDetails = 2000, MaxLongField = 8000;

        public static string PathIn(string folder) { return Path.Combine(folder, FileName); }

        public static void Add(string folder, string action, string result, string device, string address, string serial, string details,
                               string answer = null, string before = null, string after = null)
        {
            Directory.CreateDirectory(folder);
            using (var db = Sqlite.Open(PathIn(folder), false))
            {
                db.Exec("PRAGMA journal_mode = DELETE");   // kein WAL: der Ordner kann synchronisiert werden (OneDrive)
                db.Exec("PRAGMA synchronous = FULL");
                db.Exec("BEGIN IMMEDIATE");                // sperrt sofort: Anlegen, Erweitern und Eintrag in einem Zug
                try
                {
                    Prepare(db);
                    string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    db.Run("INSERT INTO verlauf (zeit, aktion, ergebnis, drucker, adresse, seriennummer, details, programm, antwort, vorher, nachher, nachgetragen, eingetragen)" +
                           " VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, 0, $12)",
                        now, F(action), F(result), F(device), F(address), F(serial), Line(details, MaxDetails), "InkReset", Long(answer), Long(before), Long(after), now);
                    db.Exec("COMMIT");
                }
                catch (Exception) { try { db.Exec("ROLLBACK"); } catch (Exception) { } throw; }
            }
        }

        // Fehler beim Verlauf duerfen eine Aktion nie stoeren
        public static string TryAdd(string folder, string action, string result, string device, string address, string serial, string details,
                                    string answer = null, string before = null, string after = null)
        {
            try { Add(folder, action, result, device, address, serial, details, answer, before, after); return null; }
            catch (Exception ex) { return Explain(ex); }
        }

        // Neueste zuerst. Fehlt die Datenbank, ist der Verlauf leer (es wird nichts angelegt). Liest auch Version 1.
        public static List<HistoryEntry> Load(string folder, int limit)
        {
            var list = new List<HistoryEntry>();
            string file = PathIn(folder);
            if (!File.Exists(file)) return list;
            using (var db = Sqlite.Open(file, true))
            {
                if (db.ScalarInt("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'verlauf'") == 0) return list;
                if (db.ScalarInt("PRAGMA user_version") > SchemaVersion)
                    throw new IOException(Lang.T("Der Verlauf stammt von einer neueren InkReset-Version.", "The history comes from a newer InkReset version."));
                var cols = Columns(db);
                Func<string, string, string> col = (name, fallback) => cols.Contains(name) ? name : fallback + " AS " + name;
                db.Query("SELECT id, zeit, aktion, ergebnis, drucker, adresse, seriennummer, details, programm, " +
                         col("antwort", "''") + ", " + col("vorher", "''") + ", " + col("nachher", "''") + ", " +
                         col("nachgetragen", "0") + ", " + col("eingetragen", "zeit") + " FROM verlauf ORDER BY zeit DESC, id DESC LIMIT $1",
                    r => list.Add(new HistoryEntry
                    {
                        Id = r.Int64(0), Time = r.Text(1), Action = r.Text(2), Result = r.Text(3), Device = r.Text(4),
                        Address = r.Text(5), Serial = r.Text(6), Details = r.Text(7), Program = r.Text(8),
                        Answer = r.Text(9), Before = r.Text(10), After = r.Text(11), Backfilled = r.Int64(12) == 1, Recorded = r.Text(13),
                    }), limit);
            }
            return list;
        }

        // Legt die Tabelle an oder erweitert eine aeltere; laeuft innerhalb der Schreib-Transaktion
        static void Prepare(Sqlite db)
        {
            long version = db.ScalarInt("PRAGMA user_version");
            if (version > SchemaVersion)
                throw new IOException(Lang.T("Der Verlauf stammt von einer neueren InkReset-Version und wird nicht verändert.", "The history comes from a newer InkReset version and is not changed."));
            db.Exec(Schema);
            var cols = Columns(db);
            foreach (var u in Upgrades)
                if (!cols.Contains(u[0])) db.Exec("ALTER TABLE verlauf ADD COLUMN " + u[0] + " " + u[1]);
            db.Exec("UPDATE verlauf SET eingetragen = zeit WHERE eingetragen = ''");
            if (version < SchemaVersion) db.Exec("PRAGMA user_version = " + SchemaVersion);
        }

        static HashSet<string> Columns(Sqlite db)
        {
            var cols = new HashSet<string>();
            db.Query("PRAGMA table_info(verlauf)", r => cols.Add(r.Text(1)));
            return cols;
        }

        static string F(string s) { return Line(s, MaxField); }

        // Eine Zeile ohne Steuerzeichen (Geraetetexte koennen keine Felder oder Zeilen faelschen)
        static string Line(string s, int max)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in (s ?? "").TrimEnd('\0')) sb.Append(char.IsControl(c) ? ' ' : c);
            string t = sb.ToString().Trim();
            return t.Length > max ? t.Substring(0, max) + "…" : t;
        }

        // SQLite meldet auf Englisch; fuer die Oberflaeche die haeufigen Faelle auf Deutsch
        public static string Explain(Exception ex)
        {
            string m = ex.Message;
            if (m.IndexOf("locked", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("busy", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lang.T("Die Verlaufsdatei ist gerade von einem anderen Programm gesperrt. Versuche es gleich noch einmal.", "The history file is locked by another program right now. Try again in a moment.");
            if (m.IndexOf("not a database", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("malformed", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lang.T("Die Verlaufsdatei ist beschädigt oder keine InkReset-Datei. Sie wird nicht verändert.", "The history file is damaged or not an InkReset file. It is not changed.");
            if (m.IndexOf("readonly", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("unable to open", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lang.T("Die Verlaufsdatei lässt sich nicht öffnen oder nicht beschreiben (Rechte oder Laufwerk prüfen).", "The history file cannot be opened or written (check permissions or drive).");
            return m;
        }

        // Aktion und Ergebnis stehen immer deutsch in der Datenbank (wie bei inkreset-epc, die Spalte ergebnis prueft
        // die Werte); angezeigt werden sie in der gewaehlten Sprache.
        public const string TempReset = "Temporärer Reset", FullReset = "Dauerhafter Reset", Restored = "Backup wiederhergestellt";
        public const string Confirmed = "bestätigt", Done = "erledigt", Failed = "fehlgeschlagen", Unclear = "unklar";

        static readonly Dictionary<string, string> EnglishTerms = new Dictionary<string, string>
        {
            { TempReset, "Temporary reset" }, { FullReset, "Permanent reset" }, { Restored, "Backup restored" },
            { Confirmed, "confirmed" }, { Done, "done" }, { Failed, "failed" }, { Unclear, "unclear" },
        };

        public static string Show(string stored)
        {
            string en;
            return Lang.English && stored != null && EnglishTerms.TryGetValue(stored, out en) ? en : stored;
        }

        // Mehrzeilig erlaubt (Zustand, Antwort), sonst keine Steuerzeichen
        static string Long(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in (s ?? "").Replace("\r\n", "\n"))
                sb.Append(c == '\n' ? c : char.IsControl(c) ? ' ' : c);
            string t = sb.ToString().Trim();
            return t.Length > MaxLongField ? t.Substring(0, MaxLongField) : t;
        }
    }

    // Duenne Huelle um Microsoft.Data.Sqlite (ADR-015). Nur gebundene Parameter ($1, $2, ...), nie Werte im SQL-Text.
    // Unter Windows kommt SQLite aus Windows selbst (winsqlite3.dll, ab Windows 10): nichts wird entpackt, und geladen
    // wird nur aus System32, eine gleichnamige DLL neben der exe wird nie benutzt. Andere Systeme (nur die Tests unter
    // Linux) nehmen den Provider, den Microsoft.Data.Sqlite selbst findet (dort e_sqlite3).
    public sealed class Sqlite : IDisposable
    {
        static readonly string Missing = Lang.T("SQLite fehlt in diesem Windows (winsqlite3.dll gibt es ab Windows 10).", "SQLite is missing in this Windows (winsqlite3.dll exists from Windows 10 on).");
        static readonly bool Ready = UseWindowsSqlite();

        static bool UseWindowsSqlite()
        {
            // Microsoft.Data.Sqlite sucht beim ersten Zugriff selbst einen Provider; erst danach festlegen, sonst
            // ueberschreibt er unseren (in den Tests liegt zusaetzlich e_sqlite3 bei)
            RuntimeHelpers.RunClassConstructor(typeof(SqliteConnection).TypeHandle);
            if (!OperatingSystem.IsWindows()) return true;
            NativeLibrary.SetDllImportResolver(typeof(SQLite3Provider_winsqlite3).Assembly, (name, assembly, paths) =>
            {
                if (name != "winsqlite3") return IntPtr.Zero;
                IntPtr handle;
                if (NativeLibrary.TryLoad("winsqlite3.dll", assembly, DllImportSearchPath.System32, out handle)) return handle;
                throw new DllNotFoundException(Missing);   // nie auf die normale Suche (Ordner der exe) zurueckfallen
            });
            raw.SetProvider(new SQLite3Provider_winsqlite3());
            return true;
        }

        readonly SqliteConnection connection;

        Sqlite(SqliteConnection c) { connection = c; }

        public static Sqlite Open(string file, bool readOnly)
        {
            if (!Ready) throw new IOException(Missing);
            var settings = new SqliteConnectionStringBuilder
            {
                DataSource = file,
                Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
                Pooling = false,     // Datei nach jedem Zugriff freigeben (Python-Wrapper, OneDrive, Loeschen)
                DefaultTimeout = 5,  // wartet bis 5 s, wenn gerade der Python-Wrapper schreibt
            };
            var c = new SqliteConnection(settings.ToString());
            try { c.Open(); }
            catch (DllNotFoundException) { c.Dispose(); throw new IOException(Missing); }
            catch (SqliteException ex) { c.Dispose(); throw new IOException(Lang.T("Verlauf nicht zu öffnen: ", "Cannot open history: ") + ex.Message, ex); }
            return new Sqlite(c);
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
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; i++)
                {
                    object a = args[i];
                    cmd.Parameters.AddWithValue("$" + (i + 1), a is int || a is long ? Convert.ToInt64(a) : (object)(Convert.ToString(a) ?? ""));
                }
                try
                {
                    using (var reader = cmd.ExecuteReader())
                    {
                        var row = new Row(reader);
                        while (reader.Read())
                            if (onRow != null) onRow(row);
                    }
                }
                catch (SqliteException ex) { throw new IOException(ex.Message, ex); }
            }
        }

        public void Dispose() { connection.Dispose(); }

        public sealed class Row
        {
            readonly SqliteDataReader reader;
            internal Row(SqliteDataReader r) { reader = r; }
            public string Text(int col) { return reader.IsDBNull(col) ? "" : reader.GetString(col); }
            public long Int64(int col) { return reader.IsDBNull(col) ? 0 : reader.GetInt64(col); }
        }
    }
}
