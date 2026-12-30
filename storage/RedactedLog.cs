using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace Hermes.Storage
{
    internal enum LogEvent
    {
        Started,
        Completed,
        Denied,
        Unsupported,
        Unavailable,
        Stopped,
        TimedOut,
        SettingsUnavailable,
        SettingsChanged,
        ApprovalRequested
    }

    internal sealed class RedactedLog
    {
        private const long MaximumFileBytes = 64 * 1024;
        private readonly string directory;
        private readonly string currentPath;
        private readonly string previousPath;
        private readonly string lockPath;
        private readonly object gate = new object();

        internal RedactedLog(string dataDirectory)
        {
            directory = Path.GetFullPath(dataDirectory);
            currentPath = Path.Combine(directory, "events.log");
            previousPath = Path.Combine(directory, "events.previous.log");
            lockPath = Path.Combine(directory, "events.lock");
        }

        internal bool Write(Guid id, LogEvent entry)
        {
            if (!Enum.IsDefined(typeof(LogEvent), entry))
            {
                return false;
            }

            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    using (File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        string line = string.Format(CultureInfo.InvariantCulture, "{0:O}|{1:D}|{2}\r\n",
                            DateTime.UtcNow, id, entry);
                        byte[] bytes = Encoding.UTF8.GetBytes(line);
                        RotateIfNeeded(bytes.Length);
                        using (FileStream stream = File.Open(currentPath, FileMode.Append,
                            FileAccess.Write, FileShare.Read))
                        {
                            stream.Write(bytes, 0, bytes.Length);
                        }
                    }
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
                catch (UnauthorizedAccessException)
                {
                    return false;
                }
                catch (SecurityException)
                {
                    return false;
                }
            }
        }

        internal IList<string> ReadRecentTasks()
        {
            var last = new Dictionary<Guid, Tuple<DateTime, LogEvent>>();
            lock (gate)
            {
                ReadTaskEvents(previousPath, last);
                ReadTaskEvents(currentPath, last);
            }
            return last.Values.OrderByDescending(entry => entry.Item1).Take(40)
                .Select(entry => entry.Item1.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) +
                    "  ·  " + TaskStatus(entry.Item2)).ToList().AsReadOnly();
        }

        private static void ReadTaskEvents(string path, IDictionary<Guid, Tuple<DateTime, LogEvent>> tasks)
        {
            if (!File.Exists(path))
                return;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                int length = (int)Math.Min(file.Length, MaximumFileBytes);
                var bytes = new byte[length];
                int read = 0;
                while (read < length)
                {
                    int count = file.Read(bytes, read, length - read);
                    if (count == 0)
                        break;
                    read += count;
                }
                using (var lines = new StringReader(Encoding.UTF8.GetString(bytes, 0, read)))
                {
                    string line;
                    while ((line = lines.ReadLine()) != null)
                    {
                        string[] fields = line.Split('|');
                        DateTime time;
                        Guid id;
                        LogEvent state;
                        if (fields.Length != 3 || !Guid.TryParseExact(fields[1], "D", out id) || id == Guid.Empty ||
                            !DateTime.TryParseExact(fields[0], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time) ||
                            !Enum.TryParse(fields[2], out state) || !Enum.IsDefined(typeof(LogEvent), state))
                            continue;
                        tasks[id] = Tuple.Create(time, state);
                    }
                }
            }
        }

        private static string TaskStatus(LogEvent state)
        {
            switch (state)
            {
                case LogEvent.Started: return "Started · result not recorded";
                case LogEvent.ApprovalRequested: return "Approval requested";
                case LogEvent.TimedOut: return "Timed out";
                default: return state.ToString();
            }
        }

        private void RotateIfNeeded(int recordBytes)
        {
            FileInfo current = new FileInfo(currentPath);
            if (!current.Exists || current.Length <= MaximumFileBytes - recordBytes)
            {
                return;
            }

            if (current.Length > MaximumFileBytes)
            {
                File.Delete(currentPath);
            }
            else if (File.Exists(previousPath))
            {
                File.Replace(currentPath, previousPath, null);
            }
            else
            {
                File.Move(currentPath, previousPath);
            }
        }
    }
}
