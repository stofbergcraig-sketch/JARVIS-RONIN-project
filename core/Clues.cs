using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    internal sealed partial class ConversationEngine
    {
        private readonly IConversationProvider hintOverride;
        private readonly GemmaConversationProvider privateFallback = new GemmaConversationProvider(automatic:true);
        private IConversationProvider hintModel
        {
            get { lock(gate) return hintOverride ?? (provider as GemmaConversationProvider) ?? privateFallback; }
        }
        private string puzzle, hint;
        private DateTime waitingForPuzzleUntil;
        internal bool WaitingForPuzzle { get { lock (gate) return utcNow() < waitingForPuzzleUntil; } }
        private static readonly Regex StartClue = new Regex(@"^(?:give me a (?:clue|hint)|clue mode)(?=$|[\s:,.!?])(?:\s+(?:for|about|on))?[:,.?!\s]*(.*)$", RegexOptions.IgnoreCase);

        private async Task<TurnResult> TryClueAsync(CommandRequest request, Action<string> stream, CancellationToken token)
        {
            string text = IntentRouter.CommandText(request.Text);
            string phrase = text.ToLowerInvariant().TrimEnd('.', '?', '!');
            var start = StartClue.Match(text);
            bool reveal = phrase == "reveal the answer" || phrase == "give me the answer";
            string subject, previous;
            lock (gate)
            {
                if (phrase == "end clue mode" || phrase == "cancel clue mode")
                {
                    puzzle = hint = null;
                    waitingForPuzzleUntil = DateTime.MinValue;
                    return Answer(request, "Clue mode ended.", false);
                }
                if (start.Success)
                {
                    hint = null;
                    puzzle = start.Groups[1].Value.Trim();
                    if (puzzle.Length == 0)
                    {
                        waitingForPuzzleUntil = utcNow().AddMinutes(2);
                        return Answer(request, "What puzzle would you like a clue for?", false);
                    }
                }
                else if (utcNow() < waitingForPuzzleUntil) puzzle = request.Text;
                else if (phrase != "another clue" && phrase != "another hint" && phrase != "next clue" && !reveal) return null;
                if (string.IsNullOrEmpty(puzzle)) return reveal ? null : Answer(request, "Say “Give me a clue” and tell me the puzzle.", false);
                waitingForPuzzleUntil = DateTime.MinValue;
                subject = puzzle;
                previous = hint;
            }
            var messages = new List<ConversationMessage> { new ConversationMessage("user", "Help me solve this puzzle: " + subject) };
            if (!string.IsNullOrWhiteSpace(previous)) messages.Add(new ConversationMessage("assistant", previous));
            messages.Add(new ConversationMessage("user", reveal ? "Now reveal the answer and give a brief explanation." :
                "Give just one short, useful hint. Leave the solution for me to work out. If you already gave a hint, give a different, more specific one."));
            try
            {
                var response = await hintModel.CompleteAsync(messages, stream, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (response == null || string.IsNullOrWhiteSpace(response.Text))
                    return new TurnResult(request.Id, TurnState.Unavailable, "Gemma returned an empty answer. Say “another clue” to retry.");
                string answer = Limit(response.Text);
                lock (gate) if (puzzle == subject) { hint = answer; if (reveal) puzzle = hint = null; }
                return Answer(request, response.Text, false);
            }
            catch (ProviderException error) { return new TurnResult(request.Id, TurnState.Unavailable, error.Message); }
        }
    }
}
