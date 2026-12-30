using System;
using System.IO;

namespace Hermes.Storage
{
    internal sealed partial class SettingsStore
    {
        internal void SaveCheckpoint(string note, string app)
        {
            if (string.IsNullOrWhiteSpace(note) || note.Length > 240 || (app != null && !Hermes.Core.LocalTools.ValidAlias(app)))
                throw new InvalidDataException("Invalid checkpoint.");
            string payload = ProtectConversation((app ?? "") + "\n" + note);
            Update("INSERT OR REPLACE INTO thought_checkpoint(id,payload) VALUES(1,?1)", stmt => BindText(stmt, 1, payload));
        }

        internal string[] ReadCheckpoint()
        {
            var rows = Query("SELECT payload FROM thought_checkpoint WHERE id=1", null, stmt => {
                string value = UnprotectConversation(ReadText(stmt, 0), 12000, 8192);
                int split = value.IndexOf('\n');
                if (split < 0) throw new InvalidDataException("Invalid checkpoint.");
                string app = value.Substring(0, split);
                string note = value.Substring(split + 1);
                if (note.Length == 0 || note.Length > 240 || (app.Length > 0 && !Hermes.Core.LocalTools.ValidAlias(app)))
                    throw new InvalidDataException("Invalid checkpoint.");
                return new[] { note, app.Length == 0 ? null : app };
            });
            return rows.Count == 0 ? null : rows[0];
        }

        internal bool ClearCheckpoint() { return Update("DELETE FROM thought_checkpoint WHERE id=1", null); }
    }
}
