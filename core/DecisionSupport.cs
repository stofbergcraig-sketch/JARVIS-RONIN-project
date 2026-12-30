using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    internal sealed partial class ConversationEngine
    {
        private static readonly Regex Compare = new Regex(
            @"\A(?:give me both takes(?: on| about| for)?|(?:give me )?(?:the )?pros and cons(?: of| for)?|compare|should i (?:choose|pick|get))(?=$|[\s:,.?!])[\s:,.?!]*(.*)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex WeighAgain = new Regex(@"\A(?:weigh that again|reconsider)(?: (?:with|for|assuming))?[\s:,.?!]*(.*)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private string lastDecision, lastDecisionAnswer;
        private DateTime decisionFollowUpUntil;

        private async Task<TurnResult> TryDecisionAsync(CommandRequest request, Action<string> stream, CancellationToken token)
        {
            string phrase = IntentRouter.CommandText(request.Text).TrimEnd('?', '.', '!');
            var start = Compare.Match(phrase);
            var weigh = WeighAgain.Match(phrase);
            string topic, priorAnswer = null, priorities = null;
            lock (gate)
            {
                if (phrase.Equals("end comparison", StringComparison.OrdinalIgnoreCase))
                {
                    ClearDecision();
                    return Answer(request, "Comparison closed.", false);
                }
                if (start.Success)
                {
                    topic = start.Groups[1].Value.Trim();
                    if (topic.Length == 0)
                        topic = recent.Where(message => message.Role == "user").Select(message => message.Text).LastOrDefault();
                    if (string.IsNullOrWhiteSpace(topic))
                    {
                        decisionFollowUpUntil = utcNow().AddMinutes(2);
                        return Answer(request, "What are the two choices? Tell me what matters most to you.", false);
                    }
                }
                else if (weigh.Success && lastDecision != null)
                {
                    topic = lastDecision;
                    priorities = weigh.Groups[1].Value.Trim();
                    priorAnswer = lastDecisionAnswer;
                }
                else if (utcNow() < decisionFollowUpUntil)
                    topic = phrase;
                else
                    return null;
                decisionFollowUpUntil = DateTime.MinValue;
            }

            var context = new List<ConversationMessage> {
                new ConversationMessage("user", "Help me decide about this: " + topic)
            };
            if (priorAnswer != null) context.Add(new ConversationMessage("assistant", priorAnswer));
            context.Add(new ConversationMessage("user",
                "Give me both takes. Write a short paragraph per option with its strongest pro and its biggest con. " +
                "Then begin a final paragraph with 'My pick' and explain the deciding trade-off. Aim for 80 words total. " +
                "If the user gave a single proposal, give the case for and against it. Use only known facts, say when an assumption matters, and avoid made-up prices or measurements. " +
                (string.IsNullOrWhiteSpace(priorities) ? "Base the pick on the user's stated priorities if any." : "The user's updated priority is: " + priorities)));
            try
            {
                var result = await PersonalReply(hintModel, context, stream, token, topic + " " + priorities).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (result == null || string.IsNullOrWhiteSpace(result.Text))
                    return new TurnResult(request.Id, TurnState.Unavailable, "The local model returned an empty comparison.");
                lock (gate)
                {
                    lastDecision = topic;
                    lastDecisionAnswer = Limit(result.Text);
                }
                return new TurnResult(request.Id, TurnState.Complete, result.Text, providerDetails: result);
            }
            catch (ProviderException error) { return new TurnResult(request.Id, TurnState.Unavailable, error.Message); }
        }

        private void ClearDecision()
        {
            lastDecision = lastDecisionAnswer = null;
            decisionFollowUpUntil = DateTime.MinValue;
        }
    }
}
