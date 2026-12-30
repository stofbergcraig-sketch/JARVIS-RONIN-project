using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Hermes.Platform;

namespace Hermes.Storage
{
    internal sealed class LocalBriefSource
    {
        public string Source { get; set; }
        public string CheckedDay { get; set; }
        public string Digest { get; set; }
        public string Summary { get; set; }
        public bool Notice { get; set; }
        public bool Missing { get; set; }
        public bool Paused { get; set; }
        internal static string Day(DateTime when) { return when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        internal static string Read(string file, bool mail)
        {
            string ignored;
            return Read(file,mail,out ignored);
        }

        internal void Refresh(bool mail, DateTime now)
        {
            if (Paused) return;
            string digest;
            string report = Read(Source,mail,out digest);
            Observe(report, now, digest);
        }

        private static string Read(string file, bool mail, out string digest)
        {
            // A pipe is illegal in Windows file names. A single path retains the legacy record format.
            string[] files = (file ?? "").Split('|');
            if (files.Length > (mail ? 1 : 2) || files.Any(String.IsNullOrWhiteSpace))
                throw new InvalidDataException("Choose one mail export or up to two work exports.");
            return DigestRows(files.SelectMany(path => ReadRows(path, mail)), mail, out digest);
        }

        private static IEnumerable<string[]> ReadRows(string file, bool mail)
        {
            bool csv = String.Equals(Path.GetExtension(file), ".csv", StringComparison.OrdinalIgnoreCase);
            if (!csv && !String.Equals(Path.GetExtension(file), ".tsv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a local CSV or TSV export.");
            using (var pin = new LocalPaths(file,false))
            using (var input = File.Open(pin.Pathname,FileMode.Open,FileAccess.Read,FileShare.Read))
            using (var reader = new StreamReader(input,new UTF8Encoding(false,true)))
            {
                if (input.Length > 512*1024) throw new InvalidDataException("Choose an export under 512 KB.");
                string text = reader.ReadToEnd();
                return csv ? MapCsv(text, mail) : TabRows(text, mail);
            }
        }

        internal static IEnumerable<string[]> CsvRows(string text)
        {
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false, closed = false;
            for (int i = 0; i <= text.Length; ++i)
            {
                char c = i < text.Length ? text[i] : '\n';
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i+1 < text.Length && text[i+1] == '"') { field.Append('"'); ++i; }
                        else { quoted = false; closed = true; }
                    }
                    else if (c != '\r') field.Append(c == '\n' || c == '\t' ? ' ' : c);
                    continue;
                }
                if (c == ',' || c == '\n' || c == '\r')
                {
                    if (row.Count >= 512) throw new InvalidDataException("Too many columns in this export.");
                    row.Add(field.ToString().Trim());
                    field.Clear();
                    closed = false;
                    if (c == ',') continue;
                    if (row.Count > 1 || row[0].Length != 0) yield return row.ToArray();
                    row.Clear();
                    if (c == '\r' && i+1 < text.Length && text[i+1] == '\n') ++i;
                }
                else if (closed || (c == '"' && field.Length > 0)) throw new InvalidDataException("Check the quotation marks in the CSV.");
                else if (c == '"') quoted = true;
                else field.Append(c);
            }
            if (quoted) throw new InvalidDataException("Unclosed quotation mark in the CSV.");
        }

        private static IEnumerable<string[]> MapCsv(string text, bool mail)
        {
            using (var rows = CsvRows(text).GetEnumerator())
            {
                if (!rows.MoveNext()) throw new InvalidDataException("The CSV is empty.");
                var headers = rows.Current.Select(h => h.ToLowerInvariant().Replace(" ", "").Replace("_","")).ToArray();
                // Prefer a stable issue identifier even if the export also includes a Project column.
                Func<string, int> find = names => names.Split('|').Select(name => Array.IndexOf(headers,name))
                    .Where(index => index >= 0).DefaultIfEmpty(-1).First();
                int state = find(mail ? "status|read|unread|isread|isunread" : "status|ticketstatus");
                int title = find(mail ? "subject" : "summary|subject|update");
                int sender = find(mail ? "sender|from|from:(name)|sendername" : "issuekey|ticketid|caseid|project");
                int label = find(mail ? "category|categories|labels" : "customer|organization|organisation|requester|requestername");
                int priority = find("importance|priority|important");
                int type = find("type");
                int message = mail ? find("messageid|message-id|internetmessageid") : -1;
                var unique = new Dictionary<string,string>(StringComparer.Ordinal);
                if (state < 0 || title < 0 || sender < 0 || (!mail && headers[sender] == "project" && type < 0))
                    throw new InvalidDataException(mail ? "Use From, Subject and an explicit Read, Unread or Status column." :
                        "Use Issue key, Summary, Status or Ticket ID, Subject, Status.");
                if (mail && headers.Count(h => new[] { "status","read","unread","isread","isunread" }.Contains(h)) != 1)
                    throw new InvalidDataException("Choose one unambiguous read-status column.");
                foreach (int index in new[] { state,title,sender,label,priority,type,message })
                    if (index >= 0 && Array.LastIndexOf(headers,headers[index]) != index)
                        throw new InvalidDataException("An export column is repeated. Choose one column for each field.");
                while (rows.MoveNext())
                {
                    var fields = rows.Current;
                    if (fields.Length != headers.Length) throw new InvalidDataException("CSV row length does not match the headings.");
                    if (!mail)
                    {
                        string kind = headers[sender] == "issuekey" ? "ticket" : headers[sender] == "project" ? fields[type] : "customer";
                        string name = fields[sender];
                        if (name.Length == 0) throw new InvalidDataException("A work record is missing its identifier.");
                        if (kind == "customer" && label >= 0 && fields[label].Length > 0) name += " · " + fields[label];
                        yield return new[] { kind, name, fields[state], fields[title] };
                        continue;
                    }
                    string flag = fields[state].ToLowerInvariant();
                    if (headers[state] != "status" && (flag == "true" || flag == "false" || flag == "1" || flag == "0" || flag == "yes" || flag == "no"))
                    {
                        bool positive = flag == "true" || flag == "1" || flag == "yes";
                        flag = positive == headers[state].EndsWith("unread", StringComparison.Ordinal) ? "unread" : "read";
                    }
                    if (message >= 0)
                    {
                        string id = fields[message];
                        if (id.Length == 0 || id.Any(Char.IsControl)) throw new InvalidDataException("Message identifiers must be present.");
                        string oldState;
                        if (unique.TryGetValue(id,out oldState) && oldState != flag)
                            throw new InvalidDataException("One message has conflicting read states. Refresh the export.");
                        unique[id] = flag;
                    }
                    if (flag == "read") continue;
                    if (flag != "unread") throw new InvalidDataException("Every mail row needs an explicit read or unread state.");
                    string[] tags = label < 0 ? new string[0] : fields[label].ToLowerInvariant().Split(',', ';', '|').Select(t => t.Trim()).ToArray();
                    string rank = priority < 0 ? "" : fields[priority].ToLowerInvariant();
                    string group = tags.Contains("newsletter") || tags.Contains("newsletters") ? "newsletter" :
                        tags.Contains("important") || rank == "high" || rank == "true" || rank == "important" ? "important" : "other";
                    yield return message < 0 ? new[] { flag, group, fields[sender], fields[title] } :
                        new[] { flag, group, fields[sender], fields[title], fields[message] };
                }
            }
        }

        internal static string Summarise(string text, bool mail)
        {
            string ignored;
            return DigestRows(TabRows(text,mail),mail,out ignored);
        }

        private static IEnumerable<string[]> TabRows(string text, bool mail)
        {
            var lines = text.Replace("\r","").Split(new[] {'\n'},StringSplitOptions.RemoveEmptyEntries);
            string expected = mail ? "status\tcategory\tsender\tsubject" : "type\tproject\tstatus\tupdate";
            if (lines.Length == 0 || !String.Equals(lines[0], expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected column headings · " + expected.Replace("\t"," / "));
            foreach (var line in lines.Skip(1))
            {
                var row = line.Split('\t').Select(s => s.Trim()).ToArray();
                if (row.Length != 4) throw new InvalidDataException("Each TSV row needs four fields.");
                yield return row;
            }
        }

        private static string DigestRows(IEnumerable<string[]> rows, bool mail, out string digest)
        {
            var groups = new Dictionary<string,List<string>>();
            var seen = new Dictionary<string,Tuple<string,string>>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var group in mail ? new[] { "Important", "Unread", "Newsletters" } : new[] { "Tickets", "Customers" })
                groups.Add(group,new List<string>());
            foreach (var fields in rows)
            {
                if (fields.Any(f => f.Length == 0 || f.Any(Char.IsControl)))
                    throw new InvalidDataException("Each row needs four non-empty fields.");
                string type = fields[0].ToLowerInvariant();
                if (mail && type == "read") continue;
                if (mail ? type != "unread" : (type != "ticket" && type != "customer"))
                    throw new InvalidDataException(mail ? "Status must be read or unread." : "Use ticket or customer as the type.");
                var group = mail ? (fields[1].Equals("newsletter",StringComparison.OrdinalIgnoreCase) || fields[1].Equals("newsletters",StringComparison.OrdinalIgnoreCase) ? "Newsletters" :
                    fields[1].Equals("important",StringComparison.OrdinalIgnoreCase) ? "Important" : "Unread") :
                    (type == "ticket" ? "Tickets" : "Customers");
                var entry = (mail ? fields[2] : fields[1] + " · " + fields[2]) + " — " + fields[3];
                string key = fields.Length == 5 ? fields[4] : mail ? fields[2] + "\t" + fields[3] : group + "\t" + entry;
                Tuple<string,string> previous;
                if (seen.TryGetValue(key,out previous))
                {
                    if (previous.Item2 != entry) throw new InvalidDataException("A message has conflicting export details.");
                    if (!mail || group == previous.Item1 || previous.Item1 == "Newsletters" || group == "Unread") continue;
                }
                else order.Add(key);
                seen[key] = Tuple.Create(group,entry);
            }
            foreach (string key in order) groups[seen[key].Item1].Add(seen[key].Item2);
            // Daily changes include material beyond the six-line preview. Export order alone is immaterial.
            digest = Hash(String.Join("\n", order.OrderBy(key => key,StringComparer.Ordinal)
                .Select(key => key + "\t" + seen[key].Item1 + "\t" + seen[key].Item2)));
            return String.Join("\r\n\r\n", groups.Select(group => group.Key + " · " + group.Value.Count +
                "\r\n" + String.Join("\r\n",group.Value.Take(6).Select(entry => entry.Length <= 225 ? entry :
                    entry.Substring(0,Char.IsHighSurrogate(entry[223]) ? 223 : 224) + "…")) +
                (group.Value.Count > 6 ? "\r\nMore in the export." : "")));
        }

        private static string Hash(string text)
        {
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        internal void Observe(string report, DateTime now)
        {
            Observe(report, now, Hash(report ?? "unavailable"));
        }

        private void Observe(string report, DateTime now, string key)
        {
            CheckedDay = Day(now);
            Missing = report == null;
            // Older builds hashed only the visible preview. Upgrade an unchanged preview quietly.
            bool unchangedLegacy = Summary != null && Summary == report && Digest == Hash(Summary);
            if (Digest != null && Digest != key && !unchangedLegacy) Notice = true;
            Digest = key;
            Summary = report;
        }
    }

    internal sealed partial class SettingsStore
    {
        private void CreateBriefSources()
        {
            Execute("CREATE TABLE IF NOT EXISTS brief_sources(id INTEGER PRIMARY KEY CHECK(id IN(1,2)),payload TEXT NOT NULL)");
        }
        internal LocalBriefSource BriefSource(int id)
        {
            return Query("SELECT payload FROM brief_sources WHERE id=?1",stmt => BindInt(stmt,1,id),
                stmt => new JavaScriptSerializer().Deserialize<LocalBriefSource>(UnprotectConversation(ReadText(stmt,0),50000,34000))).SingleOrDefault();
        }
        internal void SaveBriefSource(int id, LocalBriefSource item)
        {
            if (item == null) { Update("DELETE FROM brief_sources WHERE id=?1",stmt=>BindInt(stmt,1,id)); return; }
            // JavaScriptSerializer escapes e.g. '<' to six bytes. Never replace a valid row with one we cannot reload.
            string json = new JavaScriptSerializer().Serialize(item);
            if (ConversationEncoding.GetByteCount(json) > 34000) throw new InvalidDataException("The report is too large to save.");
            var payload = ProtectConversation(json);
            if (payload.Length > 50000) throw new InvalidDataException("The encrypted report is too large to save.");
            if (!Update("INSERT OR REPLACE INTO brief_sources(id,payload) VALUES(?1,?2)", stmt => {
                BindInt(stmt,1,id); BindText(stmt,2,payload);
            })) throw new IOException("Couldn't save source.");
        }
    }
}
