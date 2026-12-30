using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

namespace Hermes.Storage
{
    internal sealed class BriefingSettings
    {
        public bool Automatic { get; set; }
        public bool Headlines { get; set; }
        // Absent on older encrypted records. Zero always means no suggestion.
        public int FocusMinutes { get; set; }
        public bool FocusWeekdaysOnly { get; set; }
        internal static readonly int[] FocusOptions = { 0, 15, 25, 30, 45, 60, 90 };
        public bool Song { get; set; }
        public string Town { get; set; }
        public string Priority { get; set; }
        public string PriorityDay { get; set; }
        // Old encrypted profiles contain one dated priority. Keep it readable and
        // store other planned dates in the same protected preferences record.
        public Dictionary<string, string> PlannedPriorities { get; set; }
        public string Tasks { get; set; }

        internal string PriorityOn(DateTime day)
        {
            string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), value;
            if (PriorityDay == key) return Priority ?? "";
            return PlannedPriorities != null && PlannedPriorities.TryGetValue(key, out value) ? value : "";
        }

        internal void SetPriority(DateTime day, string text)
        {
            string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (PlannedPriorities == null) PlannedPriorities = new Dictionary<string, string>();
            string value = (text ?? "").Trim();
            if (key == PriorityDay || String.IsNullOrWhiteSpace(Priority))
            {
                PlannedPriorities.Remove(key);
                Priority = value;
                PriorityDay = key;
            }
            else if (value.Length == 0) PlannedPriorities.Remove(key);
            else PlannedPriorities[key] = value;
        }

        private static bool ValidPriority(KeyValuePair<string,string> item)
        {
            DateTime day;
            return DateTime.TryParseExact(item.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) &&
                item.Value != null && item.Value.Length <= 140 && !item.Value.Any(char.IsControl);
        }
        public string LastDay { get; set; }

        internal void Validate()
        {
            if (!FocusOptions.Contains(FocusMinutes) || (Town ?? "").Length > 75 || (Priority ?? "").Length > 140 || (Tasks ?? "").Length > 600 ||
                (Town ?? "").Any(char.IsControl) || (Priority ?? "").Any(char.IsControl) ||
                (PlannedPriorities != null && (PlannedPriorities.Count > 366 || !PlannedPriorities.All(ValidPriority))))
                throw new InvalidDataException("Invalid briefing preferences.");
        }
    }

    internal sealed partial class SettingsStore
    {
        private void EnsureBriefing()
        {
            lock (gate) Execute("CREATE TABLE IF NOT EXISTS briefing_preferences (id INTEGER PRIMARY KEY CHECK(id=1),payload TEXT NOT NULL)");
        }

        internal BriefingSettings ReadBriefing()
        {
            EnsureBriefing();
            return ReadBriefingRecord();
        }

        // The dashboard is visible before the owner has opened Daily plan.
        // Looking at an unused list must not initialise the optional table.
        internal string PeekBriefingTasks()
        {
            if (ReadOneInteger("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='briefing_preferences'")==0)
                return null;
            return ReadBriefingRecord().Tasks;
        }

        private BriefingSettings ReadBriefingRecord()
        {
            var stored = Query("SELECT payload FROM briefing_preferences WHERE id=1", null, row => ReadText(row, 0));
            if (stored.Count == 0) return new BriefingSettings();
            var prefs = new JavaScriptSerializer { RecursionLimit = 4 }.Deserialize<BriefingSettings>(
                UnprotectConversation(stored[0], 540000, 360000));
            if (prefs == null) throw new InvalidDataException("Missing briefing preferences.");
            prefs.Validate();
            return prefs;
        }

        internal void SaveBriefing(BriefingSettings prefs)
        {
            prefs.Validate();
            EnsureBriefing();
            var payload = ProtectConversation(new JavaScriptSerializer().Serialize(prefs));
            if (!Update("INSERT OR REPLACE INTO briefing_preferences(id,payload) VALUES(1,?1)", stmt => BindText(stmt, 1, payload)))
                throw new InvalidDataException("Could not save briefing preferences.");
        }

        internal int InboxCount()
        {
            return Query("SELECT count(*) FROM thought_inbox", null, row => (int)Native.sqlite3_column_int64(row, 0))[0];
        }
    }
}
