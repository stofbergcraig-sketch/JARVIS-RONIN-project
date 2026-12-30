using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Hermes.Core
{
    // Local rolling timeline. Callers can supply only fixed event codes and ephemeral IDs.
    internal enum Stage { Wake, LastSpeech, Endpoint, Transcript, Dispatch, ToolStart, ToolEnd, ModelChunk, CueReady, CuePlaying, AudioReady, Playing, Interrupted }
    internal static class InteractionTiming
    {
        private static readonly Queue<Tuple<long, Stage, Guid>> marks = new Queue<Tuple<long, Stage, Guid>>();
        internal static void Mark(Stage stage, Guid id = default(Guid), long ticks = 0)
        {
            lock (marks)
            {
                if (marks.Count >= 32) marks.Dequeue();
                marks.Enqueue(Tuple.Create(ticks == 0 ? Stopwatch.GetTimestamp() : ticks, stage, id));
            }
        }

        // A voice utterance gets an ID before it has any text. Once the desktop has
        // issued its request, join only that utterance to its actual command ID.
        internal static void Bind(Guid capture, Guid command)
        {
            if (capture == Guid.Empty || command == Guid.Empty || command == capture) return;
            lock (marks)
            {
                int count = marks.Count;
                for (int i = 0; i < count; i++)
                {
                    var mark = marks.Dequeue();
                    marks.Enqueue(mark.Item3 == capture ? Tuple.Create(mark.Item1, mark.Item2, command) : mark);
                }
            }
        }

        // Only compare milestones from one utterance. A wake acknowledgement,
        // typed reply or incomplete turn cannot stand in for substantive playback.
        internal static string LatestSpeech()
        {
            lock (marks)
            {
                var start = marks.LastOrDefault(m => m.Item2 == Stage.LastSpeech && m.Item3 != Guid.Empty);
                if (start == null) return "No recent voice timing.";
                var turn = marks.Where(m => m.Item3 == start.Item3 && m.Item1 >= start.Item1).OrderBy(m => m.Item1).ToArray();
                var parts = new List<string>();
                var labels = new[] { "end detected", "transcript", "dispatch", "first model text", "audio ready", "player started", "interrupted" };
                var stages = new[] { Stage.Endpoint, Stage.Transcript, Stage.Dispatch, Stage.ModelChunk, Stage.AudioReady, Stage.Playing, Stage.Interrupted };
                for (int index = 0; index < stages.Length; index++)
                {
                    var mark = turn.FirstOrDefault(m => m.Item2 == stages[index]);
                    if (mark != null) parts.Add(labels[index] + " +" + (mark.Item1 - start.Item1) * 1000 / Stopwatch.Frequency + " ms");
                }
                return parts.Count == 0 ? "Voice timing incomplete." : "From last speech frame · " + string.Join(", ", parts);
            }
        }

        internal static string Summary()
        {
            lock (marks)
            {
                if (marks.Count == 0) return "No timing events yet.";
                var tail = marks.OrderBy(x => x.Item1).Skip(Math.Max(0, marks.Count - 12)).ToArray();
                var group = new List<Guid>();
                return "Recent events (ms from first shown): " + string.Join(", ", tail.Select(m =>
                {
                    if (!group.Contains(m.Item3)) group.Add(m.Item3);
                    string suffix = m.Item3 == Guid.Empty ? "" : "#" + (group.IndexOf(m.Item3) + 1);
                    return m.Item2.ToString() + suffix + " +" + (m.Item1 - tail[0].Item1) * 1000 / Stopwatch.Frequency;
                }));
            }
        }
    }
}
