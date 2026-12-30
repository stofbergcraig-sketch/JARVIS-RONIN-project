using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Storage
{
    internal enum NotebookSection { Personal, Project, Working }

    internal sealed class NotebookEntry
    {
        internal readonly NotebookSection Section;
        internal readonly string Folder, Topic, Body, Reference;
        internal readonly Guid Id;
        internal readonly DateTime UpdatedUtc;

        internal NotebookEntry(NotebookSection section, string folder, string topic, string body, string reference,
            Guid id, DateTime updatedUtc)
        {
            Section = section;
            Folder = Clean(folder, 48);
            Topic = Clean(topic, 48);
            Body = Clean(body, section == NotebookSection.Personal ? 100 : 750);
            Reference = Clean(reference, 120);
            Id = id;
            UpdatedUtc = updatedUtc;
            if (!Enum.IsDefined(typeof(NotebookSection), section) || (section == NotebookSection.Personal) != (Folder.Length == 0)
                || Topic.Length == 0 || Body.Length == 0 || id == Guid.Empty || updatedUtc.Kind != DateTimeKind.Utc)
                throw new ArgumentException("A title and note are required. Project and working notes need a project or task name.");
        }

        private static string Clean(string value, int limit)
        {
            value = (value ?? "").Trim();
            if (value.Length > limit || value.IndexOfAny(new[] { '\r', '\n' }) >= 0 || value.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029') ||
                value.IndexOf("MEMORY LEDGER]", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new ArgumentException("Use plain single-line text within the length limit.");
            return value;
        }

        internal string Line { get { return Topic + ": " + Body; } }
        internal string Origin
        {
            get
            {
                return "Entered by you in " + (Section == NotebookSection.Personal ? "Personal wiki" :
                    (Section == NotebookSection.Project ? "Project notes" : "Working notes") + " · " + Folder)
                    + " on " + UpdatedUtc.ToLocalTime().ToString("d MMM yyyy 'at' HH:mm", CultureInfo.GetCultureInfo("en-GB"))
                    + (Reference.Length > 0 ? ". Your source: " + Reference : ".");
            }
        }
        private static string Subject(string topic)
        {
            return Regex.Replace(Regex.Replace(topic.Trim(), @"\s+", " ").ToLowerInvariant(),
                @"\b(due date|deadline|submission date|due by)\b", "deadline");
        }
        internal bool SameSubject(NotebookEntry entry)
        {
            return entry.Section == Section && String.Equals(Folder, entry.Folder, StringComparison.OrdinalIgnoreCase)
                && Subject(entry.Topic) == Subject(Topic);
        }
        public override string ToString() { return (Folder.Length > 0 ? Folder + "   /   " : "") + Topic; }
    }

    internal sealed partial class SettingsStore
    {
        private void CreateNotebook()
        {
            Execute("CREATE TABLE IF NOT EXISTS notebook_v1(id TEXT PRIMARY KEY NOT NULL CHECK(length(id)=32)," +
                "section INTEGER NOT NULL CHECK(section BETWEEN 0 AND 2), revision INTEGER NOT NULL CHECK(revision BETWEEN 1 AND 3155378975999999999)," +
                "payload TEXT NOT NULL CHECK(length(payload) BETWEEN 1 AND 8192))");
        }

        internal List<NotebookEntry> ReadNotebook(NotebookSection section)
        {
            return Query("SELECT id,revision,payload FROM notebook_v1 WHERE section=?1 ORDER BY revision DESC,id LIMIT 64",
                stmt => BindInt(stmt, 1, (int)section), stmt =>
                {
                    var id = ReadText(stmt, 0);
                    var revision = Native.sqlite3_column_int64(stmt, 1);
                    var parts = UnprotectConversation(ReadText(stmt, 2), 8192, 4096).Split('\n');
                    Guid key;
                    if (parts.Length != 7 || !Guid.TryParseExact(id, "N", out key) || parts[0] != id ||
                        parts[1] != section.ToString() || parts[2] != revision.ToString(CultureInfo.InvariantCulture))
                        throw new InvalidDataException("The notebook entry is invalid.");
                    try
                    {
                        return new NotebookEntry(section, parts[3], parts[4], parts[5], parts[6], key, new DateTime(revision, DateTimeKind.Utc));
                    }
                    catch (ArgumentException error) { throw new InvalidDataException("The notebook entry is invalid.", error); }
                });
        }

        // One named fact per scope. A conflicting creation can never overwrite the existing entry.
        // An editor revising a stale copy must reload before confirming a change.
        internal NotebookEntry SaveNotebook(NotebookSection section, string folder, string topic, string body, string source, NotebookEntry editing)
        {
            if (editing != null && editing.Section != section) throw new ArgumentException("Select the note in its original section.");
            var now = DateTime.UtcNow;
            if (editing != null && editing.UpdatedUtc >= now) now = editing.UpdatedUtc.AddTicks(1);
            var entry = new NotebookEntry(section, folder, topic, body, source, editing == null ? Guid.NewGuid() : editing.Id, now);
            string id = entry.Id.ToString("N");
            var payload = ProtectConversation(string.Join("\n", id, section.ToString(), now.Ticks.ToString(CultureInfo.InvariantCulture),
                entry.Folder, entry.Topic, entry.Body, entry.Reference));
            return InConversationTransaction(() =>
            {
                var current = ReadNotebook(section);
                var existing = current.FirstOrDefault(n => n.Id != entry.Id && n.SameSubject(entry));
                if (existing != null)
                    throw new ArgumentException((existing.Body == entry.Body ? "Already saved" : "Conflicting value") +
                        " under “" + existing.Topic + "”. Edit the existing note to change it.");
                if (editing == null && current.Count >= (section == NotebookSection.Personal ? 12 : 64))
                    throw new ArgumentException("This section is full. Remove an old note first.");
                bool saved = Update(editing == null ?
                    "INSERT INTO notebook_v1(id,section,revision,payload) VALUES(?1,?2,?3,?4)" :
                    "UPDATE notebook_v1 SET revision=?3,payload=?4 WHERE id=?1 AND section=?2 AND revision=?5",
                    stmt => {
                        BindText(stmt, 1, id);
                        BindInt(stmt, 2, (int)section);
                        BindInt(stmt, 3, now.Ticks);
                        BindText(stmt, 4, payload);
                        if (editing != null) BindInt(stmt, 5, editing.UpdatedUtc.Ticks);
                    });
                if (!saved) throw new ArgumentException("This entry changed. Reload before saving.");
                return entry;
            });
        }

        internal bool RemoveNotebook(NotebookEntry entry)
        {
            return Update("DELETE FROM notebook_v1 WHERE id=?1 AND section=?2 AND revision=?3", stmt => {
                BindText(stmt, 1, entry.Id.ToString("N"));
                BindInt(stmt, 2, (int)entry.Section);
                BindInt(stmt, 3, entry.UpdatedUtc.Ticks);
            });
        }

        internal string ReadChatMemory()
        {
            // Only user-saved personal facts enter the existing local relevance selector.
            // Sources and project / working notes never leave their dedicated lookup path.
            return String.Join("\n", ReadLedger().Split('\n').Concat(ReadNotebook(NotebookSection.Personal)
                .Select(entry => entry.Line)).Where(line => line.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
        }
    }
}
