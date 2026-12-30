using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    // One deliberately selected event, with no contacts, alarm, attachments or chat.
    internal static class ReminderCalendarFile
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private static string Stamp(DateTime utc)
        {
            return utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        }

        private static string Summary(string message)
        {
            var text = "SUMMARY:" + message.Replace("\\", "\\\\").Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace("\n", "\\n").Replace(";", "\\;").Replace(",", "\\,");
            if (text.Any(char.IsControl)) throw new ArgumentException("Unsupported character in reminder.");
            // RFC 5545 folds at 75 UTF-8 octets, including the continuation space.
            var result = new StringBuilder();
            var chars = text.ToCharArray();
            int used = 0;
            for (int i = 0; i < text.Length;)
            {
                int length = char.IsSurrogatePair(text, i) ? 2 : 1;
                int bytes = Utf8.GetByteCount(chars, i, length);
                if (used + bytes > 75)
                {
                    result.Append("\r\n ");
                    used = 1;
                }
                result.Append(text, i, length);
                used += bytes;
                i += length;
            }
            return result.ToString();
        }

        internal static bool Save(SettingsStore store, ScheduledItem selected, string path)
        {
            if (selected == null || selected.Timer || selected.DueUtc.Kind != DateTimeKind.Utc) return false;
            if (string.IsNullOrEmpty(path) || path.Length < 4 || path.IndexOf(':', 2) >= 0 ||
                !string.Equals(Path.GetExtension(path), ".ics", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a calendar file.");
            string directory = Program.ValidateLocalDirectory(Path.GetDirectoryName(path));
            // The save picker can stay open while another turn moves or cancels this reminder.
            var item = store.ListScheduled().SingleOrDefault(s => s.Id == selected.Id && !s.Timer);
            var now = DateTime.UtcNow;
            if (item == null || item.DueUtc <= now || item.DueUtc != selected.DueUtc ||
                item.Message != selected.Message || string.IsNullOrWhiteSpace(item.Message)) return false;
            var bytes = Utf8.GetBytes(string.Join("\r\n", new[] {
                "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//" + RoninIdentity.Display + "//Reminder//EN", "BEGIN:VEVENT",
                "UID:" + Guid.NewGuid().ToString("N") + "@" + RoninIdentity.Key + ".local", "DTSTAMP:" + Stamp(now),
                "DTSTART:" + Stamp(item.DueUtc), Summary(item.Message), "CLASS:PRIVATE", "TRANSP:TRANSPARENT",
                "END:VEVENT", "END:VCALENDAR", ""
            }));
            using (var file = new FileStream(Path.Combine(directory, Path.GetFileName(path)),
                FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.Write(bytes, 0, bytes.Length);
            return true;
        }
    }
}
