using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Hermes.Storage
{
    internal enum OrbDesign { Gold = 0, Classic = 1, Galaxy = 2, Jarvis = 3, Aurora = 4,
        Eclipse = 5, Prism = 6, Helix = 7, Pulsar = 8, Stardust = 9 }

    internal sealed partial class SettingsStore : IDisposable
    {
        private const int SchemaVersion = 5;
        private const int BusyTimeoutMilliseconds = 250;
        private const int OpenReadWriteCreate = 0x00000002 | 0x00000004;
        private const int SqliteOk = 0;
        private const int SqliteRow = 100;
        private const int SqliteDone = 101;
        private const int SqliteInteger = 1;

        private readonly object gate = new object();
        private readonly DatabaseHandle database;

        internal SettingsStore(string dataDirectory)
        {
            string directory = Path.GetFullPath(dataDirectory);
            Directory.CreateDirectory(directory);
            int result = Native.sqlite3_open_v2(
                Utf8(Path.Combine(directory, "settings.db")),
                out database, OpenReadWriteCreate, IntPtr.Zero);
            try
            {
                CheckResult(result);
                CheckResult(Native.sqlite3_busy_timeout(database, BusyTimeoutMilliseconds));
                Execute("PRAGMA foreign_keys = ON");
                Execute("PRAGMA trusted_schema = OFF");
                Execute("PRAGMA secure_delete = ON");
                Migrate();
            }
            catch
            {
                if (database != null)
                {
                    database.Dispose();
                }
                throw;
            }
        }

        internal bool RamAllowed
        {
            get
            {
                lock (gate)
                {
                    return ReadRamAllowed();
                }
            }
        }

        internal int LivingFlags
        {
            get { lock (gate) return (int)ReadOneInteger("SELECT flags FROM living_options WHERE id=1"); }
            set
            {
                if (!Update("UPDATE living_options SET flags=?1 WHERE id=1", stmt => BindInt(stmt, 1, value)))
                    throw new InvalidDataException("Display options could not be saved.");
            }
        }

        // -1 follows the style. An independent row keeps the old profile readable by earlier builds.
        internal OrbDesign? OrbColour
        {
            get
            {
                lock (gate)
                {
                    int value = (int)ReadOneInteger("SELECT colour FROM orb_colour WHERE id=1");
                    return value < 0 ? null : (OrbDesign?)value;
                }
            }
            set
            {
                if (!Update("UPDATE orb_colour SET colour=?1 WHERE id=1", stmt => BindInt(stmt, 1, value.HasValue ? (int)value.Value : -1)))
                    throw new InvalidDataException("Orb colour could not be saved.");
            }
        }

        internal void SaveAppearance(OrbDesign design, OrbDesign? colour)
        {
            lock (gate)
            {
                Execute("SAVEPOINT appearance");
                try
                {
                    OrbStyle = design;
                    OrbColour = colour;
                    Execute("RELEASE appearance");
                }
                catch
                {
                    Execute("ROLLBACK TO appearance");
                    Execute("RELEASE appearance");
                    throw;
                }
            }
        }

        internal OrbDesign OrbStyle
        {
            get
            {
                lock (gate)
                    return (OrbDesign)ReadOneInteger("SELECT COALESCE((SELECT style FROM orb_variant WHERE id=1), style) FROM orb_design WHERE id=1");
            }
            set
            {
                string sql = value >= OrbDesign.Eclipse ? "INSERT OR REPLACE INTO orb_variant(id,style) VALUES(1,?1)" :
                    "UPDATE orb_design SET style=?1 WHERE id=1";
                if (!Update(sql, stmt => BindInt(stmt, 1, (int)value)))
                    throw new InvalidDataException("Orb style could not be saved.");
            }
        }

        // Optional layout only. Old builds can still open this profile, and changing
        // a dashboard slot never creates, modifies or revokes a tool grant.
        internal string DockLayout
        {
            get
            {
                var rows = Query("SELECT layout FROM dock_options WHERE id=1", null, stmt => ReadText(stmt, 0));
                return rows.Count == 0 ? null : rows[0];
            }
            set
            {
                if (!Update("INSERT OR REPLACE INTO dock_options(id, layout) VALUES(1, ?1)", stmt => BindText(stmt, 1, value)))
                    throw new InvalidDataException("PC controls could not be saved.");
            }
        }

        internal void SetRamAllowed(bool enabled)
        {
            lock (gate)
            {
                IntPtr statement = Prepare("UPDATE settings SET ram_allowed = ?1 WHERE id = 1");
                try
                {
                    CheckResult(Native.sqlite3_bind_int(statement, 1, enabled ? 1 : 0));
                    int result = Native.sqlite3_step(statement);
                    if (result != SqliteDone)
                    {
                        throw DatabaseError(result);
                    }
                    if (Native.sqlite3_changes(database) != 1)
                    {
                        throw new InvalidDataException("The RAM permission setting is missing.");
                    }
                }
                finally
                {
                    Native.sqlite3_finalize(statement);
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                database.Dispose();
            }
        }

        private void Migrate()
        {
            Execute("BEGIN IMMEDIATE");
            bool committed = false;
            try
            {
                long version = ReadOneInteger("PRAGMA user_version");
                switch (version)
                {
                    case 0:
                        Execute("CREATE TABLE settings (" +
                            "id INTEGER PRIMARY KEY CHECK (id = 1), " +
                            "ram_allowed INTEGER NOT NULL CHECK (ram_allowed IN (0, 1)))");
                        Execute("INSERT INTO settings (id, ram_allowed) VALUES (1, 1)");
                        Execute("PRAGMA user_version = 1");
                        goto case 1;
                    case 1:
                        MigrateLocalTools();
                        goto case 2;
                    case 2:
                        MigrateConversation();
                        MigrateAssistantPreferences();
                        goto case 3;
                    case 3:
                        MigrateReviewPreferences();
                        goto case 4;
                    case 4:
                        MigrateVoiceVolume();
                        break;
                    case SchemaVersion:
                        break;
                    default:
                        throw new InvalidDataException("The settings database schema is unsupported.");
                }

                ReadRamAllowed();
                Execute("CREATE TABLE IF NOT EXISTS interaction_options(id INTEGER PRIMARY KEY CHECK(id=1), flags INTEGER NOT NULL CHECK(flags BETWEEN 0 AND 31))");
                Execute("INSERT OR IGNORE INTO interaction_options VALUES(1,1)");
                Execute("CREATE TABLE IF NOT EXISTS adaptive_speaking(id INTEGER PRIMARY KEY CHECK(id=1), enabled INTEGER NOT NULL CHECK(enabled IN (0,1)))");
                Execute("INSERT OR IGNORE INTO adaptive_speaking VALUES(1,0)");
                // The 0.27 reader accepts only the existing five interaction bits.
                // A separate optional table lets both builds use this profile.
                Execute("CREATE TABLE IF NOT EXISTS orb_options(id INTEGER PRIMARY KEY CHECK(id=1), golden_orbit INTEGER NOT NULL CHECK(golden_orbit IN (0,1)))");
                Execute("CREATE TABLE IF NOT EXISTS living_options(id INTEGER PRIMARY KEY CHECK(id=1), flags INTEGER NOT NULL)");
                Execute("INSERT OR IGNORE INTO living_options(id,flags) VALUES(1,0)");
                Execute("CREATE TABLE IF NOT EXISTS control_options(id INTEGER PRIMARY KEY CHECK(id=1), flags INTEGER NOT NULL)");
                Execute("INSERT OR IGNORE INTO control_options(id,flags) VALUES(1,1024)");
                Execute("INSERT OR IGNORE INTO orb_options(id,golden_orbit) VALUES(1,1)");
                // Import the previous two-way choice once. Keep its constrained row intact for rollback.
                Execute("CREATE TABLE IF NOT EXISTS orb_design(id INTEGER PRIMARY KEY CHECK(id=1), style INTEGER NOT NULL CHECK(style BETWEEN 0 AND 4))");
                Execute("INSERT OR IGNORE INTO orb_design(id,style) SELECT id,1-golden_orbit FROM orb_options WHERE id=1");
                // Older players can still read their last supported shape. Picking any base
                // shape in either version clears the override in the same SQLite statement.
                Execute("CREATE TABLE IF NOT EXISTS orb_variant(id INTEGER PRIMARY KEY CHECK(id=1), style INTEGER NOT NULL CHECK(style BETWEEN 5 AND 9))");
                Execute("CREATE TRIGGER IF NOT EXISTS orb_base_choice AFTER UPDATE OF style ON orb_design BEGIN DELETE FROM orb_variant WHERE id=1; END");
                Execute("CREATE TABLE IF NOT EXISTS orb_colour(id INTEGER PRIMARY KEY CHECK(id=1), colour INTEGER NOT NULL CHECK(colour BETWEEN -1 AND 4))");
                Execute("INSERT OR IGNORE INTO orb_colour VALUES(1,-1)");
                Execute("CREATE TABLE IF NOT EXISTS auto_chat(id INTEGER PRIMARY KEY CHECK(id=1), enabled INTEGER NOT NULL CHECK(enabled IN (0,1)))");
                Execute("INSERT OR IGNORE INTO auto_chat VALUES(1,0)");
                Execute("CREATE TABLE IF NOT EXISTS local_routes(id INTEGER PRIMARY KEY CHECK(id=1), preference INTEGER NOT NULL CHECK(preference BETWEEN 0 AND 3))");
                Execute("INSERT OR IGNORE INTO local_routes VALUES(1,0)");
                Execute("CREATE TABLE IF NOT EXISTS button_hover(id INTEGER PRIMARY KEY CHECK(id=1), effect INTEGER NOT NULL CHECK(effect BETWEEN 0 AND 2))");
                Execute("INSERT OR IGNORE INTO button_hover VALUES(1,0)");
                // Keep the old choice readable if this profile is opened with an earlier build.
                Execute("CREATE TABLE IF NOT EXISTS button_hover_variant(id INTEGER PRIMARY KEY CHECK(id=1), effect INTEGER NOT NULL CHECK(effect BETWEEN 3 AND 5))");
                Execute("CREATE TRIGGER IF NOT EXISTS button_hover_base AFTER UPDATE OF effect ON button_hover BEGIN DELETE FROM button_hover_variant WHERE id=1; END");
                Execute("CREATE TABLE IF NOT EXISTS project_tools(id INTEGER PRIMARY KEY CHECK(id=1), options INTEGER NOT NULL CHECK(options BETWEEN 0 AND 7))");
                Execute("INSERT OR IGNORE INTO project_tools VALUES(1,7)");
                Execute("CREATE TABLE IF NOT EXISTS local_planning(id INTEGER PRIMARY KEY CHECK(id=1), enabled INTEGER NOT NULL CHECK(enabled IN (0,1)))");
                Execute("INSERT OR IGNORE INTO local_planning VALUES(1,0)");
                Execute("CREATE TABLE IF NOT EXISTS public_sources(id INTEGER PRIMARY KEY CHECK(id=1), enabled INTEGER NOT NULL CHECK(enabled IN (0,1)))");
                Execute("INSERT OR IGNORE INTO public_sources VALUES(1,0)");
                Execute("CREATE TABLE IF NOT EXISTS startup_style(id INTEGER PRIMARY KEY CHECK(id=1), mode INTEGER NOT NULL CHECK(mode BETWEEN 0 AND 2), debrief INTEGER NOT NULL CHECK(debrief IN (0,1)))");
                Execute("INSERT OR IGNORE INTO startup_style VALUES(1,0,1)");
                Execute("CREATE TABLE IF NOT EXISTS dock_options(id INTEGER PRIMARY KEY CHECK(id=1), layout TEXT NOT NULL CHECK(length(layout) BETWEEN 1 AND 256))");
                Execute("CREATE TABLE IF NOT EXISTS thought_checkpoint(id INTEGER PRIMARY KEY CHECK(id=1), payload TEXT NOT NULL)");
                Execute("CREATE TABLE IF NOT EXISTS thought_inbox (id TEXT PRIMARY KEY, payload TEXT NOT NULL)");
                Execute("CREATE TABLE IF NOT EXISTS routines (name TEXT PRIMARY KEY, payload TEXT NOT NULL)");
                Execute("CREATE TABLE IF NOT EXISTS memory_ledger(id INTEGER PRIMARY KEY CHECK(id=1), updated_utc INTEGER NOT NULL, payload TEXT NOT NULL CHECK(length(payload) BETWEEN 1 AND 8192))");
                CreateNotebook();
                CreateResponsibilities();
                CreateBriefSources();
                Execute("CREATE TABLE IF NOT EXISTS recent_messages (id INTEGER PRIMARY KEY, from_user INTEGER NOT NULL CHECK(from_user IN (0,1)), payload TEXT NOT NULL)");
                PurgeConversation(DateTime.UtcNow, GetConversationPreferences());
                Execute("COMMIT");
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    Native.sqlite3_exec(database, Utf8("ROLLBACK"),
                        IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
            }
        }

        private bool ReadRamAllowed()
        {
            long value = ReadOneInteger("SELECT ram_allowed FROM settings WHERE id = 1");
            if (value != 0 && value != 1)
            {
                throw new InvalidDataException("The RAM permission setting is invalid.");
            }
            return value == 1;
        }

        private long ReadOneInteger(string sql)
        {
            IntPtr statement = Prepare(sql);
            try
            {
                int result = Native.sqlite3_step(statement);
                if (result == SqliteDone ||
                    (result == SqliteRow && Native.sqlite3_column_type(statement, 0) != SqliteInteger))
                {
                    throw new InvalidDataException("An integer settings value is missing or invalid.");
                }
                if (result != SqliteRow)
                {
                    throw DatabaseError(result);
                }

                long value = Native.sqlite3_column_int64(statement, 0);
                result = Native.sqlite3_step(statement);
                if (result == SqliteRow)
                {
                    throw new InvalidDataException("The settings value appears more than once.");
                }
                if (result != SqliteDone)
                {
                    throw DatabaseError(result);
                }
                return value;
            }
            finally
            {
                Native.sqlite3_finalize(statement);
            }
        }

        private IntPtr Prepare(string sql)
        {
            byte[] statementText = Utf8(sql);
            IntPtr statement;
            CheckResult(Native.sqlite3_prepare_v2(database, statementText, statementText.Length,
                out statement, IntPtr.Zero));
            return statement;
        }

        private void Execute(string sql)
        {
            CheckResult(Native.sqlite3_exec(database, Utf8(sql),
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        }

        private static byte[] Utf8(string value)
        {
            return Encoding.UTF8.GetBytes(value + "\0");
        }

        private static void CheckResult(int result)
        {
            if (result != SqliteOk)
            {
                throw DatabaseError(result);
            }
        }

        private static Exception DatabaseError(int result)
        {
            int primaryResult = result & 0xff;
            switch (primaryResult)
            {
                case 1:  // SQLITE_ERROR on fixed SQL can indicate an incompatible schema.
                case 11: // SQLITE_CORRUPT
                case 17: // SQLITE_SCHEMA
                case 19: // SQLITE_CONSTRAINT
                case 26: // SQLITE_NOTADB
                    return new InvalidDataException("The settings database is invalid.");
                default:
                    return new IOException("The settings database operation failed.", primaryResult);
            }
        }

        private sealed class DatabaseHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private DatabaseHandle() : base(true)
            {
            }

            protected override bool ReleaseHandle()
            {
                return Native.sqlite3_close_v2(handle) == SqliteOk;
            }
        }

        private static partial class Native
        {
            private const string Library = "winsqlite3.dll";

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_open_v2(byte[] fileName, out DatabaseHandle handle,
                int flags, IntPtr vfsName);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_busy_timeout(DatabaseHandle handle, int milliseconds);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_exec(DatabaseHandle handle, byte[] sql,
                IntPtr callback, IntPtr callbackData, IntPtr errorMessage);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_prepare_v2(DatabaseHandle handle, byte[] sql,
                int byteCount, out IntPtr statement, IntPtr tail);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_bind_int(IntPtr statement, int position, int value);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_step(IntPtr statement);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_column_type(IntPtr statement, int column);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern long sqlite3_column_int64(IntPtr statement, int column);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_finalize(IntPtr statement);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_changes(DatabaseHandle handle);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_close_v2(IntPtr handle);
        }
    }
}
