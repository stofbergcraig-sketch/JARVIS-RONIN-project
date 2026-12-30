using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Hermes.Storage
{
    internal sealed class ConversationPreferences
    {
        internal readonly bool Enabled;
        internal readonly int RetentionDays;

        internal ConversationPreferences(bool enabled, int retentionDays)
        {
            Enabled = enabled;
            RetentionDays = retentionDays;
        }
    }

    internal sealed class ConversationExchange
    {
        internal readonly Guid Id;
        internal readonly DateTime CreatedUtc;
        internal readonly string UserText;
        internal readonly string AssistantText;

        internal ConversationExchange(Guid id, DateTime createdUtc, string userText, string assistantText)
        {
            Id = id;
            CreatedUtc = createdUtc;
            UserText = userText;
            AssistantText = assistantText;
        }
    }

    internal sealed partial class SettingsStore
    {
        internal const int MaximumConversationExchanges = 100;
        internal const int DefaultConversationRetentionDays = 7;
        internal const int MaximumConversationRetentionDays = 90;
        private const int MaximumUserBytes = 8192;
        private const int MaximumAssistantBytes = 16384;
        private const int MaximumEncodedUser = 12000;
        private const int MaximumEncodedAssistant = 23000;
        private static readonly UTF8Encoding ConversationEncoding = new UTF8Encoding(false, true);
        private static readonly byte[] ConversationEntropy = Encoding.ASCII.GetBytes("HERMES/history/v1");

        // Only an explicit save from the ledger editor writes these user-authored notes.
        internal static string NormaliseLedger(string text)
        {
            var lines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in (text ?? "").Split('\r', '\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || !seen.Add(line)) continue;
                if (line.Length > 150 || lines.Count >= 8 || line.IndexOf("[MEMORY LEDGER]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("[/MEMORY LEDGER]", StringComparison.OrdinalIgnoreCase) >= 0) return null;
                foreach (char ch in line)
                    if (char.IsControl(ch) || ch == '\u2028' || ch == '\u2029') return null;
                lines.Add(line);
            }
            return string.Join("\n", lines);
        }

        internal void SaveLedger(string text)
        {
            var notes = NormaliseLedger(text);
            if (notes == null) throw new ArgumentException("Invalid memory ledger.");
            if (notes.Length == 0)
            {
                lock (gate) Execute("DELETE FROM memory_ledger");
                return;
            }
            string payload = ProtectConversation(notes);
            if (!Update("INSERT OR REPLACE INTO memory_ledger(id,updated_utc,payload) VALUES(1,?1,?2)", stmt => {
                BindInt(stmt, 1, DateTime.UtcNow.Ticks);
                BindText(stmt, 2, payload);
            })) throw new InvalidDataException("Could not save the memory ledger.");
        }

        internal string ReadLedger()
        {
            var rows = Query("SELECT payload FROM memory_ledger WHERE id=1", null, stmt => ReadText(stmt, 0));
            if (rows.Count == 0) return "";
            string notes = UnprotectConversation(rows[0], 8192, 4096);
            if (NormaliseLedger(notes) != notes) throw new InvalidDataException("Invalid memory ledger.");
            return notes;
        }

        private void MigrateConversation()
        {
            Execute("CREATE TABLE conversation_preferences (id INTEGER PRIMARY KEY CHECK(id=1), " +
                "enabled INTEGER NOT NULL CHECK(enabled IN (0,1)), " +
                "retention_days INTEGER NOT NULL CHECK(retention_days BETWEEN 1 AND 90))");
            Execute("INSERT INTO conversation_preferences(id,enabled,retention_days) VALUES(1,0,7)");
            Execute("CREATE TABLE conversation_exchanges (id TEXT NOT NULL UNIQUE CHECK(length(id)=32), " +
                "created_utc INTEGER NOT NULL CHECK(created_utc BETWEEN 0 AND 3155378975999999999), " +
                "user_payload TEXT NOT NULL CHECK(length(user_payload) BETWEEN 1 AND 12000), " +
                "assistant_payload TEXT NOT NULL CHECK(length(assistant_payload) BETWEEN 1 AND 23000))");
            Execute("CREATE INDEX conversation_recent ON conversation_exchanges(created_utc)");
            Execute("PRAGMA user_version = 3");
        }

        internal ConversationPreferences GetConversationPreferences()
        {
            var rows = Query("SELECT enabled,retention_days FROM conversation_preferences WHERE id=1", null, stmt =>
            {
                var enabled = Native.sqlite3_column_int64(stmt, 0);
                var days = Native.sqlite3_column_int64(stmt, 1);
                if ((enabled != 0 && enabled != 1) || days < 1 || days > MaximumConversationRetentionDays)
                    throw new InvalidDataException("The conversation preference is invalid.");
                return new ConversationPreferences(enabled == 1, (int)days);
            });
            if (rows.Count != 1)
                throw new InvalidDataException("The conversation preference is missing.");
            return rows[0];
        }

        internal void SetConversationPreferences(bool enabled, int retentionDays)
        {
            if (retentionDays < 1 || retentionDays > MaximumConversationRetentionDays)
                throw new ArgumentOutOfRangeException("retentionDays");

            InConversationTransaction(() =>
            {
                if (!Update("UPDATE conversation_preferences SET enabled=?1,retention_days=?2 WHERE id=1", stmt =>
                {
                    BindInt(stmt, 1, enabled ? 1 : 0);
                    BindInt(stmt, 2, retentionDays);
                }))
                    throw new InvalidDataException("The conversation preference is missing.");
                PurgeConversation(DateTime.UtcNow, new ConversationPreferences(enabled, retentionDays));
                return true;
            });
        }

        internal bool SaveConversationExchange(Guid turnId, string userText, string assistantText)
        {
            if (!ValidConversationExchange(turnId, userText, assistantText))
                return false;

            return InConversationTransaction(() =>
            {
                var preferences = GetConversationPreferences();
                if (!preferences.Enabled)
                    return false;

                var now = DateTime.UtcNow;
                PurgeConversation(now, preferences);
                bool inserted = Update("INSERT INTO conversation_exchanges(id,created_utc,user_payload,assistant_payload) " +
                    "VALUES(?1,?2,?3,?4) ON CONFLICT(id) DO NOTHING", stmt =>
                {
                    BindText(stmt, 1, turnId.ToString("N"));
                    BindInt(stmt, 2, now.Ticks);
                    BindText(stmt, 3, ProtectConversation(userText));
                    BindText(stmt, 4, ProtectConversation(assistantText));
                });
                if (inserted)
                {
                    Query("DELETE FROM conversation_exchanges WHERE rowid IN " +
                        "(SELECT rowid FROM conversation_exchanges ORDER BY created_utc DESC,rowid DESC LIMIT -1 OFFSET ?1)",
                        stmt => BindInt(stmt, 1, MaximumConversationExchanges), _ => false);
                }
                return inserted;
            });
        }

        internal bool UpdateConversationExchange(Guid turnId, string userText, string assistantText)
        {
            if (!ValidConversationExchange(turnId, userText, assistantText))
                return false;

            return InConversationTransaction(() =>
            {
                var preferences = GetConversationPreferences();
                if (!preferences.Enabled)
                    return false;
                PurgeConversation(DateTime.UtcNow, preferences);
                return Update("UPDATE conversation_exchanges SET user_payload=?2,assistant_payload=?3 WHERE id=?1", stmt =>
                {
                    BindText(stmt, 1, turnId.ToString("N"));
                    BindText(stmt, 2, ProtectConversation(userText));
                    BindText(stmt, 3, ProtectConversation(assistantText));
                });
            });
        }

        internal bool DeleteConversationExchange(Guid turnId)
        {
            return Update("DELETE FROM conversation_exchanges WHERE id=?1", stmt =>
                BindText(stmt, 1, turnId.ToString("N")));
        }

        internal void ClearConversationHistory()
        {
            lock (gate)
                Execute("DELETE FROM conversation_exchanges");
        }

        internal IList<ConversationExchange> ListConversationExchanges(int limit)
        {
            ValidateConversationLimit(limit);
            return InConversationTransaction<IList<ConversationExchange>>(() =>
            {
                var preferences = GetConversationPreferences();
                if (!preferences.Enabled)
                    return new List<ConversationExchange>();
                PurgeConversation(DateTime.UtcNow, preferences);
                var matches = Query("SELECT id,created_utc,user_payload,assistant_payload FROM conversation_exchanges " +
                    "ORDER BY created_utc DESC,rowid DESC LIMIT ?1", stmt => BindInt(stmt, 1, limit), ReadConversation);
                matches.Reverse();
                return matches;
            });
        }

        internal IList<ConversationExchange> SearchConversationExchanges(string query, int limit)
        {
            ValidateConversationLimit(limit);
            if (string.IsNullOrWhiteSpace(query))
                return ListConversationExchanges(limit);
            if (query.Length > 240)
                throw new ArgumentOutOfRangeException("query");

            var all = ListConversationExchanges(MaximumConversationExchanges);
            var matches = new List<ConversationExchange>();
            for (int i = all.Count - 1; i >= 0 && matches.Count < limit; i--)
            {
                var exchange = all[i];
                if (exchange.UserText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    exchange.AssistantText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    matches.Add(exchange);
            }
            matches.Reverse();
            return matches;
        }

        internal int ExportConversationHistory(TextWriter writer)
        {
            if (writer == null)
                throw new ArgumentNullException("writer");
            var exchanges = ListConversationExchanges(MaximumConversationExchanges);
            foreach (var exchange in exchanges)
            {
                writer.WriteLine(exchange.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteLine("You");
                writer.WriteLine(exchange.UserText);
                writer.WriteLine(RoninIdentity.Display);
                writer.WriteLine(exchange.AssistantText);
                writer.WriteLine();
            }
            return exchanges.Count;
        }

        private T InConversationTransaction<T>(Func<T> action)
        {
            lock (gate)
            {
                Execute("BEGIN IMMEDIATE");
                bool committed = false;
                try
                {
                    var result = action();
                    Execute("COMMIT");
                    committed = true;
                    return result;
                }
                finally
                {
                    if (!committed)
                        Native.sqlite3_exec(database, Utf8("ROLLBACK"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
            }
        }

        private void PurgeConversation(DateTime now, ConversationPreferences preference)
        {
            if (preference.Enabled)
                Query("DELETE FROM conversation_exchanges WHERE created_utc<?1", stmt =>
                    BindInt(stmt, 1, now.AddDays(-preference.RetentionDays).Ticks), _ => false);
            else
                Execute("DELETE FROM conversation_exchanges");
        }

        private static void ValidateConversationLimit(int limit)
        {
            if (limit < 1 || limit > MaximumConversationExchanges)
                throw new ArgumentOutOfRangeException("limit");
        }

        private static bool ValidConversationExchange(Guid turnId, string userText, string assistantText)
        {
            return turnId != Guid.Empty && ValidConversationText(userText, MaximumUserBytes) &&
                ValidConversationText(assistantText, MaximumAssistantBytes);
        }

        private static bool ValidConversationText(string text, int maximum)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > maximum || text.IndexOf('\0') >= 0)
                return false;
            try { return ConversationEncoding.GetByteCount(text) <= maximum; }
            catch (EncoderFallbackException) { return false; }
        }

        private static string ProtectConversation(string text)
        {
            var bytes = ConversationEncoding.GetBytes(text);
            try
            {
                return Convert.ToBase64String(ProtectedData.Protect(bytes, ConversationEntropy, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException error) { throw new InvalidDataException("Windows could not protect this saved exchange.", error); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        private static string UnprotectConversation(string encrypted, int maximumEncoded, int maximumBytes)
        {
            if (encrypted.Length == 0 || encrypted.Length > maximumEncoded)
                throw new InvalidDataException("A saved conversation entry exceeds its storage bound.");
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(encrypted),
                    ConversationEntropy, DataProtectionScope.CurrentUser);
                try
                {
                    if (bytes.Length < 1 || bytes.Length > maximumBytes)
                        throw new InvalidDataException("A saved conversation entry exceeds its storage bound.");
                    return ConversationEncoding.GetString(bytes);
                }
                finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            catch (FormatException error) { throw new InvalidDataException("A saved conversation entry is invalid.", error); }
            catch (CryptographicException error) { throw new InvalidDataException("A saved conversation entry could not be read.", error); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("A saved conversation entry has invalid text.", error); }
        }

        private static ConversationExchange ReadConversation(IntPtr stmt)
        {
            Guid turnId;
            var ticks = Native.sqlite3_column_int64(stmt, 1);
            if (!Guid.TryParseExact(ReadText(stmt, 0), "N", out turnId) || turnId == Guid.Empty ||
                ticks < 0 || ticks > DateTime.MaxValue.Ticks)
                throw new InvalidDataException("A saved conversation entry has an invalid identity.");
            return new ConversationExchange(turnId, new DateTime(ticks, DateTimeKind.Utc),
                UnprotectConversation(ReadText(stmt, 2), MaximumEncodedUser, MaximumUserBytes),
                UnprotectConversation(ReadText(stmt, 3), MaximumEncodedAssistant, MaximumAssistantBytes));
        }
    }
}
