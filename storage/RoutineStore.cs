using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed partial class SettingsStore
    {
        internal bool SaveRoutine(RoutinePlan plan)
        {
            string payload = ProtectConversation(string.Join("\n", plan.Steps.Select(step => step.Command)));
            return Update("INSERT OR REPLACE INTO routines(name,payload) SELECT ?1,?2 WHERE " +
                "EXISTS(SELECT 1 FROM routines WHERE name=?1) OR (SELECT COUNT(*) FROM routines)<?3",
                stmt =>
                {
                    BindText(stmt, 1, plan.Name);
                    BindText(stmt, 2, payload);
                    BindInt(stmt, 3, RoutinePlan.MaximumRoutines);
                });
        }

        internal RoutinePlan LoadRoutine(string name)
        {
            var rows = Query("SELECT payload FROM routines WHERE name=?1", stmt => BindText(stmt, 1, name),
                stmt => UnprotectConversation(ReadText(stmt, 0), 12000, 8192));
            if (rows.Count == 0) return null;
            string error;
            var plan = RoutinePlan.Create(name, rows[0].Split('\n'), out error);
            if (plan == null) throw new InvalidDataException("Saved routine is invalid.");
            return plan;
        }

        internal IList<string> RoutineNames()
        {
            return Query("SELECT name FROM routines ORDER BY name LIMIT 20", null, stmt => ReadText(stmt, 0));
        }

        internal bool DeleteRoutine(string name)
        {
            return Update("DELETE FROM routines WHERE name=?1", stmt => BindText(stmt, 1, name));
        }
    }
}
