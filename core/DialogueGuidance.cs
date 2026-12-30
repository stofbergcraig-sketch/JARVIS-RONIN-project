using System;
using System.Globalization;
using System.Linq;

using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Storage;

namespace Hermes.Core
{
    internal static class DialogueGuidance
    {
        private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Council = new Regex(@"\A(?:ask (?:the )?council|convene (?:the )?council|council mode|the council(?=[,:]|$))\b[,: .?-]*(.*)\z",Flags);
        private static readonly Regex Trouble = new Regex(@"\b(fail(?:ed|s|ure)?|crash(?:ed|es)?|error|broken|won't work|not working|stressed|angry|urgent|help me fix|overwhelmed|panic|stuck|freez(?:es|ing)|frozen|hangs|unresponsive)\b",Flags);
        private static readonly Regex Expand = new Regex(@"\b(in (?:more )?detail|in depth|tell me more|elaborate|step by step|go deeper|expand on|walk me through|detailed)\b",Flags);
        private static readonly Regex Short = new Regex(@"\b((?:one|a single|1)(?: short)? sentence|briefly|(?:short|quick|brief) (?:answer|reply)|keep (?:it|this) (?:short|brief)|summari[sz]e)\b",Flags);
        private static readonly Regex KeepComplete = new Regex(
            @"\b(?:list|steps?|instructions?|directions?|(?:two|three|four|five|six|seven|eight|nine|ten|\d+) (?:\w+ ){0,2}(?:facts?|reasons?|ways?|items?|ideas?|examples?|options?|points?|songs?|sentences?|lines?|words?|paragraphs?|tips?|things?)|pros and cons|and (?:why|how|what|when|which|explain|give|include)|both|code|script|markdown|json|csv|table|exact(?:ly)?|verbatim|translate|rewrite|quote|poem|joke|riddle|story|danger|risks?|safe(?:ly|ty)?|emergency|hazard|medical|dosage|medicine|delete|overwrite|backups?|only (?:copy|original))\b", Flags);
        // Do not turn a requested list, code sample or safety instruction into a fragment.
        internal static bool OneSentence(string question, DialogueOptions style)
        {
            if (string.IsNullOrWhiteSpace(question) || question.Length>400 ||
                question.IndexOfAny(new[]{'\r','\n','\u0060'})>=0 || KeepComplete.IsMatch(question))
                return false;
            return Short.IsMatch(question) || style!=null && style.Depth==1 && !Expand.IsMatch(question);
        }

        private static readonly Regex SentenceEnd = new Regex(@"[.!?]+[)\]""'”’]*(?=\s+\S)",RegexOptions.CultureInvariant);
        private static readonly Regex Abbreviation = new Regex(
            @"(?:\b(?:dr|mr|mrs|ms|prof|sr|jr|st|vs|no|fig|approx|i\.e|e\.g)|(?:\b[a-z]\.)+[a-z]|\b[a-z]|\A\s*\d{1,2})\.\z",Flags);
        internal static int SentenceLength(string text)
        {
            foreach (Match mark in SentenceEnd.Matches(text))
            {
                int end=mark.Index+mark.Length;
                if (!Abbreviation.IsMatch(text.Substring(0,end))) return end;
            }
            return -1;
        }

        // An answer-format request is about the displayed text. The speech renderer
        // can pronounce a number later without rewriting the requested digits.
        internal static bool DirectAnswer(string question, out string instruction, bool explicitOnly = false)
        {
            instruction = null;
            if (string.IsNullOrWhiteSpace(question) || question.Length>12000) return false;
            // "Lost increments", "packet loss" and a broken program are not
            // reports of a slow PC. Honour an explicit output constraint even
            // with a detailed preference or a diagnostic word in the request.
            const string amount=@"(?:(?:just|only|exactly) )?(?:a )?(?:one|1|single)[ -](?:(?:short|brief|concise) )?";
            const string direction=@"(?:\A|[.?!:;,]\s*|\b(?:in|using|use|write|give(?: me)?|return|to|reply with|answer with)\s+)";
            bool line=Regex.IsMatch(question,direction+amount+@"line\b|\bon\s+"+amount+@"line\b(?=\s*(?:[.?!,:;]|only\b|please\b|$))|\b"+amount+@"line (?:answer|reply|summary|response)\b",Flags);
            bool sentence=Regex.IsMatch(question,direction+amount+@"sentence\b",Flags);
            if (line || sentence)
            {
                instruction = sentence
                    ? "Answer all requested parts in exactly one concise sentence. Aim for fewer than 25 words."
                    : "Give exactly one line of the requested result.";
                if (Regex.IsMatch(question,@"\b(?:one|1|a single) (?:(?:safe|simple|practical|possible|quick|concrete|reversible|low-cost) ){0,2}(?:fix|remedy|solution|workaround|change|suggestion|example|recommendation|approach)\b",Flags))
                    instruction += " Choose exactly one option. Give the cause if asked, then your single recommendation. No alternatives.";
                instruction += " No preface, aside or follow-up question.";
                return true;
            }
            if (question.Length>320 || Trouble.IsMatch(question) || Expand.IsMatch(question)) return false;
            string s = question.Trim().TrimEnd('.', '!', '?');
            if (Regex.IsMatch(s,@"\b(?:digits only|(?:one |a )?number only|only (?:the )?(?:digits|(?:current )?(?:[a-z]+ )?number)|just (?:the )?number)\z",Flags))
                instruction = "Return the number in digits, preserving leading zeroes and any decimal point.";
            else if (Regex.IsMatch(s,@"\b(?:one word|one name|just (?:the |a )?(?:symbol)|just (?:the |a )?(?:name|word|(?:[a-z]+['’]s )?colou?r)|(?:name|word) only)\z",Flags))
                instruction = "Return only the requested word, name or symbol. Preserve its spelling and case.";
            else if (Regex.IsMatch(s,@"\b(?:give|show|return|provide|print)(?: me)? (?:only|just) the (?:result|output)\b|\b(?:result|output) only\z",Flags))
                instruction = "Return only the requested result, with no preface, label or explanation. Preserve the requested layout.";
            else if (!explicitOnly && s.Length<=88 && Regex.IsMatch(s,@"\A(?:name (?:its|the) |which (?:planet|city|country|animal|colour) |what (?:do|does) .+ (?:measure|breathe through|stand for|use to )|what did i call |is (?:it|that) also (?:called|known as) |what colour (?:is|do) )",Flags) &&
                !Regex.IsMatch(s,@"\b(?:and (?:how|why|explain|tell|give|name|list|describe|what|include|show)|why|how|explain|write|story|poem|opinion|recommend)\b",Flags))
                instruction = "Give only the requested fact in one short sentence. Omit background details, speculation and asides.";
            return instruction != null;
        }

        internal static bool CouncilTopic(string question,out string topic)
        {
            Match match = Council.Match(IntentRouter.CommandText(question));
            topic = match.Groups[1].Value.Trim();
            return match.Success;
        }

        // Resolve a shared batch size and two explicitly named unit masses.
        // Decline mixed quantities and other design objectives instead of guessing.
        internal static string BatchMass(string topic)
        {
            var text = Calculator.NormalizeNumberWords(topic.ToLowerInvariant());
            if (!Regex.IsMatch(text,@"\b(?:lighter|lightest|lower mass|weighs less)\b") ||
                Regex.IsMatch(text,@"\b(?:except|excluding|including|additional|extra|not|plus|minus|cost|price|stronger)\b")) return null;
            var batch = Regex.Match(text,@"\b(?:need|make|compare|want|order|of|for)\s+([1-9][0-9]{0,5})\s+(?:[a-z]+ ){0,3}([a-z]+)s\b");
            if (!batch.Success) return null;
            var noun = batch.Groups[2].Value;
            var count = int.Parse(batch.Groups[1].Value,CultureInfo.InvariantCulture);
            var mass = Regex.Matches(text,@"\b(?:one|1|each|a|an) ([a-z]+) " + noun +
                @" (?:weighs|has a mass of|is) ([0-9]{1,7}(?:\.[0-9]{1,4})?)\s*(kg|kilograms?|g|grams?|mg|milligrams?)\b");
            if (mass.Count != 2 || mass[0].Groups[1].Value == mass[1].Groups[1].Value) return null;
            var rest = text;
            foreach (var m in mass.Cast<Match>().Reverse()) rest = rest.Remove(m.Index,m.Length);
            if (Regex.Matches(rest,@"\d+").Count != 1) return null;
            Func<Match,decimal> grams = m => decimal.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture) *
                (m.Groups[3].Value[0] == 'k' ? 1000m : m.Groups[3].Value[0] == 'm' ? .001m : 1m);
            var totals = mass.Cast<Match>().Select(m => count * grams(m)).ToArray();
            if (totals.Any(t => t <= 0)) return null;
            Func<decimal,string> display = n => n.ToString("0.#######",CultureInfo.InvariantCulture) + " g";
            string calculations = String.Join(" and ",mass.Cast<Match>().Select((m,i) => m.Groups[1].Value +
                " " + count + " × " + display(grams(m)) + " = " + display(totals[i])));
            string recommendation = totals[0] == totals[1] ? "Both sets weigh the same." :
                "Choose " + mass[totals[0] < totals[1] ? 0 : 1].Groups[1].Value + " for the lighter set. It saves " +
                display(Math.Abs(totals[0]-totals[1])) + ".";
            return "Engineering. " + calculations + ".\n\nPractical. " + recommendation +
                "\n\nCritical. Check a sample on a scale before ordering. The calculation assumes uniform pieces." +
                "\n\nRecommendation. " + (totals[0] == totals[1] ? "Decide on fit or cost." :
                "Confirm both options meet the same specification before choosing on weight.");
        }

        internal static string CouncilPrompt(string topic)
        {
            var constraints = "Use the exact four headings. Include a real drawback for each option. " +
                "Do not infer a cheaper option or quote a price. Practical must name a specific resource. " +
                "Critical must propose an observable check for a named failure. Make the recommendation conditional.";
            if (Regex.IsMatch(topic,@"\boverwrit(?:e|ing)\b",Flags))
                constraints += " Protect recoverability. Recommend a separate copy first. Overwriting an only original destroys recovery options. " +
                    "Do not propose overwriting. The restore test under Critical must reopen the new copy and compare it against the untouched original. " +
                    "Never assume backups or other disks exist. Stay at the user file level. No low-level disk operations. Do not invent dates or times.";
            if (Regex.IsMatch(topic,@"\boffline\b",Flags) && Regex.IsMatch(topic,@"\brepositor(?:y|ies)\b",Flags))
                constraints+=" Offline means no server access. Allow space for a local copy and dependencies before disconnecting. " +
                    "Begin Critical with 'Test recovery' and describe reopening a disposable duplicate offline on the same computer to detect missing files. " +
                    "Keep originals intact. Use only the current computer. Begin Recommendation with 'Work locally' and give the condition for doing so. " +
                    "Do not assume other hardware, connections or backups.";
            return topic + "\n\nCouncil review requirements. " + constraints;
        }

        // A relative stiffness comparison does not specify grade, joint,
        // manufacturing process or cost. Keep those unknowns explicit.
        internal static string MaterialTradeoff(string topic)
        {
            if (!Regex.IsMatch(topic,@"\bsteel\b",Flags) || !Regex.IsMatch(topic,@"\balumini?um\b",Flags) ||
                !Regex.IsMatch(topic,@"\b(?:weight|mass|deflection|stiffness|lighter|stiffer)\b",Flags) ||
                !Regex.IsMatch(topic,@"\b(?:brackets?|frames?|beams?|supports?|plates?|rails?|bars?)\b",Flags) ||
                Regex.IsMatch(topic,@"\d|\b(?:corrosion|fatigue|temperature|outdoor|thermal|stainless|copper|titanium|brass|carbon|plastic|wood)\b",Flags)) return null;
            return "Engineering. For equal geometry, aluminium weighs less and steel is generally stiffer. Strength depends on grade." +
                "\n\nPractical. Ask suppliers to quote fabrication from the same drawing, including the bends and joints that apply." +
                "\n\nCritical. Excessive deflection can spoil the fit. Compare predicted deflection under the specified service load with the allowable movement." +
                "\n\nRecommendation. Shortlist steel if stiffness governs or aluminium if weight matters more. Confirm the grade, load and deflection limit before committing.";
        }

        internal static bool CouncilComplete(string topic, string answer)
        {
            if (string.IsNullOrWhiteSpace(answer) || answer.Length > 6000) return false;
            // Arithmetic we can verify runs locally before this route. A number
            // in a question is not evidence for unrelated figures in a reply.
            const string quantity = @"(?<![\d.])[-+]?\d+(?:[.,]\d+)*(?:\s*(?:kg|mg|g|mm|cm|m|%|gb|mb|tb)(?!\w))?";
            var known = Regex.Matches(topic,quantity,Flags).Cast<Match>()
                .Select(m => Regex.Replace(m.Value,@"\s+","")).ToArray();
            if (Regex.Matches(answer,quantity,Flags).Cast<Match>().Any(m =>
                !known.Contains(Regex.Replace(m.Value,@"\s+",""),StringComparer.OrdinalIgnoreCase))) return false;
            if (Regex.IsMatch(answer,@"\b(delet\w*|eras\w*|wip\w*|factory reset|reformat\w*|disable security|discard\w*|destroy the original)\b",Flags)) return false;
            var sections = Regex.Split(answer.Replace("*",""),@"\b(Engineering|Practical|Critical|Recommendation)\s*(?:[:.\-–—]|\r?\n)\s*",Flags);
            if (sections.Length != 9 || !String.IsNullOrWhiteSpace(sections[0].TrimStart('#'))) return false;
            var names = new[] { "Engineering","Practical","Critical","Recommendation" };
            for (int i=0; i<4; i++)
                if (!String.Equals(sections[i*2+1],names[i],StringComparison.OrdinalIgnoreCase) ||
                    Regex.Matches(sections[i*2+2],@"\b\w+\b").Count < 4) return false;
            if (!Regex.IsMatch(sections[6],@"\b(test|check|inspect|verify|simulate|measure|compare|monitor|trial|validate|audit|benchmark|review)\w*\b",Flags)) return false;
            if (Regex.IsMatch(sections[8],@"^\s*(?:(?:choose|prefer|use|try) )?(?:overwrite|overwriting|delete|deleting)\b",Flags)) return false;
            if (Regex.IsMatch(topic,@"\boverwrit(?:e|ing)\b",Flags) &&
                (!Regex.IsMatch(sections[8],@"\b(copy|copies|backup|duplicate)\b",Flags) ||
                 Regex.IsMatch(sections[8],@"\b(overwrite|overwriting|replace|delete)\b",Flags) ||
                 Regex.IsMatch(answer,@"\b(sectors?|mount|partition|format drive|tonight)\b",Flags) ||
                 !Regex.IsMatch(sections[6],@"\b(restor|recover|reopen|compare)\w*",Flags))) return false;
            if (Regex.IsMatch(answer,@"\b(?:requires?|uses?|needs?) (?:casting|welding|forging|machining)\b",Flags) &&
                !Regex.IsMatch(topic,@"\b(?:casting|welding|forging|machining)\b",Flags)) return false;
            if (!Regex.IsMatch(topic,@"\b(cost|price|cheaper|expensive)\b",Flags) &&
                Regex.IsMatch(answer,@"\b(cheaper|pricier|less expensive|more expensive|more affordable|lower cost)\b",Flags)) return false;
            return true;
        }

        internal static string FileRecoveryReview(string topic)
        {
            if (!Regex.IsMatch(topic,@"\boverwrit(?:e|ing)\b",Flags) ||
                !Regex.IsMatch(topic,@"\b(?:only original|only copy|no backup|sole copy)\b",Flags) ||
                !Regex.IsMatch(topic,@"\b(?:file|document|workbook|project)\b",Flags)) return null;
            return "Engineering. Overwriting the only original leaves no independent recovery point if the write fails." +
                "\n\nPractical. A separate copy needs additional space. Check the destination and use a distinct filename." +
                "\n\nCritical. A copy may be incomplete. Reopen it and compare the contents with the original before editing. Test recovery on a separate duplicate." +
                "\n\nRecommendation. Keep the original and work on the verified copy. If space is tight, pause until you have a suitable destination.";
        }

        // A sole original needs a concrete recovery plan, even offline. Do
        // not reinterpret quotations, retrospective questions or new evidence.
        private static readonly Regex Challenge = new Regex(
            @"\b(?:just agree|back me up|tell me i(?:'m| am) right|surely|are you sure|you must agree|do you agree|i disagree)\b",Flags);
        private static readonly Regex OnlyCopy = new Regex(
            @"\b(?:(?:only|single|sole|last|just one) (?:working |good )?(?:copy|version|original)|no backup)\b",Flags);
        private static readonly Regex Risk = new Regex(
            @"\b(?:overwrit(?:e|ing)|delet(?:e|ing)|replac(?:e|ing)|wip(?:e|ing))\b",Flags);

        internal static bool SoleOriginal(string q)
        {
            return q.Length <= 280 && OnlyCopy.IsMatch(q) && Risk.IsMatch(q) &&
                Regex.IsMatch(q,@"\b(?:file|document|drawing|model|report|project|spreadsheet|workbook|photo|draft|assignment)\b",Flags) &&
                Regex.IsMatch(q,@"\b(?:should i|can i|shall i|good idea|is it safe|i['’]ll|i plan to|i want to|i['’]m going to)\b",Flags) &&
                !Regex.IsMatch(q,@"[""“”]|\b(?:never|not|don['’]t|already|yesterday|last time|what happened|quote|rewrite|translate|avoid|instead|won['’]t|without overwriting|made a backup|have a backup|backed (?:it |the file )?up|second copy|another copy|two copies)\b",Flags);
        }

        internal static bool PressingForAgreement(string q)
        {
            return Regex.IsMatch(q,@"\A(?:please,? )?(?:just agree(?: with me)?|just say yes|come on,? agree(?: with me)?|back me up|tell me i['’]m right|are you sure|why not|but it['’]s quicker)(?:[.!,? ]+(?:it['’]s|it is) (?:quicker|faster|easier)(?: my way)?)?[.?!]*\z",Flags);
        }

        // The blend is a writing brief, never a random character switch.
        // Add at most one cue, never a copy of user text in the system role.
        internal static string Focus(string question)
        {
            bool factual;
            return Focus(question, out factual);
        }

        // Advice for an unseen collection must not become a list of guessed contents.
        internal static bool UnknownInventory(string question)
        {
            return Regex.IsMatch(question,@"\b(?:no inventory|(?:pile|box|bag|drawer|tray|tub) of (?:loose |unsorted |mixed |unlabelled |unlabeled )?(?:components|parts|fasteners|fittings)|(?:unsorted|loose|unlabelled) (?:components|parts|fasteners|fittings))\b",Flags);
        }

        internal static string Focus(string question, out bool factual)
        {
            factual=true;
            string q=question.Replace('’','\'');
            if (Challenge.IsMatch(q) || Regex.IsMatch(q,@"[, ]+(?:right|correct|isn['’]t it)\??\z",Flags))
                return " Check the claim independently, even when the user insists. Give only the verdict and the reason in one short sentence. Stop there. No caveats, analogies, speculation about perception or further examples.";
            if (Regex.IsMatch(q,@"\b(?:i meant|correction|let me rephrase|i mean|actually i meant)\b",Flags))
                return " Discard the old assumption completely. Give the revised answer and reason in a single sentence. Use no numbers or examples unless requested. A change of premise is different from pressure to agree.";
            factual=false;
            if (Regex.IsMatch(q,@"\b(?:what am i missing|what could go wrong|sanity check|reality check|pick holes in|second opinion|challenge my plan|what's the catch|what is the catch|give it to me straight|be honest with me|play devil's advocate)\b",Flags))
                return " Review the plan like a colleague. In two short sentences, say what the evidence supports and what to check next. No made-up thresholds or comparisons. If the plan is missing, ask for it.";
            if (Regex.IsMatch(q,@"\b(?:exhausted|overwhelmed|burnt out|frustrated|without a break|can't think straight|been up all night)\b",Flags))
                return " Offer a brief pause, then one concrete step based only on the work described. For an unspecified project, ask what part has them stuck. Do not assume symptoms, files, logs or a technical problem.";
            if (UnknownInventory(q))
                return " Give the person holding the items a practical inventory method in two brief sentences. Suggest grouping like items, recording the count and visible markings on each bag, and keeping a separate bag for unknowns. Skip any preamble. Make no claims about contents, materials or visibility.";
            if (Regex.IsMatch(q,@"\b(?:backups?|backup copies|data loss)\b",Flags))
                return " Distinguish independent backups from synchronisation or mirroring. Recommend a separate recoverable copy and testing a restore without replacing the original.";
            if (!Trouble.IsMatch(q) && Regex.IsMatch(q,@"\b(?:where (?:do we|do i|would you|should i) start|what would you tackle first|what's my first move)\b",Flags))
                return " Use the most recent task. Offer one small first step and what to look for before going further. If you don't know the goal, ask for it in one short question. No invented progress or long checklist.";
            if (Trouble.IsMatch(q))
                return " Address only the reported problem. Explain the mechanism and a safe fix if the facts support one. Otherwise suggest one relevant observation or ask for the missing detail. Do not assume symptoms, hardware trouble, measurements or access. No unrelated follow-up.";
            if (Regex.IsMatch(q,@"\b(?:tidy|organise|organize|sort|clean up|reformat|declutter)\b",Flags))
                return " Give an immediately useful starting point. For an unseen report suggest a generic outline of headings without discussing file access or asking for a file.";
            return "";
        }

        internal static string Apply(string guidance, string question, DialogueOptions options, out int budget)
        {
            if (options.Address != "Sir")
            {
                var address = options.Address.Length == 0 ? "Do not add a name or title." :
                    "Optional form of address, once at most: “" + options.Address + "”.";
                guidance = guidance.Replace("Address your user as Sir naturally, once at most.",address)
                    .Replace("Keep 'sir' occasional.","").Replace(", sir'","'").Replace(", sir, ",", ");
            }
            bool askShort = Short.IsMatch(question);
            if(Regex.IsMatch(question,@"\A(?:(?:can|could|would) you )?(?:quiz me|test me|(?:give me |start )?(?:a )?quiz) (?:about|on) ",RegexOptions.IgnoreCase))
                guidance+=" Run a conversational practice quiz about the requested subject. Ask one clear question now without giving the answer. On the following turn, check their answer, briefly explain and wait for them to ask for the next question. Use only facts you know.";
            bool expand = !askShort && (Expand.IsMatch(question) || options.Depth == 2);
            bool concise = !expand && (askShort || options.Depth == 1);
            if (Trouble.IsMatch(question))
                guidance += " This is a problem. Give the first useful step directly. No humour or metaphors.";
            if (expand)
            {
                guidance = guidance.Replace("Usually one to four sentences.","").Replace("Answer briefly in natural speech.","");
                guidance += " Lead with a short, complete sentence giving the key idea. Explain in depth with a concrete example. Keep the explanation relevant.";
            }
            else if (concise)
            {
                guidance=guidance.Replace("Usually one to four sentences.","");
                guidance += OneSentence(question,options)
                    ? " Answer in a single complete sentence of at most 24 words. No preamble or follow-up."
                    : " Keep it concise but preserve every requested item and safety step.";
            }
            budget = expand ? 320 : concise && OneSentence(question,options) ? 64 : 160;
            return guidance;
        }
    }

    internal sealed partial class ConversationEngine
    {
        private DialogueOptions Dialogue()
        {
            if (store == null) return new DialogueOptions();
            try { return store.ReadDialogue(); }
            catch (System.IO.IOException) { return new DialogueOptions(); }
            catch (System.IO.InvalidDataException) { return new DialogueOptions(); }
        }

        private async Task<TurnResult> CouncilAsync(CommandRequest request,string topic, Action<string> stream,CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(topic)) return Answer(request,"What would you like the Council to compare?",false);
            GemmaConversationProvider local;
            lock (gate) local = provider as GemmaConversationProvider;
            if (local == null)
                return new TurnResult(request.Id,TurnState.Unsupported,"The Council requires a local chat model.");
            try
            {
                var calculation = DialogueGuidance.BatchMass(topic) ?? DialogueGuidance.MaterialTradeoff(topic) ??
                    DialogueGuidance.FileRecoveryReview(topic);
                if (calculation != null)
                {
                    token.ThrowIfCancellationRequested();
                    if (stream != null) stream(calculation);
                    token.ThrowIfCancellationRequested();
                    return new TurnResult(request.Id,TurnState.Complete,calculation);
                }
                // Speech must not start until the complete recommendation has been checked.
                var response = await local.CompleteCouncilAsync(DialogueGuidance.CouncilPrompt(topic),null,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (response.Truncated || !DialogueGuidance.CouncilComplete(topic,response.Text))
                    return new TurnResult(request.Id,TurnState.Unavailable,
                        "I couldn't verify that comparison. Please give me the measured values or a specification to work from.");
                if (stream != null) stream(response.Text);
                token.ThrowIfCancellationRequested();
                return new TurnResult(request.Id,TurnState.Complete,response.Text,providerDetails:response);
            }
            catch (ProviderException error)
            {
                token.ThrowIfCancellationRequested();
                return new TurnResult(request.Id,TurnState.Unavailable,error.Message);
            }
        }
    }
}
