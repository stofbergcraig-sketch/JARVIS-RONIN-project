using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Practice exercises only. The answer and working are generated together,
    // using small exact numbers that can be spoken without rounding.
    internal sealed class RevisionRound
    {
        internal static readonly string[] Topics={"Mixed engineering","Mechanics","Electrical","Materials","Workshop maths"};
        private readonly Random random;
        internal readonly int Topic;
        internal readonly string SubjectName;
        private readonly OfflineKnowledge.Card[] cards;
        private OfflineKnowledge.Card current;
        internal bool Trivia {get{return cards!=null;}}
        internal bool SingleQuestion {get{return Trivia && cards.Length==1;}}
        private int previous=-1;
        internal int Asked {get;private set;}
        internal int Scored {get;private set;}
        internal int Attempted {get;private set;}
        internal string Prompt,Hint,Working,Unit;
        internal int Answer;
        internal bool Marked {get;private set;}
        internal string Feedback {get;private set;}
        internal string Score {get{return Scored+" correct from "+Attempted+" attempts. "+(Asked-Attempted-(Marked?0:1))+" reviewed without a mark.";}}
        internal RevisionRound(int topic,Random source)
        {
            Topic=topic;random=source;
            SubjectName=Topics[Topic];
            Next();
        }
        private RevisionRound(string subject, OfflineKnowledge.Card[] items,Random source)
        {
            Topic=-1;random=source;SubjectName=subject;cards=items;
            Next();
        }
        internal static RevisionRound Start(string subject,Random source)
        {
            string key=OfflineKnowledge.Key(subject).Trim();
            if(key.StartsWith("the ",StringComparison.Ordinal))key=key.Substring(4);
            int index=Subject(key);
            if(index>=0)return new RevisionRound(index,source);
            var items=OfflineKnowledge.Questions(key);
            return items.Length==0?null:new RevisionRound(subject,items,source);
        }
        internal static int Subject(string word)
        {
            switch(word)
            {
                case "mechanics":case "forces":case "mechanical engineering":return 1;
                case "electrical":case "electricity":case "electrical engineering":case "electronics":case "circuits":return 2;
                case "materials":case "materials science":case "stress and strain":return 3;
                case "workshop":case "maths":case "workshop maths":case "engineering maths":return 4;
                case "":case "mixed":case "engineering":case "mixed engineering":return 0;
                default:return -1;
            }
        }
        internal void Next()
        {
            Asked++;Feedback="";Marked=false;
            if(Trivia)
            {
                // Shuffle a finite deck as the round progresses. A small
                // subject won't repeat until all its questions have appeared.
                int pos=(Asked-1)%cards.Length;
                int pick=random.Next(pos,cards.Length);
                if(pos==0 && cards.Length>1 && cards[pick]==current)pick=(pick+1)%cards.Length;
                current=cards[pick];cards[pick]=cards[pos];cards[pos]=current;
                Prompt=current.Question;
                Working="The answer is "+current.Answer.TrimEnd('.')+".";
                string lead=Regex.Replace(current.Answer,@"^(?:the|a|an) ","",RegexOptions.IgnoreCase);
                Hint=lead.Length<2 ? "It’s a single character." :
                    "It starts with “"+lead.Substring(0,1)+"”.";
                return;
            }
            int k=Topic==0?random.Next(16):(Topic-1)*4+random.Next(4);
            if(k==previous)k=k/4*4+(k+1)%4;
            previous=k;
            int a=random.Next(2,10), b=random.Next(2,10), c=a*b;
            switch(k)
            {
                case 0:Set("A "+a+" kilogram trolley accelerates at "+b+" metres per second squared. What is the resultant force in newtons?",
                    "Multiply mass by acceleration.",c,"newtons","Force is mass times acceleration. "+a+" times "+b+" gives "+c+" newtons.");break;
                case 1:Set("A "+a+" newton force acts at right angles to a "+b+" metre lever. What is the moment in newton metres?",
                    "Use the perpendicular distance to the pivot.",c,"newton metres","Moment is force times perpendicular distance from the pivot. "+a+" newtons times "+b+" metres gives "+c+" newton metres.");break;
                case 2:Set("A "+a+" newton force moves a part "+b+" metres in the same direction. How many joules of work does it do?",
                    "Multiply force by distance along the force.",c,"joules","Work is force times distance. "+a+" times "+b+" gives "+c+" joules.");break;
                case 3:Set("A machine transfers "+c+" joules in "+a+" seconds. What is its average power in watts?",
                    "Power is energy transferred per second.",b,"watts","One watt is one joule per second. Divide "+c+" joules by "+a+" seconds to get "+b+" watts.");break;
                case 4:Set("A current of "+a+" amps flows through "+b+" ohms. What is the voltage in volts?",
                    "Use Ohm’s law.",c,"volts","Voltage is current times resistance. "+a+" times "+b+" gives "+c+" volts.");break;
                case 5:Set("There are "+c+" volts across a "+b+" ohm resistor. What current flows in amps?",
                    "Divide voltage by resistance.",a,"amps","Ohm’s law gives current as voltage divided by resistance. "+c+" volts divided by "+b+" ohms gives "+a+" amps.");break;
                case 6:Set("A DC motor draws "+b+" amps at "+a+" volts. What is the electrical input power in watts?",
                    "Use voltage and current, with no efficiency adjustment.",c,"watts","Input power is voltage times current. "+a+" times "+b+" gives "+c+" watts.");break;
                case 7:Set("A "+a+" ohm resistor and a "+b+" ohm resistor are in series. What is their combined resistance in ohms?",
                    "The same current flows through both.",a+b,"ohms","Series resistances add. "+a+" plus "+b+" is "+(a+b)+" ohms.");break;
                case 8:Set("A uniform bar carries "+c+" newtons of tension over "+a+" square millimetres. What is the average stress in megapascals?",
                    "One newton per square millimetre equals one megapascal.",b,"megapascals","Force divided by area is "+c+" divided by "+a+", or "+b+" megapascals.");break;
                case 9:Set("A sample weighs "+c+" grams and occupies "+a+" cubic centimetres. What is the density in grams per cubic centimetre?",
                    "Divide mass by volume.",b,"grams per cubic centimetre","Density is the mass in each unit of volume. "+c+" grams divided by "+a+" cubic centimetres gives "+b+" grams per cubic centimetre.");break;
                case 10:Set("A strip is originally 100 millimetres long. It stretches by "+a+" millimetres. What is its engineering strain as a percentage?",
                    "Divide extension by original length, then multiply by 100.",a,"percent","Strain compares the extension with the original length. "+a+" divided by 100, times 100, gives "+a+" percent.");break;
                case 11:Set("A "+a+" square millimetre section has an average normal stress of "+b+" megapascals. What is the axial force in newtons?",
                    "Multiply stress by area in consistent units.",c,"newtons","Each megapascal is one newton per square millimetre. "+b+" times "+a+" gives "+c+" newtons.");break;
                case 12:Set("A drawing uses a scale of one to "+a+". A line is "+b+" millimetres on paper. How long is the real part in millimetres?",
                    "The drawing is smaller than the real part.",c,"millimetres","Multiply the drawing length by the scale factor. "+b+" times "+a+" gives "+c+" millimetres.");break;
                case 13:Set("A wheel has a diameter of "+(a*2)+" millimetres. What is its radius in millimetres?",
                    "The diameter is twice the radius.",a,"millimetres","Two radii span the diameter. "+(a*2)+" divided by two gives "+a+" millimetres.");break;
                case 14:Set("A rectangular blank measures "+a+" by "+b+" centimetres. What is its area in square centimetres?",
                    "Multiply the two adjacent sides.",c,"square centimetres","Area is length times width. "+a+" centimetres times "+b+" centimetres gives "+c+" square centimetres.");break;
                default:Set("A "+c+" centimetre strip is divided into "+a+" equal lengths. Ignore the cut width. How many centimetres is each piece?",
                    "Divide the full length by the number of pieces.",b,"centimetres","The pieces are equal, so divide the full length by their count. "+c+" divided by "+a+" gives "+b+" centimetres per piece.");break;
            }
        }
        private void Set(string prompt,string hint,int number,string unit,string working)
        {
            // A generated dimension can begin with an eight.
            Prompt=Regex.Replace(prompt,@"\b[Aa] (?=8)",m=>m.Value[0]=='A'?"An ":"an ");
            Hint=hint;Answer=number;Unit=unit;Working=working;
        }
        // Match full units only. A sentence that starts with a number must
        // still reach ordinary chat, even while a question is waiting.
        private static string CanonicalUnit(string label)
        {
            switch(label.Replace("meter","metre").Replace("²","2").Replace("³","3"))
            {
                case "n":case "newton":case "newtons":return "newtons";
                case "v":case "volt":case "volts":return "volts";
                case "w":case "watt":case "watts":return "watts";
                case "nm":case "n m":case "n·m":case "newton-metre":case "newton-metres":
                case "newton metre":case "newton metres":case "newtons metres":return "newton metres";
                case "a":case "amp":case "amps":case "ampere":case "amperes":return "amps";
                case "ω":case "ohm":case "ohms":return "ohms";
                case "%":case "per cent":case "percent":return "percent";
                case "cm":case "centimetre":case "centimetres":return "centimetres";
                case "cm2":case "cm^2":case "cm squared":case "square centimetre":case "square centimetres":
                case "centimetre squared":case "centimetres squared":return "square centimetres";
                case "j":case "joule":case "joules":return "joules";
                case "mpa":case "megapascal":case "megapascals":case "mega pascal":case "mega pascals":
                case "n/mm2":case "newtons per square millimetre":return "megapascals";
                case "mm":case "millimetre":case "millimetres":return "millimetres";
                case "g/cm3":case "g/cm^3":case "gram per cubic centimetre":case "grams per cubic centimetre":
                case "grams per cubic centimetres":return "grams per cubic centimetre";
                default:return null;
            }
        }
        internal static bool QuizUnit(string unit){return unit=="" || CanonicalUnit(unit)!=null;}
        internal static bool Number(string text,out int value,out string unit)
        {
            text=text.Trim().ToLowerInvariant().Replace('’','\'').TrimEnd('!','?','.');
            text=Regex.Replace(text,@"^(?:i think |i'd say )?(?:(?:my |the )?answer (?:is )?|it is |it's |that is |that's )?","").Trim();
            text=Regex.Replace(text,@"^(\d+)(?=[a-zω%])","$1 ");
            value=0;unit="";
            if(text.Length<1 || text.Length>90)return false;
            var tokens=text.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            for(int j=Math.Min(2,tokens.Length);j>0;j--)
            {
                string candidate=String.Join(" ",tokens.Take(j));
                if(!LocalIntents.TrySpokenNumber(candidate,out value))continue;
                unit=String.Join(" ",tokens.Skip(j));
                return true;
            }
            return false;
        }
        internal bool MatchesUnit(string unit)
        {
            return unit=="" || CanonicalUnit(unit)==Unit;
        }
        private static string SpokenAnswer(string text)
        {
            text=Regex.Replace(OfflineKnowledge.Key(text).Trim(),@"^(?:i think |i'd say )?(?:(?:my |the )?answer (?:is )?|it is |it's |that is |that's )?(?:an? |the )?","").Trim();
            int value;string unit;
            if(Number(text,out value,out unit) && unit=="")return value.ToString(CultureInfo.InvariantCulture);
            return Regex.Replace(text.Replace(".",""),@"\s+"," ");
        }
        internal bool CorrectText(string response)
        {
            return Trivia && SpokenAnswer(response)==SpokenAnswer(current.Answer);
        }
        internal string Mark(string response,bool reveal)
        {
            if(Marked)return Feedback;
            if(Trivia)
            {
                if(!reveal && SpokenAnswer(response).Length==0)return "Say “My answer is” followed by your answer.";
                bool exact=!reveal && CorrectText(response);
                if(!reveal)Attempted++;
                if(exact)Scored++;
                Marked=true;
                return Feedback=(reveal?"":exact?"Correct. ":"I have a different answer. ")+Working;
            }
            if(reveal)Feedback="Here’s the working. "+Working;
            else
            {
                int actual;string unit;
                if(!Number(response,out actual,out unit))return "Give a number in "+Unit+", or ask for a hint.";
                if(!MatchesUnit(unit))return "Check the units. I’m looking for "+Unit+". Try that once more.";
                Attempted++;
                if(actual==Answer)Scored++;
                Feedback=(actual==Answer?"Correct. ":"Not quite. ")+Working;
            }
            Marked=true;return Feedback;
        }
    }
}
