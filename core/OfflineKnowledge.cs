using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // CC0 questions plus WordNet 3.0 vocabulary. See the two data compilers and WORDNET-LICENSE.txt.
    // Only a full question match returns a free-standing answer. The broader
    // topic search is reserved for quizzes, where we show the question too.
    internal static class OfflineKnowledge
    {
        internal sealed class Card
        {
            internal readonly string Labels, Question, Answer;
            internal Card(string labels,string question,string answer)
            {
                Labels=labels; Question=question; Answer=answer;
            }
        }
        private static readonly Lazy<Dictionary<string,Card>> Bank=new Lazy<Dictionary<string,Card>>(Load);
        private static readonly Regex Facts=new Regex(
            @"\A(?:(?:can|could|would) you )?(?:(?:give|tell|show) me |share |name |list )?(?<n>one|a|two|three|four|five|[1-5]) (?:(?:fun|quick|interesting|cool|unusual) )?facts? (?:on|about) (?:the )?(?<name>orcas?|killer whales?|muay thai|thai boxing)\z");
        private static readonly Regex AboutFact=new Regex(
            @"\A(?:(?:can|could|would) you )?(?:(?:tell me |say )?(?:a bit )?more (?:about|on)|what about|how about|explain|expand on|repeat|what was|what is|why)\s+(?:the |your )?(?:fact (?:number )?)?(first|second|third|fourth|fifth|one|two|three|four|five|[1-5])(?: one| fact| point| in more detail| again)?\z");
        private static readonly string[] Thai={
            "Muay Thai is a combat sport from Thailand.",
            "It’s called the art of eight limbs because fighters use their fists, elbows, knees and shins.",
            "Fighters can grapple at close range in a clinch.",
            "Before a traditional bout, fighters perform a ritual to honour their teachers.",
            "That ritual is called the Wai Kru Ram Muay."
        };
        private static readonly string[] OrcaDetails={
            "Orcas are the largest members of the oceanic dolphin family. Killer whale is another name for the same animal.",
            "Orcas live in every ocean, including tropical waters. They’re especially common in colder coastal waters where prey is plentiful.",
            "Each pod has a distinctive set of calls. Young orcas learn the patterns from their family.",
            "Young orcas learn by watching older members of the pod hunt and by practising with them.",
            "In the Pacific Northwest, resident orcas often hunt salmon. Bigg’s killer whales specialise in marine mammals."
        };
        private static readonly string[] Orca=EverydayAnswers.Find("Give me 5 facts about orcas").TrimEnd('.')
            .Split(new[]{". "},StringSplitOptions.None).Select(s=>s+".").ToArray();

        private static Dictionary<string,Card> Load()
        {
            var entries=new Dictionary<string,Card>(StringComparer.Ordinal);
            foreach(string resource in new[]{"Ronin.Trivia","Ronin.LexicalQuiz"})
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if(stream==null) continue; // Older diagnostic hosts do not embed data.
                using(var reader=new StreamReader(stream))
                {
                    string line;
                    while((line=reader.ReadLine())!=null)
                    {
                        string[] parts=line.Split('\t');
                        if(parts.Length!=3) throw new InvalidDataException("Malformed trivia entry.");
                        var card=new Card(parts[0],parts[1],parts[2]);
                        entries.Add(Key(card.Question),card);
                    }
                }
            }
            foreach(var card in new[]{
                new Card("sports martial arts muay thai","Which country is Muay Thai from?","Thailand"),
                new Card("sports martial arts muay thai","How many limbs does the traditional nickname for Muay Thai refer to?","Eight"),
                new Card("sports martial arts muay thai","What is grappling at close range in Muay Thai called?","A clinch"),
                new Card("science nature orcas","Which family of mammals do orcas belong to?","Dolphins"),
                new Card("science nature orcas","What is a social group of orcas called?","A pod"),
                new Card("science nature orcas","What do orcas breathe through?","A blowhole"),
                new Card("fiction marvel","Which fictional country is home to Black Panther?","Wakanda"),
                new Card("fiction marvel avengers","Which Marvel hero carries a shield made of vibranium?","Captain America"),
                new Card("fiction film marvel iron man avengers","What is Iron Man’s civilian name?","Tony Stark"),
                new Card("fiction film marvel iron man avengers","What is the name of Tony Stark’s original AI assistant in the Iron Man films?","JARVIS"),
                new Card("fiction film marvel iron man avengers","Which actor played Iron Man in the first Avengers film?","Robert Downey Jr"),
                new Card("fiction marvel spider-man","Which newspaper buys Peter Parker’s pictures of Spider-Man?","The Daily Bugle"),
                new Card("fiction marvel spider-man","Who is Peter Parker’s aunt?","May"),
                new Card("fiction dc comics batman","Which city does Batman protect?","Gotham City"),
                new Card("fiction dc comics superman","Which planet is Superman from?","Krypton"),
                new Card("fiction television breaking bad","Which subject does Walter White teach in Breaking Bad?","Chemistry"),
                new Card("fiction television breaking bad","Which New Mexico city is the main setting of Breaking Bad?","Albuquerque"),
                new Card("fiction sci-fi literature dune","What is the desert planet in Dune called?","Arrakis"),
                new Card("fiction sci-fi literature dune","What is the family name of Paul, the protagonist of Dune?","Atreides"),
                new Card("fiction sci-fi literature jules verne","Which captain commands the Nautilus in Twenty Thousand Leagues Under the Seas?","Nemo"),
                new Card("fiction sci-fi literature jules verne","In which country does Verne’s expedition enter the volcano in Journey to the Centre of the Earth?","Iceland"),
                new Card("fiction literature tolkien the hobbit","What is the name of the dragon in The Hobbit?","Smaug"),
                new Card("sports mixed martial arts","Which three-letter abbreviation stands for mixed martial arts?","MMA"),
                new Card("sports mixed martial arts","How many sides does the UFC Octagon have?","Eight"),
                new Card("engineering mechanics physics","What is the SI unit of force?","Newton"),
                new Card("engineering mechanics physics","What is the turning effect of a force called?","Moment"),
                new Card("science physics engineering thermodynamics","What is the SI base unit of thermodynamic temperature?","Kelvin"),
                new Card("science physics engineering thermodynamics","What do we call a thermodynamic process with no heat transfer?","Adiabatic"),
                new Card("science physics engineering thermodynamics","Which thermodynamic quantity is conserved in an isolated system under the first law?","Energy"),
                new Card("science physics engineering aerodynamics fluid mechanics","What is the name of the aerodynamic force opposed to motion through the air?","Drag"),
                new Card("science physics engineering aerodynamics fluid mechanics","What is the ratio of speed to the local speed of sound called?","Mach number"),
                new Card("science physics engineering aerodynamics fluid mechanics","Which dimensionless number compares inertial forces with viscous forces?","Reynolds number"),
                new Card("engineering cad","What does CAD stand for in engineering?","Computer aided design"),
                new Card("engineering cad freecad","In FreeCAD Part Design, which feature extrudes a sketch to add solid material?","Pad"),
                new Card("engineering cad freecad","In FreeCAD Part Design, which feature cuts a sketch into a solid?","Pocket"),
                new Card("engineering cnc machining","What does CNC stand for in CNC machining?","Computer numerical control"),
                new Card("engineering cnc machining","Which machine tool rotates the workpiece during a turning operation?","Lathe"),
                new Card("technology blender","Which Blender shortcut starts a rotation in the default keymap?","R"),
                new Card("technology blender","Which primitive mesh is visible in Blender’s default General scene?","Cube"),
                new Card("engineering science chemistry of metals","What is the chemical symbol for aluminium?","Al"),
                new Card("engineering science chemistry of metals","Which element is added to iron to make plain carbon steel?","Carbon"),
                new Card("math calculus","What is the derivative of x with respect to x?","One"),
                new Card("math calculus","Which operation reverses differentiation up to an additive constant?","Integration"),
                new Card("math algebra","If three times x is twenty-one, what is x?","Seven"),
                new Card("math algebra","If x plus four equals fifteen, what is x?","Eleven"),
                new Card("technology python","Which Python keyword starts a function definition?","def"),
                new Card("technology python","Which Python built-in function returns the length of a list?","len"),
                new Card("technology artificial intelligence","In machine learning, what is fitting the training examples too closely to generalise called?","Overfitting"),
                new Card("technology artificial intelligence","What does LLM stand for in artificial intelligence?","Large language model"),
                new Card("history roman history","Who was the first Roman emperor?","Augustus"),
                new Card("history roman history","Which Italian city near Vesuvius was home to the House of the Faun?","Pompeii"),
                new Card("history history of flight","Which brothers flew the Flyer in 1903?","Wright"),
                new Card("history history of flight","Who was the first woman to fly solo across the Atlantic?","Amelia Earhart"),
                new Card("space astronauts","Who was the first human to travel into space?","Yuri Gagarin"),
                new Card("space astronauts","Which astronaut remained in lunar orbit while Armstrong and Aldrin walked on the Moon?","Michael Collins"),
                new Card("sports formula 1","Which flag signals the end of a Formula One race?","Chequered flag"),
                new Card("sports formula 1","Which circuit hosted the first Formula One World Championship race in 1950?","Silverstone"),
                new Card("engineering materials welding","What does TIG stand for in welding?","Tungsten inert gas"),
                new Card("engineering materials tig welding","What is the non-consumable electrode in TIG welding made primarily of?","Tungsten"),
                new Card("engineering materials tig welding","What does the G in TIG welding stand for?","Gas"),
                new Card("engineering materials welding","What does MIG stand for in welding?","Metal inert gas")
            }) entries[Key(card.Question)]=card;
            return entries;
        }

        // The larger subject tables are indexed on demand. Keep an ordinary
        // conversation from paying for the quiz-only questions.
        private static readonly Lazy<Card[]> QuizBank=new Lazy<Card[]>(()=>{
            var seen=new HashSet<string>(Bank.Value.Keys,StringComparer.Ordinal);
            return Bank.Value.Values.Concat(ReferenceShelf.Quiz().Where(c=>seen.Add(Key(c.Question)))).ToArray();
        });
        internal static IEnumerable<Card> Cards {get{return QuizBank.Value;}}
        internal static string Key(string text)
        {
            string key=text.TrimEnd(' ','.','?','!').ToLowerInvariant().Replace('’','\'');
            // Only expand the question opener. In "what does what's up mean?"
            // the second contraction is the phrase being looked up.
            if(key.IndexOf('\'')>=0)
                key=Regex.Replace(key,@"^((?:(?:can|could|would) you (?:tell me )?|please |tell me )?(?:what|who|where))'s ","$1 is ");
            return key.Replace("what are the names of ","name ");
        }
        internal static bool ClockDate(string key)
        {
            return Regex.IsMatch(key,@"\A(?:date|today's date|what(?:'s| is) (?:the date|today's date|the date today)|what (?:date|day|day of the week) is (?:it(?: today)?|today)|tell me (?:the date|today's date))\z");
        }
        private static bool IsThai(string name){return name=="muay thai" || name=="thai boxing";}
        internal static int Count(string word)
        {
            if(word=="a")return 1;
            if(word.Length==1)return word[0]-'0';
            int i=Array.IndexOf(new[]{"one","two","three","four","five","first","second","third","fourth","fifth"},word);
            return i%5+1;
        }
        // Keep short names in context when spoken. Quiz answers stay literal.
        internal static string ConversationReply(string query)
        {
            var answer=Find(query);
            if(string.IsNullOrEmpty(answer) || answer.Length>50 || query.Length>190)return answer;
            return ReferenceShelf.InContext(OfflineLexicon.Question(Key(IntentRouter.CommandText(query))),answer);
        }

        internal static string Find(string query)
        {
            if(string.IsNullOrWhiteSpace(query) || query.Length>700) return null;
            var translation=OfflineLexicon.Translate(IntentRouter.CommandText(query));
            if(translation!=null)return translation;
            if(query.Length>210)return null;
            var key=Key(IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(query).TrimEnd('.','?','!')));
            key=Regex.Replace(key,@"\A(?:(?:can|could|would) you (?:tell me )?|please )","");
            if(Regex.IsMatch(key,@"\A(?:(?:what is|explain|tell me about|describe|define|what do you know about) )?(?:muay thai|muy thai|muay tai|thai boxing)\z"))
                return Thai[0]+" "+Thai[1];
            if(Regex.IsMatch(key,@"\A(?:what (?:is an?|are)|tell me about|describe|what do you know about) (?:orcas?|killer whales?)\z"))
                return OrcaDetails[0];
            if(Regex.IsMatch(key,@"\A(?:what is|tell me about|describe|explain|define|what do you know about) engineering\z"))
                return "Engineering uses science, maths and design to solve practical problems. A bracket, for example, has to carry its load without wasting material.";
            Match fact=Facts.Match(key);
            if(fact.Success)
                return string.Join(" ",(IsThai(fact.Groups["name"].Value)?Thai:Orca).Take(Count(fact.Groups["n"].Value)));
            // Leave requests too long to match or containing pasted text alone.
            if(key.Length>165 || key.IndexOfAny(new[]{'\n','\r','\t'})>=0)return null;
            Card answer;
            if(Bank.Value.TryGetValue(key,out answer))return answer.Answer.TrimEnd('.')+".";
            var informal=OfflineLexicon.Question(key);
            if(informal!=key && informal.Length>0)
            {
                // PLS and PLZ are also three-letter airport codes. Let a fully
                // qualified subject win before shortening an informal request.
                var full=ReferenceShelf.Find(key);
                if(full!=null)return full;
                var familiar=EverydayAnswers.Find(informal);
                if(familiar!=null)return familiar;
                if(Bank.Value.TryGetValue(informal,out answer))return answer.Answer.TrimEnd('.')+".";
                fact=Facts.Match(informal);
                if(fact.Success)return string.Join(" ",(IsThai(fact.Groups["name"].Value)?Thai:Orca).Take(Count(fact.Groups["n"].Value)));
                key=informal;
            }
            var location=Regex.Match(key,@"^(?:(?:what|which) country is (?:the city of )?(.{3,64}?) (?:in|located in|part of)|in (?:what|which) country is (.{3,64}?)(?: located)?)$");
            if(location.Success)return Atlas.CityCountry(location.Groups[1].Value+location.Groups[2].Value);
            return ReferenceShelf.Find(key) ?? OfflineLexicon.Find(key);
        }
        internal static string FollowUp(string key,IEnumerable<ConversationMessage> history)
        {
            var which=AboutFact.Match(key);
            if(!which.Success)return ReferenceShelf.FollowUp(Key(key),history.ToArray());
            int i=Count(which.Groups[1].Value)-1;
            var messages=history.ToArray();
            for(int k=messages.Length-2;k>=0;k-=2)
            {
                var fact=Facts.Match(Key(IntentRouter.CommandText(messages[k].Text)));
                if(!fact.Success)continue;
                var thai=IsThai(fact.Groups["name"].Value);
                var sentences=thai?Thai:Orca;
                int count=Count(fact.Groups["n"].Value);
                if(!messages[k+1].Text.Equals(string.Join(" ",sentences.Take(count)),StringComparison.Ordinal))continue;
                if(i>=count)return "I only gave "+count+" in that answer. Would you like another?";
                if(!thai && !key.StartsWith("repeat"))return OrcaDetails[i];
                return sentences[i];
            }
            return null;
        }

        internal static Card[] Questions(string subject)
        {
            string topic=Regex.Replace(Key(subject).Trim(),@"\s+"," ");
            if(topic.Length>70 || topic.Length==0)return new Card[0];
            if(topic.StartsWith("the ",StringComparison.Ordinal))topic=topic.Substring(4);
            string label;
            switch(topic)
            {
                case "general knowledge":case "general":case "trivia":case "anything":return Cards.ToArray();
                case "fiction":case "literature":case "books":case "fictional characters":label="fiction|film|literature|novels|sherlock|harry potter|tolkien|fairy tale";break;
                case "animals":case "wildlife":label="nature";break;
                case "football":label="football|soccer";break;
                case "movies":case "films":case "cinema":label="film";break;
                case "sport":label="sports";break;
                case "maths":case "mathematics":label="math";break;
                case "computers":case "computer science":label="technology";break;
                case "thai boxing":label="muay thai";break;
                case "killer whale":case "killer whales":case "orca":label="orcas";break;
                case "marvel cinematic universe":case "mcu":label="marvel";break;
                case "ironman":label="iron man";break;
                case "spider man":case "spiderman":label="spider-man";break;
                case "science fiction":case "sci fi":case "sci-fi":label="sci-fi|science[- ]fiction|star wars|star trek|dune";break;
                case "gaming":case "video games":label="video games?|videogames?|nintendo|playstation|minecraft";break;
                case "formula one":case "f1":case "motorsports":label="formula 1";break;
                case "planes":case "airports":case "airport codes":label="aviation";break;
                case "authors":case "novels":label="literature";break;
                case "nobel":case "nobel prize":label="nobel";break;
                case "elements":label="periodic table";break;
                case "world war 2":case "ww2":case "second world war":label="world war ii";break;
                case "british history":case "british geography":
                    var uk=new Regex(@"\b(?:british|britain|england|wales|scotland|northern ireland|united kingdom)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                    string field=topic.Substring(8);
                    return Cards.Where(c=>c.Labels.StartsWith(field,StringComparison.OrdinalIgnoreCase) &&
                        uk.IsMatch(c.Labels+" "+c.Question+" "+c.Answer)).ToArray();
                case "astronomy":label="space";break;
                default:label=Regex.Escape(topic);break;
            }
            var word=new Regex(@"\b(?:"+label+@")\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
            return Cards.Where(c=>word.IsMatch(c.Labels) || word.IsMatch(c.Question) || word.IsMatch(c.Answer)).ToArray();
        }
    }
}
