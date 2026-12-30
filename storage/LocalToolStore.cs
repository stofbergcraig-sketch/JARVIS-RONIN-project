using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed partial class SettingsStore : ILocalToolStore
    {
        internal event Action ScheduleChanged;

        private void MigrateLocalTools()
        {
            Execute("CREATE TABLE tool_grants (capability INTEGER NOT NULL CHECK(capability IN (5,6,7,9)), " +
                "alias TEXT NOT NULL CHECK(length(alias) BETWEEN 1 AND 40), " +
                "target TEXT NOT NULL CHECK(length(target) BETWEEN 1 AND 2048), PRIMARY KEY(capability, alias))");
            Execute("CREATE TABLE scheduled (id INTEGER PRIMARY KEY AUTOINCREMENT, request TEXT NOT NULL UNIQUE, " +
                "due INTEGER NOT NULL CHECK(due BETWEEN 0 AND 3155378975999999999), " +
                "message TEXT NOT NULL CHECK(length(message) BETWEEN 1 AND 150), timer INTEGER NOT NULL CHECK(timer IN (0,1)))");
            Execute("CREATE INDEX scheduled_due ON scheduled(due, id)");
            Execute("PRAGMA user_version = 2");
        }

        public string FindGrant(Capability capability, string alias)
        {
            var rows = Query("SELECT target FROM tool_grants WHERE capability=?1 AND alias=?2",
                statement => { BindInt(statement, 1, (long)capability); BindText(statement, 2, alias); },
                statement => ReadText(statement, 0));
            return rows.Count == 0 ? null : rows[0];
        }

        internal IList<KeyValuePair<string, string>> ListGrants(Capability capability)
        {
            return Query("SELECT alias,target FROM tool_grants WHERE capability=?1 ORDER BY alias LIMIT 65",
                statement => BindInt(statement, 1, (long)capability),
                statement => new KeyValuePair<string, string>(ReadText(statement, 0), ReadText(statement, 1)));
        }

        internal bool SetGrant(Capability capability, string alias, string target)
        {
            return Update(target == null ? "DELETE FROM tool_grants WHERE capability=?1 AND alias=?2" :
                "INSERT INTO tool_grants(capability,alias,target) SELECT ?1,?2,?3 WHERE " +
                "(SELECT count(*) FROM tool_grants WHERE capability=?1)<64 OR EXISTS(" +
                "SELECT 1 FROM tool_grants WHERE capability=?1 AND alias=?2) " +
                "ON CONFLICT(capability,alias) DO UPDATE SET target=excluded.target",
                statement =>
                {
                    BindInt(statement, 1, (long)capability);
                    BindText(statement, 2, alias);
                    if (target != null) BindText(statement, 3, target);
                });
        }

        public long AddScheduled(Guid requestId, DateTime dueUtc, string message, bool timer)
        {
            string request = requestId.ToString("N");
            var ids = Query("INSERT INTO scheduled(request,due,message,timer) SELECT ?1,?2,?3,?4 " +
                "WHERE (SELECT count(*) FROM scheduled)<64 ON CONFLICT(request) DO NOTHING RETURNING id",
                stmt =>
                {
                    BindText(stmt, 1, request);
                    BindInt(stmt, 2, dueUtc.Ticks);
                    BindText(stmt, 3, message);
                    BindInt(stmt, 4, timer ? 1 : 0);
                }, stmt => Native.sqlite3_column_int64(stmt, 0));
            if (ids.Count == 0)
                ids = Query("SELECT id FROM scheduled WHERE request=?1", stmt => BindText(stmt, 1, request),
                    stmt => Native.sqlite3_column_int64(stmt, 0));
            if (ids.Count == 0)
                return 0;
            OnScheduleChanged();
            return ids[0];
        }

        public IList<ScheduledItem> ListScheduled()
        {
            return Query("SELECT id,due,message,timer FROM scheduled ORDER BY due,id LIMIT 64", null, statement =>
                new ScheduledItem(Native.sqlite3_column_int64(statement, 0),
                    new DateTime(Native.sqlite3_column_int64(statement, 1), DateTimeKind.Utc),
                    ReadText(statement, 2), Native.sqlite3_column_int64(statement, 3) == 1));
        }

        public bool RemoveScheduled(long id)
        {
            return Update("DELETE FROM scheduled WHERE id=?1", stmt => BindInt(stmt, 1, id));
        }

        public ScheduledItem MoveScheduled(long id, DateTime dueUtc)
        {
            var updated = Query("UPDATE scheduled SET due=?2 WHERE id=?1 RETURNING id,due,message,timer",
                stmt => { BindInt(stmt, 1, id); BindInt(stmt, 2, dueUtc.Ticks); },
                stmt => new ScheduledItem(Native.sqlite3_column_int64(stmt, 0),
                    new DateTime(Native.sqlite3_column_int64(stmt, 1), DateTimeKind.Utc),
                    ReadText(stmt, 2), Native.sqlite3_column_int64(stmt, 3) == 1));
            if (updated.Count == 0)
                return null;
            OnScheduleChanged();
            return updated[0];
        }

        private void OnScheduleChanged()
        {
            var changed = ScheduleChanged;
            if (changed != null)
                changed();
        }

        private List<T> Query<T>(string sql, Action<IntPtr> bind, Func<IntPtr, T> read)
        {
            lock (gate)
            {
                var results = new List<T>();
                IntPtr statement = Prepare(sql);
                try
                {
                    if (bind != null) bind(statement);
                    int result;
                    while ((result = Native.sqlite3_step(statement)) == SqliteRow)
                        results.Add(read(statement));
                    if (result != SqliteDone)
                        throw DatabaseError(result);
                    return results;
                }
                finally { Native.sqlite3_finalize(statement); }
            }
        }

        private bool Update(string sql, Action<IntPtr> bind)
        {
            lock (gate)
            {
                Query(sql, bind, _ => false);
                return Native.sqlite3_changes(database) == 1;
            }
        }

        private static string ReadText(IntPtr statement, int column)
        {
            IntPtr value = Native.sqlite3_column_text16(statement, column);
            if (value == IntPtr.Zero)
                throw new InvalidDataException("Missing text in local settings.");
            return Marshal.PtrToStringUni(value);
        }

        private static void BindText(IntPtr statement, int index, string text)
        {
            CheckResult(Native.sqlite3_bind_text16(statement, index, text, checked(text.Length * 2), new IntPtr(-1)));
        }

        private static void BindInt(IntPtr statement, int index, long value)
        {
            CheckResult(Native.sqlite3_bind_int64(statement, index, value));
        }

        private static partial class Native
        {
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
            internal static extern int sqlite3_bind_text16(IntPtr statement, int index, string text, int bytes, IntPtr destructor);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);
        }
    }
}
