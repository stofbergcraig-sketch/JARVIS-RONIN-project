using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Storage;

namespace Hermes.Core
{
    internal sealed partial class ConversationEngine
    {
        private readonly object gate = new object();
        private readonly SettingsStore store;
        private readonly Queue<ConversationMessage> recent = new Queue<ConversationMessage>();
        // Separate from the model prompt. Arithmetic, dates and revision can
        // be recalled here without exposing those exchanges to a provider.
        private readonly Queue<ConversationMessage> localRecall = new Queue<ConversationMessage>();
        private readonly Func<DateTime> utcNow;
        private IConversationProvider provider;
        private bool allowSavedContext;
        internal volatile bool CommandsOnly;
        internal string ProjectDirectory;
        private decimal? lastNumber;
        private Quantity lastQuantity;
        private string pendingForceValue;
        private DateTime pendingForceExpiry;
        private DateTime quantityExpiry;
        private int lastJoke = -1;
        private DateTime jokeExpiry;
        private DateTime copyAdviceUntil;
        private const string ProtectCopy = "Keep the original, sir. Use Save As and reopen the new copy before editing it.";
        private const string DefendCopy = "It might save a minute, sir. It could also cost you the whole project. I’d keep the original.";
        private static readonly string[] Jokes = {
            EverydayAnswers.Find("Tell me a joke"), EverydayAnswers.Find("Tell me another joke"),
            EverydayAnswers.Find("Tell me a programming joke"), EverydayAnswers.Find("Tell me a science joke"),
            EverydayAnswers.Find("Tell me a dad joke"), EverydayAnswers.Find("Tell me a short joke")
        };
        private const string ChinaFacts = "China uses one official time zone, Sir. The Yangtze is Asia’s longest river. And the Great Wall is a network of fortifications built over centuries.";
        internal readonly ImageConversation Images = new ImageConversation();

        internal ConversationEngine(SettingsStore store, Func<DateTime> utcNow, IConversationProvider hintModel = null)
        {
            this.store = store;
            this.utcNow = utcNow;
            hintOverride = hintModel;
        }

        internal void Configure(IConversationProvider selected, bool includeSavedHistory)
        {
            lock (gate)
            {
                if (!ReferenceEquals(provider, selected) || allowSavedContext != includeSavedHistory)
                {
                    recent.Clear();
                    localRecall.Clear();
                }
                provider = selected;
                Images.ConfigureLocalVision(selected as GemmaConversationProvider);
                allowSavedContext = includeSavedHistory;
            }
        }

        internal void ClearContext(bool keepAttachments = false)
        {
            if (!keepAttachments) Images.Clear();
            lock (gate)
            {
                recent.Clear();
                localRecall.Clear();
                projectFacts.Clear();
                milestones.Clear();
                lastNumber = null;
                lastQuantity = null;
                pendingForceValue = null;
                lastJoke = -1;
                copyAdviceUntil = recentPauseUntil = DateTime.MinValue;
                debriefs.Clear();
                ClearDecision();
                puzzle = null;
                hint = null;
                waitingForPuzzleUntil = DateTime.MinValue;
            }
        }

        private Task<ProviderReply> PersonalReply(IConversationProvider selected, IList<ConversationMessage> messages,
            Action<string> stream, CancellationToken token, string decision = null)
        {
            token.ThrowIfCancellationRequested();
            var local = selected as GemmaConversationProvider;
            if (local == null || store == null) return selected.CompleteAsync(messages, stream, token);
            string notes;
            try { notes = store.ReadChatMemory(); }
            catch (System.IO.IOException) { notes = ""; }
            catch (System.IO.InvalidDataException) { notes = ""; }
            return local.CompletePersonalAsync(messages, notes, decision, stream, token, Dialogue(),
                ProjectContext.ForChat(ProjectDirectory,messages[messages.Count-1].Text));
        }

        internal async Task<TurnResult> ReplyAsync(CommandRequest request, Action<string> stream, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string topic;
            if (DialogueGuidance.CouncilTopic(request.Text,out topic))
                return await CouncilAsync(request,topic,stream,token).ConfigureAwait(false);
            var clue = await TryClueAsync(request, stream, token).ConfigureAwait(false);
            if (clue != null) return clue;
            decimal? previous;
            lock (gate)
                previous = utcNow() < quantityExpiry ? lastNumber : null;

            bool oneLine;
            string query=WithoutFormat(IntentRouter.CommandText(request.Text), out oneLine);
            if (Regex.IsMatch(query,@"\A(?:which model did you use|what model did you use|why that model|last route|show (?:my |the )?last route)[?!.]*\z",RegexOptions.IgnoreCase))
                return Answer(request,LocalRouting.History().FirstOrDefault() ?? "No recent route in this session.",false);
            var simple = OfflineReply(request, previous, query);
            if (simple != null)
            {
                LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Answered on this PC without a model."));
                if (simple.State == TurnState.Complete && !simple.ProviderContext && !simple.CompletedAction.HasValue &&
                    !simple.Message.StartsWith("From your saved conversations:",StringComparison.Ordinal) &&
                    (!simple.MemoryEligible || simple.Message == ChinaFacts) && simple.Message.IndexOf(", sir",StringComparison.OrdinalIgnoreCase)>=0)
                    simple=Answer(request,Dialogue().AddressReply(simple.Message),simple.MemoryEligible);
                if (oneLine && simple.Message.IndexOfAny(new[]{'\r','\n'})>=0 && simple.State==TurnState.Complete &&
                    simple.Quantity==null && !simple.Number.HasValue && !simple.ProviderContext)
                    return Answer(request,FormatLine(simple.Message),simple.MemoryEligible);
                return simple;
            }
            var decision = await TryDecisionAsync(request, stream, token).ConfigureAwait(false);
            if (decision != null) return decision;

            var image = await Images.ReplyAsync(request, stream, token).ConfigureAwait(false);
            if (image != null) return image;
            if (CommandsOnly)
                return new TurnResult(request.Id,TurnState.Unsupported,
                    "Local commands only is on. Choose Automatic under Voice settings, Listening to resume general chat.");

            IConversationProvider selected;
            bool includeSaved;
            List<ConversationMessage> ephemeral;
            lock (gate)
            {
                selected = provider;
                includeSaved = allowSavedContext;
                ephemeral = selected == null ? null : recent.ToList();
            }

            if (selected == null)
                return new TurnResult(request.Id, TurnState.Unsupported,
                    RoninIdentity.Offline,
                    offerHandoff: true);

            var context = new List<ConversationMessage>();
            if (includeSaved && store != null)
            {
                foreach (var exchange in store.ListConversationExchanges(2))
                {
                    context.Add(new ConversationMessage("user", Limit(exchange.UserText)));
                    context.Add(new ConversationMessage("assistant", Limit(exchange.AssistantText)));
                }
            }
            context.AddRange(ephemeral);
            // Preserve the most recent complete pairs. A saved exchange and a
            // full session must still fit BuildMessages' 11 items / 4k chars.
            int used = request.Text.Length + context.Sum(m => m.Text.Length);
            while (context.Count >= 2 && (context.Count > 10 || used > 4000))
            {
                used -= context[0].Text.Length + context[1].Text.Length;
                context.RemoveRange(0, 2);
            }
            context.Add(new ConversationMessage("user", request.Text));

            try
            {
                var title=Dialogue();
                bool finalOnly=oneLine || (title.Address!="Sir" && request.Text.IndexOf('"')<0);
                var response = await PersonalReply(selected, context, finalOnly ? null : stream, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (response == null || string.IsNullOrWhiteSpace(response.Text))
                    return new TurnResult(request.Id, TurnState.Unavailable, "The provider returned no answer. Local commands are available.");
                var reply = response.Text.Length > 3000 ? response.Text.Substring(0, 3000) : response.Text;
                if (oneLine) reply=FormatLine(reply);
                if (finalOnly)
                {
                    if (title.Address!="Sir" && reply.IndexOfAny(new[]{'"','“','”','`'})<0)
                        reply=title.AddressReply(reply);
                    if (stream != null) stream(reply);
                }
                return new TurnResult(request.Id, TurnState.Complete, reply, memoryEligible: true, providerContext: true,
                    providerDetails: response);
            }
            catch (ProviderException error)
            {
                return new TurnResult(request.Id, TurnState.Unavailable, error.Message, offerHandoff: !(selected is GemmaConversationProvider));
            }
        }

        internal void Accept(CommandRequest request, TurnResult result)
        {
            lock (gate)
            {
                if (!string.IsNullOrEmpty(ProjectDirectory)) ProjectActivity(request,result);
                if (result.State != TurnState.Complete || !IntentRouter.IsStandaloneAddress(request.Text))
                {
                    // Keep only an expiry, never a path or any of the user's file details.
                    if (result.State == TurnState.Complete && result.ProviderDetails == null &&
                        result.Message.StartsWith("Keep the original", StringComparison.Ordinal) &&
                        DialogueGuidance.SoleOriginal(request.Text) && !result.CompletedAction.HasValue)
                        copyAdviceUntil = utcNow().AddMinutes(2);
                    else if (!DialogueGuidance.PressingForAgreement(request.Text) || result.State != TurnState.Complete)
                        copyAdviceUntil = DateTime.MinValue;
                    lastNumber = result.Number;
                    lastQuantity = result.Quantity;
                    pendingForceValue = result.PendingForceValue;
                    if (pendingForceValue != null) pendingForceExpiry = utcNow().AddSeconds(45);
                    if (lastNumber.HasValue || lastQuantity != null) quantityExpiry = utcNow().AddMinutes(2);
                    lastJoke = result.State == TurnState.Complete && result.ProviderDetails == null ?
                        Array.IndexOf(Jokes, result.Message) : -1;
                    if (lastJoke >= 0) jokeExpiry = utcNow().AddMinutes(2);
                }
                if (result.State==TurnState.Complete && !result.CompletedAction.HasValue && !result.ProviderContext &&
                    request.Text.Length<=500 && NeedsPause(IntentRouter.CommandText(request.Text).TrimEnd('.', '!', '?').ToLowerInvariant().Replace('’','\'')))
                    UsedPause();
                if (result.State != TurnState.Complete || result.VisualContext)
                    return;
                bool local=provider==null || provider is GemmaConversationProvider;
                if (!result.ProviderContext)
                {
                    if(!local)return;
                    if(result.CompletedAction==Capability.Clock || (!result.CompletedAction.HasValue &&
                        (result.Number.HasValue || result.Quantity!=null || LocalFactTurn(request.Text,result.Message))))
                    {
                        RecordLocal(request.Text,result.Message,null);
                        return;
                    }
                    // The offline catalogue can answer the first question of a
                    // conversation, e.g. "What's the capital of Thailand?".
                    // Keep only exact known answers in local context. Never
                    // forward arbitrary Windows, calendar or attachment data.
                    if (result.CompletedAction.HasValue ||
                        (result.Message != ChinaFacts && result.Message != EverydayAnswers.Find(request.Text)
                            && result.Message != OfflineKnowledge.ConversationReply(request.Text))) return;
                }
                if(local)RecordLocal(request.Text,result.Message,result.ProviderDetails);
                recent.Enqueue(new ConversationMessage("user", Limit(request.Text)));
                recent.Enqueue(new ConversationMessage("assistant", Limit(result.Message),
                    result.ProviderDetails == null ? null : result.ProviderDetails.LedgerScope));
                // Local conversation gets five exchanges. The three-turn
                // ceiling remains unchanged for any external provider.
                while (recent.Count > (provider==null || provider is GemmaConversationProvider ? 10 : 6))
                    recent.Dequeue();
            }
        }

        private bool LocalFactTurn(string text,string answer)
        {
            if(text.Length>160)return false;
            string key=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.', '?', '!').ToLowerInvariant().Replace('’','\''));
            return OfflineKnowledge.ClockDate(key) || OfflineKnowledge.FollowUp(key,localRecall)==answer;
        }

        private void RecordLocal(string question,string answer,ProviderReply details)
        {
            localRecall.Enqueue(new ConversationMessage("user",Limit(question)));
            localRecall.Enqueue(new ConversationMessage("assistant",Limit(answer),details==null?null:details.LedgerScope));
            while(localRecall.Count>10)localRecall.Dequeue();
        }

        internal void NoteRevision(string prompt,string reply)
        {
            lock(gate)
                if((provider==null || provider is GemmaConversationProvider) && !String.IsNullOrEmpty(reply))
                    RecordLocal(prompt,reply,null);
        }

        internal bool CanAskLocalModel
        {
            get { lock(gate)return !CommandsOnly && provider is GemmaConversationProvider; }
        }

        private static string Limit(string value)
        {
            return value.Length <= 340 ? value : value.Substring(0, 340);
        }

        private TurnResult OfflineReply(CommandRequest request, decimal? previous, string query)
        {
            string text = query.TrimEnd('?', '!', '.');
            string phrase = IntentRouter.WithoutClosingPlease(text.ToLowerInvariant());
            var recentAnswer=RecentQuestion(phrase);
            if(recentAnswer!=null)return Answer(request,recentAnswer,false);
            if (DreamIntent.AsksAbout(request.Text))
                return Answer(request, "Dream Mode turns screen 1 into an animated clock. Say “Enter dream mode” with " + RoninIdentity.Spoken + " on that screen. Keep moving the mouse for over two seconds, click or press Esc to return. You can change the style in Settings under Dream & startup.", false);
            // No mailbox connector is registered. Keep direct account requests out of chat.
            if (Regex.IsMatch(phrase, @"\A(?:check|read|show|list|search|summari[sz]e|send|reply to|forward|delete) (?:me )?(?:my |the |a |an )?(?:unread |latest |new )?(?:gmail|inbox|e-?mails?)(?: |$)"))
                return new TurnResult(request.Id, TurnState.Unsupported,
                    RoninIdentity.Spoken + " isn't connected to your mailbox. Paste the text here if you'd like help with it.");
            if (Regex.IsMatch(phrase, @"\A(?:(?:name|list|give me|tell me|share)(?: some)? )?(?:3|three) (?:(?:interesting|fun|quick) )?facts (?:about|on) china\z"))
                return Answer(request, ChinaFacts, true);
            if (DialogueGuidance.SoleOriginal(text)) return Answer(request, ProtectCopy, false);
            var steady=SteadyReply(phrase);
            if (steady!=null) return Answer(request, steady, false);
            if (!query.Contains("?"))
            {
                var debrief=RelevantDebrief(phrase);
                if (debrief!=null) return Answer(request, debrief, false);
            }
            switch (phrase)
            {
                case "where are you based": case "where do you run": case "where are you running": case "where do you live":
                    return Answer(request, RoninIdentity.Home, false);
                case "what are you doing": case "what are you doing right now": case "what are you doing while idle": case "what are you doing whilst idle":
                    return Answer(request, RoninIdentity.Idle, false);
                case "what does your name stand for": case "what’s your acronym": case "what's your acronym": case "what does " + RoninIdentity.Key + " stand for":
                case "what does r.o.n.i.n stand for": case "what does r.o.n.i.n. stand for":
                    return Answer(request, RoninIdentity.Acronym + ".", false);
                case "who are you": case "introduce yourself": case "tell me who you are":
                    return Answer(request, RoninIdentity.Introduction, false);
                case "are you an ai": case "are you real":
                    return Answer(request, "I’m an AI, Sir. The voice is synthetic. The assistance is real.", false);
                case "do you always agree with me": case "will you always agree with me":
                    return Answer(request, "No, sir. If I see a better course, I’ll explain why. The decision remains yours.", false);
                case "how do i open a website": case "open websites": case "open a website": case "how do i open a website in brave":
                    return Answer(request, "Name the site, sir. Try “Open YouTube in Brave”, or copy a link and say “Open this website”.", false);
                case "let's talk": case "let’s talk": case "let us talk":
                    return Answer(request, "Of course, sir. What’s on your mind?", false);
                case "never mind then": case "nevermind": case "nevermind then": case "leave it then":
                    return Answer(request, "Understood, sir.", false);
                case "that's all": case "that’s all": case "that is all":
                    ClearContext(keepAttachments: true);
                    return Answer(request, "Very good, sir.", false);
                case "what is your name": case "what's your name": case "what’s your name":
                    return Answer(request, RoninIdentity.Introduction, false);
                case "how are you": case "how are you " + RoninIdentity.Key: case "how are you, " + RoninIdentity.Key:
                case "how are you doing": case "how are you doing today": case "how's it going": case "how’s it going": case "how are things":
                    return Answer(request, "Quite well, sir. The machinery is behaving itself.", false);
                case "good morning": case "good evening": case "good afternoon":
                    return Answer(request, "Good" + phrase.Substring(4) + ", sir. What shall we tackle first?", false);
                case "hello": case "hi": case "hello " + RoninIdentity.Key: case "hi " + RoninIdentity.Key:
                    return Answer(request, "Hello, sir. How can I help?", false);
                case "thank you": case "thanks": case "thank you " + RoninIdentity.Key: case "thanks " + RoninIdentity.Key: case "thank you, " + RoninIdentity.Key: case "thanks, " + RoninIdentity.Key:
                    return Answer(request, "You're welcome, sir.", false);
                case RoninIdentity.Key: case RoninIdentity.FullKey:
                    return Answer(request, "Yes, sir?",false);
                case "what can you do": case "what can i say": case "what commands can i use": case "help":
                    return Answer(request, "Try “Take a PC snapshot,” “Turn the volume down,” “Enter dream mode,” “Give me a clue,” or “Recommend rap like Kanye.” You'll find more in Tasks.", false);
                case "what did i ask yesterday": case "what did i ask last time":
                    return Recall(request, text.EndsWith("yesterday", StringComparison.OrdinalIgnoreCase));
            }
            Quantity previousUnit;
            lock (gate)
            {
                previousUnit = utcNow() < quantityExpiry ? lastQuantity : null;
                // A bare yes, a number, or "kilograms" cannot resolve a dimension conflict.
                if (pendingForceValue != null && utcNow() < pendingForceExpiry &&
                    Regex.IsMatch(phrase, @"\A(?:(?:i meant|i mean|yes,?) )?(?:kilo ?newtons?|kn)\z"))
                    text = pendingForceValue + " kN to newtons";
            }
            var conversion = Quantity.Convert(request, text, previousUnit);
            if (conversion != null) return conversion;
            var calculated = Calculator.TryCalculate(request, text, previous, previousUnit);
            if (calculated != null) return calculated;
            var answer = EverydayAnswers.Find(text);
            lock (gate)
            {
                if (lastJoke >= 0 && utcNow() < jokeExpiry &&
                    (answer == Jokes[0] || answer == Jokes[1] || phrase == "another one" ||
                     phrase == "one more" || phrase == "tell me another"))
                    return Answer(request, Jokes[(lastJoke + 1) % Jokes.Length], false);
            }
            if (answer != null) return Answer(request, answer, remember: false);
            answer=OfflineKnowledge.ConversationReply(text);
            if(answer!=null) return Answer(request,answer);
            // "What sort of rap do I like?" is recall, not a request
            // for a generic list of songs containing the word "like".
            if (LedgerContext.AsksPreference(text)) return null;
            var music = MusicPicks.Recommend(text);
            return music == null ? null :
                new TurnResult(request.Id, TurnState.Complete, music, memoryEligible: true, providerContext: true);
        }

        private string RecentQuestion(string phrase)
        {
            if (phrase.Length>115) return null;
            string key=phrase.Replace('’','\'');
            if (OfflineKnowledge.ClockDate(key))
                return utcNow().ToLocalTime().ToString("dddd d MMMM yyyy",CultureInfo.GetCultureInfo("en-GB"))+".";
            var recall=Regex.Match(key,@"\A(?:what did (i|you) (?:ask(?: you| me)?|say|tell (?:you|me))|what was (my|your) (?:question|answer|reply|message)|repeat (my|your) (?:question|answer|reply|message)(?: from)?) (one|two|three|four|five|[1-5]) (?:questions?|messages?|turns?|replies|exchanges?) (?:back|ago)\z");
            lock(gate)
            {
                if(provider!=null && !(provider is GemmaConversationProvider)) return null;
                if(recall.Success)
                {
                    string which=recall.Groups[1].Value+recall.Groups[2].Value+recall.Groups[3].Value;
                    string amount=recall.Groups[4].Value;
                    int count=amount.Length==1?amount[0]-'0':Array.IndexOf(new[]{"","one","two","three","four","five"},amount);
                    var turns=localRecall.ToArray();
                    int start=turns.Length-2*count;
                    if(start<0 || !String.IsNullOrEmpty(turns[start+1].LedgerScope))
                        return "I don’t have that exchange in this chat.";
                    bool mine=which=="you" || which=="your";
                    return (mine?"I said “":"You asked “")+turns[mine?start+1:start].Text+"”";
                }
                return OfflineKnowledge.FollowUp(key,localRecall);
            }
        }

        private TurnResult Recall(CommandRequest request, bool yesterday)
        {
            var items = store == null ? new ConversationExchange[0] : store.ListConversationExchanges(100);
            var date = utcNow().ToLocalTime().Date.AddDays(-1);
            var lines = items.Reverse().Where(item => !yesterday || item.CreatedUtc.ToLocalTime().Date == date)
                .Take(yesterday ? 5 : 1).Select(item => Limit(item.UserText)).ToArray();
            return Answer(request, lines.Length == 0 ? "I have no saved questions for that period." :
                "From your saved conversations:" + Environment.NewLine + string.Join(Environment.NewLine, lines), false);
        }

        private static readonly string[] SpokenNumbers = {
            "zero","one","two","three","four","five","six","seven","eight","nine","ten",
            "eleven","twelve","thirteen","fourteen","fifteen","sixteen","seventeen","eighteen","nineteen","twenty"
        };
        private static readonly Regex SpokenNumber = new Regex(@"\b(" + string.Join("|", SpokenNumbers) + @")\b",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        internal static string NormalizeSpokenNumbers(string text)
        {
            return SpokenNumber.Replace(text, m => Array.IndexOf(SpokenNumbers, m.Value.ToLowerInvariant()).ToString(CultureInfo.InvariantCulture));
        }

        private static TurnResult Answer(CommandRequest request, string message, bool remember = true)
        {
            return new TurnResult(request.Id, TurnState.Complete, message, memoryEligible: remember);
        }
    }
}
