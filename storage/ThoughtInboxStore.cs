using System;
using System.IO;
using System.Linq;

namespace Hermes.Storage
{
    internal sealed class InboxEntry
    {
        internal Guid Id;
        internal string Text;
    }

    internal sealed partial class SettingsStore
    {
        internal bool CaptureThought(string note)
        {
            if (string.IsNullOrWhiteSpace(note) || note.Length > 180) return false;
            var encrypted = ProtectConversation(note.Trim());
            return Update("INSERT INTO thought_inbox(id,payload) SELECT ?1,?2 WHERE (SELECT count(*) FROM thought_inbox)<100",
                s => { BindText(s, 1, Guid.NewGuid().ToString("N")); BindText(s, 2, encrypted); });
        }
        internal InboxEntry FirstThought()
        {
            return Query("SELECT id,payload FROM thought_inbox ORDER BY rowid LIMIT 1", null, s =>
                new InboxEntry { Id = Guid.ParseExact(ReadText(s, 0), "N"), Text = UnprotectConversation(ReadText(s, 1), MaximumEncodedUser, MaximumUserBytes) }).FirstOrDefault();
        }
        internal bool DismissThought(Guid id)
        {
            return Update("DELETE FROM thought_inbox WHERE id=?1", s => BindText(s, 1, id.ToString("N")));
        }
        internal bool ScheduleThought(InboxEntry entry, DateTime utc, string reminderTitle = null)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Text)) return false;
            string reminder = reminderTitle ?? entry.Text;
            if (string.IsNullOrWhiteSpace(reminder) || reminder.Length > 150) return false;
            if (utc.Kind != DateTimeKind.Utc || utc <= DateTime.UtcNow) return false;
            lock (gate)
            {
                Execute("BEGIN IMMEDIATE");
                try
                {
                    if (!Update("INSERT INTO scheduled(request,due,message,timer) SELECT id,?2,?3,0 FROM thought_inbox WHERE id=?1 AND (SELECT count(*) FROM scheduled)<64",
                        s => { BindText(s, 1, entry.Id.ToString("N")); BindInt(s, 2, utc.Ticks); BindText(s, 3, reminder); }))
                    { Execute("ROLLBACK"); return false; }
                    if (!DismissThought(entry.Id)) throw new InvalidDataException("The inbox item changed.");
                    Execute("COMMIT");
                }
                catch { Execute("ROLLBACK"); throw; }
            }
            OnScheduleChanged();
            return true;
        }
    }
}
