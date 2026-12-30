using System;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        // Only used with a built-in demo. The native worker never receives user
        // code, a free-form filename, or an attachment in the catalogue route.
        internal object StudyData(string title,bool surface)
        {
            var scale=Math.Max(Dimensions.X,Math.Max(Dimensions.Y,Dimensions.Z));
            Func<Vector3,float[]> xyz=v=>new[]{v.X,-v.Z,v.Y};
            return new {title,points=Original.Select(xyz).ToArray(),
                parts=Parts.Select((p,i)=>new {name=p.Name,travel=xyz(p.Offset*scale),
                    finish=FinishFor(p.Name),cover=Casing.IsMatch(p.Name),detail=DescribePiece(i,title,surface),
                    faces=p.Faces.Select(t=>new[]{t.A,t.B,t.C}).ToArray()}).ToArray()};
        }
    }
    internal static class WorkshopRequest
    {
        // Keep conversational expansions inside a Workshop request. A tool,
        // build verb and bounded subject must all be present before exporting.
        private const string Intro=@"^(?:(?:hey |yo )?ronin[, ]+)?(?:please |pls |plz )?(?:(?:can|could|will|would) (?:you|u|ya) (?:please |pls |plz )?)?";
        private const string Create=@"(?:make|create|build|design|generate|model|draw|craft|knock up|whip up|mock up|put together|show off|do) (?:me |us )?";
        private const string App=@"(?<tool>blender|(?:free[ .-]?)?c[ .-]?a[ .-]?d)";
        private const string Item=@"(?<object>(?:[a-z0-9× '-]|(?<=\d)\.(?=\d)){1,76}?)";
        private const string Separate=@"(?:explode (?:it|the assembly|the parts)|take it apart|pull it apart|break it apart|separate the parts|show (?:me )?(?:an |the )?exploded view)";
        private const string End=@"(?:[, ]+(?:mate|pls|plz|please|cheers|for me))?$";
        private static readonly Regex Tool=new Regex(Intro+
            @"(?:"+Create+Item+@"(?<split>[, ]+(?:and )?(?:then )?"+Separate+@")? (?:in|using|with|on|via) "+App+
            @"|(?:(?:in|using|with|on) "+App+@"[, ]+|use "+App+@" to )(?:please )?"+Create+Item+
            @"|"+Create+@"(?:an? )?(?:3d )?(?:model|assembly) (?:in|using|with|on) "+App+@" of "+Item+@")"+
            @"(?<split>[, ]+(?:and )?(?:then )?"+Separate+@")?"+End);
        private static readonly Regex Inspection=new Regex(Intro+
            @"(?:(?:show off|visuali[sz]e|show me (?:an? )?(?:interactive |3d )?(?:model|assembly) of|open (?:the )?workshop (?:with|for)) "+
            Item+@"(?: in (?:3d )?cad)?,? (?:and )?(?:then )?"+Separate+
            @"|(?:explode|take apart|disassemble|pull apart|show (?:me )?(?:an? |the )?(?:3d )?(?:exploded|disassembled) (?:view|model|assembly|diagram) of) "+Item+@")"+End);
        private static string Product(string words)
        {
            string name=Regex.Replace(words.Trim(),@"^(?:an? |the |some )?","");
            name=Regex.Replace(name,@"^(?:(?:exploded |interactive |3d )?(?:model|assembly|version|rendering|view|render|animation|design) (?:of|for) )(?:an? |the )?","");
            name=Regex.Replace(name,@"^(?:(?:3d (?!printer\b)|exploded |interactive |animated )){1,2}","");
            if(Regex.IsMatch(name,@"^(?:it\b|this\b|that\b|my |your |the current |our |current |previous |last |.*\b(?:delete|run|open|overwrite|replace|download|script|file|macro|website|send)\b)") &&
                !EngineeringModel.Demo.IsNamedSurface(name))return null;
            if(name.Length==0)return null;
            if(Regex.IsMatch(name,@"^(?:(?:something|anything|summat|summin|sumthing|smth|smthn|sumthin|something else)(?: (?:cool|interesting|complex|sick|impressive|random|mechanical|simple|clever))?|design|product|assembly|model)$"))name="gearbox";
            return name;
        }
        internal static bool Inspect(string q,out string item)
        {
            item=null;
            if(String.IsNullOrWhiteSpace(q)||q.Length>190)return false;
            var m=Inspection.Match(q);
            if(!m.Success)return false;
            if(Regex.IsMatch(m.Groups["object"].Value.Trim(),@"^(?:the |this )?(?:assembly|model|parts|it|view|scene|design|the parts|all parts)$"))return false;
            item=Product(m.Groups["object"].Value);
            return item!=null && item!="assembly" && item!="parts" && item!="model";
        }
        internal static bool ExportExample(string q,out bool blender)
        {
            blender=false;
            if(String.IsNullOrWhiteSpace(q)||q.Length>160)return false;
            var m=Regex.Match(q,Intro+@"(?:now )?(?:(?:save|make|export|build|create|model|do|put) (?:me )?"+
                @"(?:it|this|that|(?:the|this|that|the same) (?:one|model|assembly|object|design)) (?:in|to|using|as|with) "+App+
                @"|(?:create|save|export|make) (?:the |a |an |this )?(?<tool>blender )?(?:animation|blender project|blender file))"+
                @"(?:,? (?:and )?(?:then )?"+Separate+@")?"+End);
            if(!m.Success)return false;
            var app=Regex.Replace(m.Groups["tool"].Value,@"[ .-]","");
            blender=app==""||app=="blender";
            return blender||app=="freecad";
        }
        internal static bool Separates(string q)
        {
            return Regex.IsMatch(q,@"\b(?:exploded\b|"+Separate+@"\b)");
        }
        internal static bool Parse(string text,out string product,out string tool)
        {
            product=tool=null;
            if(string.IsNullOrWhiteSpace(text)||text.Length>190)return false;
            string q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant().TrimEnd(' ','.','!','?'));
            var m=Tool.Match(q);
            if(!m.Success)return false;
            product=Product(m.Groups["object"].Value);
            if(product==null)return false;
            tool=Regex.Replace(m.Groups["tool"].Value,@"[ .-]","");
            return true;
        }

        internal static CadDesign Native(string text,out bool branded,out bool blender)
        {
            string item,tool;
            branded=blender=false;
            if(!Parse(text,out item,out tool))return null;
            blender=tool=="blender";
            // An exact catalogue title exports the object shown in the picker.
            // Bare "pulley", "editable belt pulley" and dimensions still select
            // the original parametric design.
            if(item=="belt pulley" && tool!="cad")return CadDesign.Study(EngineeringModel.Demo.Make(item));
            var design=CadLanguage.Create("Make a "+item+" in FreeCAD",out branded);
            if(design!=null)return design;
            if(tool=="cad")return null; // keep immediate CAD demonstrations
            var demo=EngineeringModel.Demo.Make(item);
            return demo==null?null:CadDesign.Study(demo);
        }
    }
}
