using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // WordNet 3.0, Princeton University. Notice embedded in the pack and the assembly.
    // Only one compressed bucket is read. Never rewrite a typed command, path or saved draft.
    internal static class OfflineLexicon
    {
        private static readonly HashSet<string> Technical=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Lazy<Dictionary<string,string>> Slang=new Lazy<Dictionary<string,string>>(ReadSlang);
        private static Dictionary<string,string> ReadSlang()
        {
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Ronin.Colloquial"))
            {
                if(stream==null)return result;
                using(var reader=new StreamReader(stream))
                {
                    string line;
                    while((line=reader.ReadLine())!=null)
                    {
                        var pair=line.Split('\t');
                        foreach(string key in pair[0].Split('|'))
                        {
                            result.Add(key,pair[1]);
                            if(pair.Length>2 && pair[2]=="technical")Technical.Add(key);
                        }
                    }
                }
            }
            return result;
        }
        internal static List<string[]> Senses(string key)
        {
            var result=new List<string[]>();
            if(key.Length<1 || key.Length>57)return result;
            int bucket=0;
            foreach(char c in key)bucket=(bucket*31+c)&1023;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Ronin.Words"))
            {
                if(stream==null)return result;
                var index=new BinaryReader(stream);
                var header=index.ReadInt32();
                stream.Position=4+header+bucket*4;
                int start=index.ReadInt32(), end=index.ReadInt32();
                if(start<0 || end<start || end>stream.Length || end-start>1048576)return result;
                stream.Position=start;
                using(var gzip=new GZipStream(new MemoryStream(index.ReadBytes(end-start)),CompressionMode.Decompress))
                using(var reader=new StreamReader(gzip))
                {
                    var prefix=key+"\t";
                    string line;
                    while((line=reader.ReadLine())!=null)
                        if(line.StartsWith(prefix,StringComparison.Ordinal))result.Add(line.Split('\t'));
                }
            }
            return result;
        }
        // Many slang terms are also ordinary words. In a sentence, leave
        // them alone unless there is a good conversational cue. A dedicated
        // glossary question can still ask about any of them individually.
        private static readonly HashSet<string> Literal=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "ace","bangin","based","bet","blown away","bonnet","boot",
            "brew","broke","buff","cap","chilly","class","clutch",
            "cooked","cooking","cracking","dead","dead beat","dim","done in",
            "fancy dress","fire","flatmate","ghosting","green flag","grinding","grub",
            "indicators","lit","lock in","mad","mental","mid","mint",
            "motor","my old man","nuts","peak","petrol","popped out","proper",
            "re","receipts","red flag","rent free","rough as","shattered","shook",
            "sick","smashed it","sorted","sound","spanner in the works","spuds","til",
            "touch grass","tyre","well","whip","wild","wind up",
            "fit","tea","spill","pressed","receipts","loaded","bread","minted","sketch","dupe","stan","cracked",
            "rubbish","pants","duff","shabby","stuffy","jumper","crowded","heaving","wicked","peak","mood",
            "toasty","chatting","pack in","turn in","hand in","support","chucking down","plaster","clocked it",
            "my old man","packed up","stuff","link","slaps","slapped","beat","signal","kicks","go outside for a bit",
            "slope","spooked","prob","temp","pov","ill","wit","hype","scene","scenes","flaked","shout out",
            "pop off","yesterday","aim","thick","book","skint mate","loaded","stabiliser","crush","glazing",
            "dps","ghost someone","the local","gas","time","awake","freezing","unhinged","dump","banger","goat","ghost",
        };
        private static readonly Lazy<Regex> SpokenTerms=new Lazy<Regex>(()=>new Regex(
            @"(?<![\w'’])(?:"+string.Join("|",Slang.Value.Keys.OrderByDescending(x=>x.Length).Select(Regex.Escape))+@")(?![\w'’])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
        private static string Expand(Match m,string input,bool technical)
        {
            string word=m.Value;
            bool justWord=input.Trim(' ','.','?','!',',').Equals(word,StringComparison.OrdinalIgnoreCase);
            if(Technical.Contains(word))
            {
                if(technical||justWord||word==word.ToUpperInvariant())return Slang.Value[word];
                return word;
            }
            if(technical)return word;
            string before=input.Substring(0,m.Index);
            string after=input.Substring(m.Index+word.Length);
            // Expand a sentence opener idiomatically. A definition of NGL
            // on its own still gives the precise words of the abbreviation.
            if(before.Length==0 && word.Equals("ngl",StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(after,@"^,?\s+\w"))return "to be honest";
            if(!justWord && Literal.Contains(word))
            {
                bool praise=Regex.IsMatch(before,@"\b(?:that|this|it|they)(?:'s| is| was| are| were) (?:so |really |absolutely )?$",RegexOptions.IgnoreCase) &&
                    Regex.IsMatch(word,@"^(?:sick|fire|mint|lit|class|ace|sound|wild|cracking)$",RegexOptions.IgnoreCase) &&
                    Regex.IsMatch(after,@"^(?:\s+(?:mate|bruv|bro|ngl|tbh))?[\s!.,?]*$",RegexOptions.IgnoreCase);
                if(!praise)
                {
                    if(Regex.IsMatch(word,@"^(well|proper)$",RegexOptions.IgnoreCase) &&
                        Regex.IsMatch(after,@"^ (?:good|bad|funny|angry|tasty|quick|nice|cool|loud|hungry|annoying|excited)\b",RegexOptions.IgnoreCase))return "very";
                    return word;
                }
            }
            // An address at the end of a sentence reads naturally without
            // substituting the word "friend" into the middle of a clause.
            if(!justWord && Regex.IsMatch(word,@"^(?:m8|mate|bruv|bruh|fam|bro|broski)$",RegexOptions.IgnoreCase) &&
                Regex.IsMatch(after,@"^[\s!.,?]*$") && !Regex.IsMatch(before,@"\b(?:my|his|her|their|our|a|your|best|good|old|close) $",RegexOptions.IgnoreCase))
                return "mate";
            if(word.Equals("ur",StringComparison.OrdinalIgnoreCase))
                return Regex.IsMatch(after,@"^ (?:a |an |the |so |really |very |going |gonna |not |right\b|wrong\b|welcome\b|late\b|early\b|amazing\b|knackered\b|gutted\b|chuffed\b|skint\b|done\b|here\b|there\b|up\b|coming\b|doing\b|welcome\b|joking\b|kidding\b|happy\b|tired\b|busy\b|free\b|wrong\b|sure\b|ok\b|okay\b|ready\b|annoyed\b|cooked\b|fine\b|looking\b|trying\b|making\b|having\b|being\b|working\b|playing\b|getting\b|leaving\b)",RegexOptions.IgnoreCase)?"you're":"your";
            if(word.Equals("quid",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(before,@"\b(?:1|one|a) $",RegexOptions.IgnoreCase))return "pound";
            if(word.Equals("cuppa",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(before,@"\ba $",RegexOptions.IgnoreCase))return "cup of tea";
            return Slang.Value[word];
        }
        internal static string Translate(string text)
        {
            if(string.IsNullOrEmpty(text)||text.Length>700)return null;
            var request=Regex.Match(text,@"^(?:(?:can|could|would) you |please )?(?:(?:translate|expand|correct|decode) (?:this |the |my )?(?:slang(?:(?: into| to) (?:plain|proper|standard) english)?|text speak|texting slang|(?<tech>(?:technical |engineering )?(?:abbreviations|acronyms)))|put (?:this )?in plain english|rewrite (?:this )?in (?:proper|plain|standard) english|convert (?:this )?slang (?:into|to) (?:plain|standard|proper) english)[: ,]+(.+)$",RegexOptions.IgnoreCase);
            if(!request.Success)request=Regex.Match(text,@"^(?:(?:can|could|would) (?:you|u) |please )?(?:(?:say|write|rewrite|translate|put|convert|correct|change|how (?:do|can|would) (?:i|you) (?:say|write)) (.+?) (?:in|to|into|as) (?:(?:plain|normal|formal|proper|standard|simple|actual) english|normal words)|(?:in (?:plain|proper|standard) english|fix (?:my|this) slang|decode this text|correct my wording|clean up (?:my|this) slang)[: ,]+(.+))$",RegexOptions.IgnoreCase);
            if(!request.Success)return null;
            // Keep the expansion a reply. Never rewrite a path, address, URL,
            // code block or quoted shell fragment into an actionable command.
            var input=(request.Groups[1].Success?request.Groups[1]:request.Groups[2]).Value.Trim().Replace('’','\'');
            if(input.Length>2&&((input[0]=='"'&&input.EndsWith("\"",StringComparison.Ordinal))||
                (input[0]=='“'&&input.EndsWith("”",StringComparison.Ordinal))||
                (input[0]=='\''&&input.EndsWith("'",StringComparison.Ordinal))))input=input.Substring(1,input.Length-2).Trim();
            if(input.IndexOfAny(new[]{'/','\\','@','<','>','\n','\r','\t','\x60'})>=0||
                Regex.IsMatch(input,@"\w\.[a-zA-Z]{2,}\b"))return null;
            var expanded=SpokenTerms.Value.Replace(input,m=>Expand(m,input,request.Groups["tech"].Success));
            expanded=Regex.Replace(expanded,@"\bi\b","I");
            expanded=Regex.Replace(expanded,@"^(not going to lie|to be honest|by the way|in my opinion|to be fair) (?=[\w])","$1, ",RegexOptions.IgnoreCase);
            expanded=Regex.Replace(expanded,@"(?<=[\p{L}\d]) mate(?=[!?.]*$)",m=>Regex.IsMatch(expanded,@"\b(?:my|his|her|their|our|a|your|best|good|old|close) mate",RegexOptions.IgnoreCase)?m.Value:", mate");
            expanded=Regex.Replace(expanded,@"\b(a|an) (a|an) ","$2 ",RegexOptions.IgnoreCase);
            expanded=Regex.Replace(expanded,@"^never mind I ","Never mind, I ",RegexOptions.IgnoreCase);
            return expanded.Length==0?null:char.ToUpperInvariant(expanded[0])+expanded.Substring(1);
        }
        // Never pass these expansions to the action router or the composer.
        internal static string Question(string key)
        {
            key=Regex.Replace(key,@"^(?:(?:hey |yo )?ronin,? |yo |oi |mate )?(?:pls |plz |please )?(?:(?:can|could|would) (?:you|u|ya) (?:please |pls |plz )?(?:tell me )?|lemme know )?","");
            key=Regex.Replace(key,@"^(?:gimme|giz|give us) ","give me ");
            key=Regex.Replace(key,@"^(?:whats|wots|wot is|wot's|whatz|what iz) ","what is ");
            key=Regex.Replace(key,@"^(?:wot|wat|wht) ","what ");
            key=Regex.Replace(key,@"^(?:(?:wdym|wym)(?: by)?|what (?:do )?(?:u|ya) mean (?:by|when you say)|what do people mean by|what do (?:they|you) mean when (?:they|you) say) ","what do you mean by ");
            key=Regex.Replace(key,@"^(?:whos|whoz) ","who is ");
            key=Regex.Replace(key,@"^what (?:dya|do u|do ya) (?:call|mean when u say) ","what does ");
            key=Regex.Replace(key,@"^what (?:duz|doe?s|does da|dose|is) (?:the (?:word|term|slang|abbreviation|phrase) )?(.{1,52}?) (?:actually |even )?(?:meen|mean|means|stand for)(?= in |$)",m=>"what does "+m.Groups[1].Value+(m.Value.EndsWith("stand for",StringComparison.Ordinal)?" stand for":" mean"));
            key=Regex.Replace(key,@"^what (?:doe?s|duz|dose) ","what does ");
            key=Regex.Replace(key,@"^what (?:r|are) ","what are ");
            key=Regex.Replace(key,@"^(what is|what are|what does|what) (?:da|tha) ","$1 the ");
            key=Regex.Replace(key,@"^(?:giv|gib) me ","give me ");
            if(Regex.IsMatch(key,@"^(?:(?:explain|define|expand|meaning of|(?:what is|what do you mean by)(?: the meaning of)?) (?:the (?:word|term|phrase|acronym) )?)\S+$"))return key;
            return Regex.Replace(key,@"(?:,? (?:pls|plz|please mate|mate|bruv|bro|m8|fam|cheers|please)){1,2}$","");
        }
        // Only look for base forms when there is no exact entry. "Saw" and
        // "leaves", for example, are perfectly good headwords on their own.
        private static IEnumerable<string[]> Roots(string word)
        {
            foreach(var exc in Senses("!"+word))yield return new[]{exc[2],exc[1]};
            if(word.Length<=3)yield break;
            if(word.EndsWith("s",StringComparison.Ordinal))
            {
                if(word.EndsWith("ies",StringComparison.Ordinal))yield return new[]{word.Substring(0,word.Length-3)+"y","noun|verb"};
                if(Regex.IsMatch(word,@"(?:s|x|zz|ch|sh|o)es$"))yield return new[]{word.Substring(0,word.Length-2),"noun|verb"};
                if(!word.EndsWith("ss",StringComparison.Ordinal))yield return new[]{word.Substring(0,word.Length-1),"noun|verb"};
            }
            if(Regex.IsMatch(word,@"(?:ing|ed|er|est)$"))
            {
                var suffix=Regex.Match(word,@"(?:ing|ed|er|est)$").Value;
                var stem=word.Substring(0,word.Length-suffix.Length);
                string pos=suffix=="ing"||suffix=="ed"?"verb":"adj";
                if(stem.Length>=2)
                {
                    if(stem.EndsWith("i",StringComparison.Ordinal))yield return new[]{stem.Substring(0,stem.Length-1)+"y",pos};
                    if(Regex.IsMatch(stem,@"([bcdfgklmnprstz])\1$"))yield return new[]{stem.Substring(0,stem.Length-1),pos};
                    yield return new[]{stem+"e",pos};
                    yield return new[]{stem,pos};
                }
            }
            if(Regex.IsMatch(word,@"(?:ise|isation|our|re)$"))
                yield return new[]{Regex.Replace(word,@"(?:ise|isation|our|re)$",m=>m.Value=="re"?"er":m.Value=="our"?"or":m.Value.Replace('s','z')),"noun|verb|adj"};
            if(word.Contains("-"))yield return new[]{word.Replace('-',' '),"noun|verb|adj|adv"};
        }

        private static List<string[]> Lookup(ref string term)
        {
            var found=Senses(term);
            if(found.Count!=0)return found;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var root in Roots(term))
            {
                if(!seen.Add(root[0]+"|"+root[1]))continue;
                var forms=Senses(root[0]).Where(s=>root[1].Split('|').Contains(s[1])).ToList();
                if(forms.Count==0)continue;
                term=root[0];
                return forms;
            }
            return found;
        }
        // Use the order of the source within a sense. Avoid presenting a
        // capitalised person's name or place as the first everyday definition.
        private static int Priority(string[] sense)
        {
            return Regex.IsMatch(sense[2],@"^(?:a |an |the )?(?:[A-Z]\w+ ){0,2}(?:city|town|capital|port|village|writer|poet|author|scientist|statesman|composer|painter|physicist|musician|politician) (?:on|of|in|who|known|born)\b") ||
                   Regex.IsMatch(sense[2],@"\((?:c\. ?)?\d{3,4}-\d{3,4}\)") ? 1:0;
        }
        private static readonly Regex Opposite=new Regex(
            @"^(?:what (?:is|are|would be) |give me |show me |list |find |suggest |do you know |i need )?(?:(?:an?|the|some|any|direct|exact|good) ){0,2}(?:opposites? (?:of|to|for)|antonyms? (?:of|for|to)|words? (?:with the )?opposite (?:of|to)|words? that mean the opposite of) (.+)$");
        private static readonly Regex Informal=new Regex(
            @"^(?:(?:what is|what are|give me|tell me|suggest|list) )?(?:a |some |the )?(?:british |uk |english |common )?(?:slang|informal)(?: (?:words?|expressions?|terms?))? for (.{2,48})$");
        private static readonly Regex Similar=new Regex(
            @"^(?:what (?:is|are|would be) |what |give me |show me |list |find |suggest |do you know |i need )?(?:an? |some |any |the |a few |better |good |more |alternative |formal |other ){0,3}(?:synonyms? (?:of|for|to)|another (?:word|phrase|term|expression) for|(?:other|different|alternative|similar|better) (?:words?|terms?|phrases?) for|words? (?:like|similar to|that mean|that means|mean|means|with the same meaning as)|alternatives? (?:to|for)|(?:different|better|alternative|other|formal) ways? (?:to say|of saying)|alternatives? to|(?:another|a different|other|different|better) ways? (?:to say|of saying)|how (?:else )?(?:can|could|do) i say) (.+)$");
        private static readonly Regex Define=new Regex(
            @"^(?:(?:what does|what do|what is|whats) (.+?) (?:mean|stand for|short for|an abbreviation for)(?: (?:in|on) (?:slang|british slang|uk slang|english slang|texting|texts|a chat|chat|the uk|the internet|tiktok|snapchat|plain english|a text|a message))?|(?:what is the meaning of|explain|define|what is|meaning of|definition of|slang for the term|what is meant by|what is the definition of|explain the meaning of|what does it mean when someone says|what does it mean if someone says|what are|tell me about|who is|expand|what do you mean by) (?:(?:the word|the term|the slang term|the abbreviation|the acronym|an?) )?(.+?)(?: in (?:slang|texting|a text|a message))?)$");
        internal static string Find(string key)
        {
            if(key.Length>155)return null;
            var backwards=Informal.Match(key);
            if(backwards.Success)
            {
                string wanted=backwards.Groups[1].Value.Trim(' ','\'','"','“','”');
                var choices=Slang.Value.Where(p=>!Technical.Contains(p.Key)&&p.Key!=wanted &&
                    (p.Value.Equals(wanted,StringComparison.OrdinalIgnoreCase)||
                    Regex.IsMatch(p.Value,@"^(?:a |an |very )?"+Regex.Escape(wanted)+@"(?:,| or |$)",RegexOptions.IgnoreCase)))
                    .Select(p=>"“"+p.Key+"”").Take(6).ToArray();
                if(choices.Length!=0)return "Informal options for “"+wanted+"” include "+string.Join(", ",choices)+".";
                return null;
            }
            var opposites=Opposite.Match(key);
            if(opposites.Success)
            {
                string word=opposites.Groups[1].Value.Trim(' ','\'','"','“','”');
                if(word.Length==0||word.Length>57)return null;
                var meanings=Lookup(ref word);
                var linked=Senses("-"+word).GroupBy(r=>r[3]).Take(3).ToArray();
                if(linked.Length==1)return "The opposite of “"+word+"” is “"+linked[0].Key+"”.";
                if(linked.Length>1)return string.Join("\n",linked.Select(g=>"For “"+word+"” meaning "+g.First()[2].TrimEnd('.')+", try “"+g.Key+"”."));
                return meanings.Count==0?null:"There’s no direct opposite for “"+word+"” in my offline dictionary.";
            }
            var match=Similar.Match(key);
            bool similar=match.Success;
            if(!similar)match=Define.Match(key);
            if(!match.Success)return null;
            string term=(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value).Trim(' ','\'','"','“','”','‘','’');
            if(term.Length==0||term.Length>57)return null;
            string plain;
            bool slang=Slang.Value.TryGetValue(term,out plain);
            bool explicitSlang=key.Contains("slang") || key.StartsWith("what do you mean by ",StringComparison.Ordinal) ||
                Regex.IsMatch(key,@" (?:in|on) (?:texts|chat|a chat|the uk|the internet|tiktok|snapchat)$") || key.Contains("when someone says ")||key.EndsWith(" in texting",StringComparison.Ordinal)||key.EndsWith(" in a text",StringComparison.Ordinal)||key.EndsWith(" in a message",StringComparison.Ordinal);
            if(slang && !similar && (Regex.IsMatch(key,@" (?:stand for|short for|an abbreviation for)$") || key.StartsWith("expand ",StringComparison.Ordinal)))
                return term.ToUpperInvariant()+" can stand for “"+plain+"”.";
            if(slang && Technical.Contains(term) && !similar && !explicitSlang && term.Length<=6 &&
                (key.EndsWith(" mean",StringComparison.Ordinal) || Senses(term).Count==0 || Regex.IsMatch(term,@"^(?:cad|bms|pwm|pcie|cpu|gpu|ram|rpm|cnc|abs|fmea|fdm|ev|ecu|rvc|cam|od|bom|ui|ux|tts|stt|sla)$")))
                return term.ToUpperInvariant()+" can mean “"+plain+"”.";
            if(!similar && slang && key.StartsWith("what is ",StringComparison.Ordinal) && !key.Contains(" meaning ") &&
               !Technical.Contains(term) && !Literal.Contains(term) && Regex.IsMatch(term,@"^(?:yeet|rizz|riz|rizzler|the ick|ick|bussin|ngl|bruv|m8|gutted|suss|sus|chuffed|knackered|idk|wtv|lol|wdym|icl|omw|tbh|smh|brb|fyi|lmao|ikr|tldr|asap|nvm|frfr|rizzed up)$"))
                return "In informal English, “"+term+"” can mean “"+plain+"”.";
            if(slang && !similar && (explicitSlang || key.EndsWith(" mean",StringComparison.Ordinal)))
                return "“"+term+"” can mean “"+plain+"”.";
            string original=term;
            var senses=Lookup(ref term).OrderBy(Priority).ToList();
            if(similar)
            {
                var common=Senses("="+original);
                if(common.Count==0 && term!=original)common=Senses("="+term);
                if(common.Count!=0)
                    return string.Join("\n",common.Select(r=>r[3]+" ("+r[2]+")").Distinct().Take(4));
                var list=senses.Where(r=>r[3].Length>0).Select(r=>r[3]+" ("+r[1]+": "+r[2]+")").Distinct().Take(3).ToArray();
                if(list.Length>0)return string.Join("\n",list);
                if(slang)return plain;
                var near=Senses("~"+term).Select(r=>r[3]+" ("+r[2]+")").Distinct().Take(2).ToArray();
                if(near.Length!=0)return "Similar in meaning to “"+term+"”\n"+string.Join("\n",near);
                if(senses.Count!=0)return "I have no exact synonym for “"+term+"” in my dictionary. It means "+senses[0][2].TrimEnd('.')+".";
                return null;
            }
            if(senses.Count==0)return slang?"“"+term+"” can mean “"+plain+"”.":null;
            string meaning=char.ToUpperInvariant(term[0])+term.Substring(1)+" — "+senses[0][2].TrimEnd('.')+".";
            if(slang && Technical.Contains(original) && !meaning.ToLowerInvariant().Contains(plain.ToLowerInvariant()))
                meaning+=" In a technical context it can mean “"+plain+"”.";
            return meaning;
        }
    }
}
