using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal static class CadLanguage
    {
        private const string Length=@"(?<value>[0-9]{1,4}(?:\.[0-9]{1,3})?)\s*(?<unit>mm|millimetres?|millimeters?|cm|centimetres?|centimeters?|inches|inch|in)\b";
        private const string Attribute=@"(?<field>plate thickness|bracket thickness|thickness|thick|hole diameter|holes?|bore diameter|bore|width|wide|length|long|depth|deep|height|tall|high|bolt spacing|spacing|apart|diameter|face width|gear face width)";
        private const string Metal=@"(?<metal>aluminium|aluminum|brass|copper|graphite|titanium)";
        private static readonly Regex Ctor=new Regex(
            @"\A(?:(?:show off|demonstrate|show me) your (?:engineering|cad) skills?(?:[, ]+(?:by |with |on )?)?)?"+
            @"(?:(?:make|create|build|design|generate|model|draw|show off|show me|give me|dissect|making|designing|demonstrating|present|open (?:the )?workshop (?:with|for)) (?:me )?)"+
            @"(?:an? |the )?(?:(?:new|editable|parametric|exploded|two[- ]stage|small|simple|3d|cad|freecad|mechanical|interactive) )*"+
            @"(?:"+Metal+@" )?(?<kind>wall[- ]?bracket|angle bracket|bracket|gear ?box|gear train|reduction gearbox|(?:porsche )?transmission|(?:flanged |belt )?pulley)\b(?<rest>.*)\z",RegexOptions.CultureInvariant);
        private static string Field(string attr)
        {
            switch(attr)
            {
                case "thick":case "thickness":case "plate thickness":case "bracket thickness":return "Thickness";
                case "high":case "height":case "tall":return "Height";
                case "long":case "length":case "deep":case "depth":return "Length";
                case "wide":case "width":return "Width";
                case "spacing":case "bolt spacing":case "apart":return "Spacing";
                case "hole":case "holes":case "hole diameter":return "Hole";
                case "bore":case "bore diameter":return "Bore";
                case "diameter":return "Diameter";
                case "gear face width":case "face width":return "FaceWidth";
                default:throw new InvalidDataException("Which dimension shall I change?");
            }
        }
        private static decimal Mm(Match m)
        {
            var n=decimal.Parse(m.Groups["value"].Value,CultureInfo.InvariantCulture);
            var unit=m.Groups["unit"].Value;
            return unit.StartsWith("c")?n*10:unit.StartsWith("i")?n*25.4m:n;
        }
        private static string Normal(string text)
        {
            var q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant().TrimEnd(' ','.','?','!'));
            // Spoken "Free CAD" belongs to the product name. Leaving "free"
            // in the tail makes a perfectly valid request look like a dimension.
            // Keep these spelling variants inside the design grammar.
            q=Regex.Replace(q,@"\bfree[ .-]*c[ .-]*a[ .-]*d\b","freecad");
            q=Regex.Replace(q,@"\bpully\b","pulley");
            return Regex.Replace(q,@"^(?:please )?(?:(?:can|could|will|would) you (?:please )?)?","");
        }
        // A possible speech error in a material or product name must never
        // start a build. Offer a validated, editable request for review instead.
        internal static string CapturedSuggestion(string text,CommandSource source)
        {
            if(source!=CommandSource.Voice || String.IsNullOrWhiteSpace(text) || text.Length>420)return null;
            string q=Normal(text);
            string suggestion=Regex.Replace(q,
                @"\A(?<start>(?:make|build|design|create) (?:an? )?(?:editable )?(?:wall bracket|bracket|gearbox|pulley)) in free card\z",
                "${start} in FreeCAD");
            if(q==suggestion)
                suggestion=Regex.Replace(q,
                    @"\A(?<start>(?:make|build|design|create) (?:an? )?(?:editable )?copper)[- ]belled pulley(?= with .*\d)",
                    "${start} belt pulley");
            if(q==suggestion)return null;
            bool branded;
            try
            {
                var proposal=Create(suggestion,out branded);
                return proposal==null || branded?null:Char.ToUpperInvariant(suggestion[0])+suggestion.Substring(1);
            }
            catch(InvalidDataException){return null;}
        }

        internal static CadDesign Create(string text,out bool branded)
        {
            branded=false;
            if(string.IsNullOrWhiteSpace(text)||text.Length>420)return null;
            var q=Normal(text);
            if(Regex.IsMatch(q,@"^(?:inspect|show|import|open|load|dissect) (?:this |my |the )?(?:attached )?(?:step|stp)(?: (?:file|model|assembly))?(?: in (?:the )?workshop)?$"))
                return CadDesign.Make("step");
            var match=Ctor.Match(q);
            if(!match.Success)return null;
            string name=match.Groups["kind"].Value;
            string tail=match.Groups["rest"].Value.Trim();
            if(name.EndsWith("pulley") && Regex.IsMatch(tail,@"^wheel\b") && !Regex.IsMatch(q,@"\b(?:editable|freecad|parametric)\b"))
                return null;
            if(name.EndsWith("pulley"))tail=Regex.Replace(tail,@"^wheel\b","").TrimStart();
            if(name.EndsWith("pulley")&&!Regex.IsMatch(Regex.Replace(q,@"\b3d\b",""),@"\b(?:show off|editable|flanged|freecad|workshop|parametric|dissect)\b|[0-9]",RegexOptions.CultureInvariant))
                return null; // retain the existing instant lathe demo
            if(Regex.IsMatch(tail,@"\b(?:online|website|research|find|search|price|manufacturer|instructions|photo|picture|in the internet)\b"))
                return null;
            branded=name.StartsWith("porsche ");
            var design=CadDesign.Make(name.EndsWith("bracket")?"bracket":name.EndsWith("pulley")?"pulley":"gearbox");
            if(match.Groups["metal"].Success)design=design.Material(match.Groups["metal"].Value);
            tail=Regex.Replace(tail,@"(?:[ ,]*(?:in (?:3d )?(?:freecad|cad|the workshop|blender)|(?:and )?(?:then )?explode (?:it|the parts|the assembly)|and reassemble (?:it|the assembly)|with fasteners|with bolts))+$","").Trim();
            if(tail!="")
            {
                tail=Regex.Replace(tail,@"^(?:(?:in (?:free)?cad |and )?(?:with |at |measuring |that is )?)","").Trim();
                var seen=new System.Collections.Generic.HashSet<string>();
                foreach(string segment in Regex.Split(tail,@"\s*(?:,\s*(?:and )?|\band\b)\s*"))
                {
                    string value=segment.Trim();
                    if(value=="")continue;
                    var bolts=Regex.Match(value,@"^(?<n>two|four|[0-9]) (?:bolts?|fasteners?)$");
                    var dim=Regex.Match(value,@"^(?:"+Length+@" (?:in )?"+Attribute+@"|(?:an? )?"+Attribute+@" (?:of |is )?"+Length+")$");
                    var material=Regex.Match(value,"^(?:made of |in )?"+Metal+"$");
                    if(material.Success){ design=design.Material(material.Groups["metal"].Value);continue; }
                    if(!bolts.Success && !dim.Success)
                        throw new InvalidDataException("I need the dimensions and units. Try “Make a bracket with 6 mm thickness, 8 mm holes and four bolts”.");
                    string key=bolts.Success?"Bolts":Field(dim.Groups["field"].Value);
                    if(!seen.Add(key))throw new InvalidDataException("You gave two values for "+CadDesign.Display(key)+". Which one should I use?");
                    decimal number=bolts.Success?(bolts.Groups["n"].Value=="two"?2:bolts.Groups["n"].Value=="four"?4:decimal.Parse(bolts.Groups["n"].Value)):Mm(dim);
                    design=design.With(key,number);
                }
            }
            design.Check();return design;
        }

        internal static CadDesign Edit(string text,CadDesign old)
        {
            if(old==null||old.Kind=="step"||text.Length>230)return null;
            string q=Normal(text);
            var metal=Regex.Match(q,@"^(?:make|change|set|switch) (?:this |that |the )?(?:material|housing|bracket|pulley|casing|finish|it|body|drum)(?: to| into)? "+Metal+"$");
            if(metal.Success)
            {
                if(Regex.IsMatch(q,@"\b(?:housing|casing)\b") && old.Kind!="gearbox" ||
                   Regex.IsMatch(q,@"\bbracket\b") && old.Kind!="bracket" ||
                   Regex.IsMatch(q,@"\b(?:pulley|drum)\b") && old.Kind!="pulley")
                    throw new InvalidDataException("That part isn't on the active "+old.Title.ToLowerInvariant()+". Which study should I use?");
                return old.Material(metal.Groups["metal"].Value);
            }
            var delta=Regex.Match(q,@"^(?:make|change) (?:this |that |the )?(?:bracket|plate|base|it|pulley|housing) (?:by )?"+Length+@" (?<op>thicker|thinner|longer|shorter|wider|taller)$");
            string field;
            decimal amount;
            if(delta.Success)
            {
                var op=delta.Groups["op"].Value;
                field=op=="taller"?"Height":op=="wider"?"Width":op=="longer"||op=="shorter"?"Length":"Thickness";
                if(!old.Dimensions.ContainsKey(field))throw new InvalidDataException("Which dimension? I can edit "+old.Details+".");
                amount=old.Dimensions[field]+Mm(delta)*(op=="thinner"||op=="shorter"?-1:1);
            }
            else
            {
                var spread=Regex.Match(q,@"^(?:move|space|set) (?:these |the |those )?(?:bolts|holes) (?:to )?"+Length+@" (?<by>further |farther |more )?apart$");
                var change=Regex.Match(q,@"^(?<verb>change|make|set|increase|reduce|decrease|raise|lower|widen) (?:that |this |the )?(?:(?:bracket|plate|mounting) )?"+Attribute+@" (?<by>by |to |to be )?"+Length+"$");
                if(spread.Success && old.Kind=="bracket")
                {
                    field="Spacing";amount=Mm(spread)+(spread.Groups["by"].Success?old.Dimensions[field]:0);
                }
                else if(change.Success)
                {
                    field=Field(change.Groups["field"].Value);
                    if(field=="Hole"&&old.Kind!="bracket")field="Bore";
                    if(!old.Dimensions.ContainsKey(field))throw new InvalidDataException("Which dimension? I can edit "+old.Details+".");
                    amount=Mm(change);
                    if(change.Groups["by"].Value=="by "){
                        var verb=change.Groups["verb"].Value;
                        if(verb=="set"||verb=="make"||verb=="change")throw new InvalidDataException("Increase or decrease it by that amount?");
                        amount=old.Dimensions[field]+amount*(verb=="reduce"||verb=="decrease"||verb=="lower"?-1:1);
                    }
                }
                else if(Regex.IsMatch(q,@"^(?:move|space|set) (?:these |the |those )?(?:bolts|holes)\b"))
                    throw new InvalidDataException("What centre-to-centre spacing would you like, in millimetres?");
                else if(Regex.IsMatch(q,@"^(?:make|change|set|increase|reduce|decrease) (?:the |this |that )?(?:bracket|hole|spacing|bore|plate|thickness|diameter|bolts?)\b"))
                    throw new InvalidDataException("Which dimension and unit? For instance, “Set the thickness to 8 mm”.");
                else return null;
            }
            var result=old.With(field,amount);result.Check();return result;
        }
    }
}
