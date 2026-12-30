using System.Collections.Generic;

namespace Hermes.Storage
{
    internal sealed partial class SettingsStore
    {
        internal const int RecentMessageLimit = 15;
        // A displayed reply may contain a multi-page local document excerpt.
        internal const int RecentMessageMaxChars = 32768;

        internal void AddRecentMessage(bool fromUser, string text)
        {
            var protectedText = ProtectConversation(text);
            InConversationTransaction(() =>
            {
                Update("INSERT INTO recent_messages(from_user,payload) VALUES(?1,?2)", stmt =>
                {
                    BindInt(stmt, 1, fromUser ? 1 : 0);
                    BindText(stmt, 2, protectedText);
                });
                Query("DELETE FROM recent_messages WHERE id IN (SELECT id FROM recent_messages ORDER BY id DESC LIMIT -1 OFFSET ?1)",
                    stmt => BindInt(stmt, 1, RecentMessageLimit), stmt => false);
                return true;
            });
        }

        internal IList<KeyValuePair<bool,string>> ReadRecentMessages()
        {
            var rows = Query("SELECT from_user,payload FROM recent_messages ORDER BY id DESC LIMIT ?1",
                stmt => BindInt(stmt, 1, RecentMessageLimit),
                stmt => new KeyValuePair<bool,string>(Native.sqlite3_column_int64(stmt, 0) == 1,
                    UnprotectConversation(ReadText(stmt, 1), RecentMessageMaxChars * 5, RecentMessageMaxChars * 3)));
            rows.Reverse();
            return rows;
        }
    }
}
