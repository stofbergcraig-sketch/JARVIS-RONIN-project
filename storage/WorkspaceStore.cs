using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed class WorkspaceSlot
    {
        internal string Alias;
        internal int Monitor;
        internal Rectangle Relative;
        internal bool Maximised;
        internal const int Scale = 10000;

        internal static string Name(string value)
        {
            var name = Regex.Replace((value ?? "").Trim().ToLowerInvariant(), @"\s+", " ");
            return LocalTools.ValidAlias(name) ? name : null;
        }

        internal static int ScreenNumber(string device)
        {
            var match = Regex.Match(device, @"(?i)DISPLAY([1-9][0-9]?)\z");
            return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }

        internal static bool Allowed(int monitor, bool all)
        {
            return monitor >= 1 && monitor <= 99 && (all || monitor == 1);
        }

        internal static WorkspaceSlot Capture(string alias, int monitor, Rectangle area, Rectangle rect, bool max)
        {
            var clipped = Rectangle.Intersect(area, rect);
            if (clipped.Width < 80 || clipped.Height < 60 || !Allowed(monitor, true)) return null;
            return new WorkspaceSlot {
                Alias = alias, Monitor = monitor, Maximised = max,
                Relative = Rectangle.FromLTRB(
                    (clipped.Left - area.Left) * Scale / area.Width, (clipped.Top - area.Top) * Scale / area.Height,
                    (clipped.Right - area.Left) * Scale / area.Width, (clipped.Bottom - area.Top) * Scale / area.Height)
            };
        }

        internal Rectangle Target(Rectangle area)
        {
            return Rectangle.FromLTRB(
                area.X + (int)Math.Round(Relative.Left * (double)area.Width / Scale),
                area.Y + (int)Math.Round(Relative.Top * (double)area.Height / Scale),
                area.X + (int)Math.Round(Relative.Right * (double)area.Width / Scale),
                area.Y + (int)Math.Round(Relative.Bottom * (double)area.Height / Scale));
        }

        // Build a preview on each original display without mutating the captured positions.
        internal static List<WorkspaceSlot> Tile(IEnumerable<WorkspaceSlot> selected)
        {
            var tiles = new List<WorkspaceSlot>();
            foreach (var group in selected.GroupBy(s => s.Monitor))
            {
                var items = group.ToList();
                int rows = items.Count <= 2 ? 1 : items.Count <= 6 ? 2 : 3;
                int next = 0;
                for (int row = 0; row < rows; row++)
                {
                    int columns = (items.Count - next + rows - row - 1) / (rows - row);
                    for (int col = 0; col < columns; col++)
                    {
                        tiles.Add(new WorkspaceSlot {
                            Alias = items[next++].Alias, Monitor = group.Key,
                            Relative = Rectangle.FromLTRB(col * Scale / columns, row * Scale / rows,
                                (col+1) * Scale / columns, (row+1) * Scale / rows)
                        });
                    }
                }
            }
            return tiles;
        }

        internal string Encode()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}", Alias, Monitor,
                Relative.X, Relative.Y, Relative.Width, Relative.Height, Maximised ? 1 : 0);
        }

        internal static List<WorkspaceSlot> Decode(string data)
        {
            var result = new List<WorkspaceSlot>();
            foreach (string row in data.Split('\n'))
            {
                string[] fields = row.Split('|');
                int[] n = new int[6];
                if (result.Count >= 8 || fields.Length != 7 || !LocalTools.ValidAlias(fields[0]) ||
                    result.Any(other => other.Alias == fields[0])) throw new InvalidDataException();
                for (int i = 0; i < n.Length; ++i)
                    if (!int.TryParse(fields[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]) ||
                        n[i] > Scale) throw new InvalidDataException();
                if (!Allowed(n[0], true) || n[3] < 1 || n[4] < 1 || n[1] + n[3] > Scale ||
                    n[2] + n[4] > Scale || n[5] > 1) throw new InvalidDataException();
                result.Add(new WorkspaceSlot { Alias = fields[0], Monitor = n[0],
                    Relative = new Rectangle(n[1], n[2], n[3], n[4]), Maximised = n[5] == 1 });
            }
            return result;
        }
    }

    internal sealed partial class SettingsStore
    {
        private void EnsureWorkspaces()
        {
            lock (gate) Execute("CREATE TABLE IF NOT EXISTS workspace_layouts (name TEXT PRIMARY KEY, payload TEXT NOT NULL)");
        }

        internal IList<string> WorkspaceNames()
        {
            EnsureWorkspaces();
            return Query("SELECT name FROM workspace_layouts ORDER BY name LIMIT 20", null, s => ReadText(s, 0));
        }

        internal List<WorkspaceSlot> GetWorkspace(string name)
        {
            EnsureWorkspaces();
            var rows = Query("SELECT payload FROM workspace_layouts WHERE name=?1", s => BindText(s,1,name),
                s => WorkspaceSlot.Decode(UnprotectConversation(ReadText(s,0),8192,2048)));
            return rows.FirstOrDefault();
        }

        internal bool SaveWorkspace(string name, IList<WorkspaceSlot> slots)
        {
            if (string.IsNullOrEmpty(name) || WorkspaceSlot.Name(name) != name || slots.Count < 1 || slots.Count > 8) return false;
            var payload = string.Join("\n", slots.Select(slot => slot.Encode()));
            WorkspaceSlot.Decode(payload);
            EnsureWorkspaces();
            return Update("INSERT OR REPLACE INTO workspace_layouts(name,payload) SELECT ?1,?2 WHERE " +
                "EXISTS(SELECT 1 FROM workspace_layouts WHERE name=?1) OR (SELECT COUNT(*) FROM workspace_layouts)<20",
                s => { BindText(s,1,name); BindText(s,2,ProtectConversation(payload)); });
        }

        internal bool DeleteWorkspace(string name)
        {
            EnsureWorkspaces();
            return Update("DELETE FROM workspace_layouts WHERE name=?1", s => BindText(s,1,name));
        }
    }
}
