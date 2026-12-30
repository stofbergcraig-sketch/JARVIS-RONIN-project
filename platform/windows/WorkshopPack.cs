using System;
using System.IO;
using System.Linq;
using System.Text;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Platform
{
    internal static class WorkshopPack
    {
        private static readonly string[] Files={"assembly.json","verified.json","RONIN.FCStd","RONIN.step","RONIN.obj"};
        internal static readonly string[] Kinds={"bracket","pulley","gearbox"};

        internal static string Stamp(string folder)
        {
            var key=Path.GetFileName(folder)+":"+string.Concat(Files.Select(x=>EngineeringWorker.Digest(
                EngineeringWorker.CheckFile(Path.Combine(folder,x),32*1024*1024))));
            new PackRecord { Entries=new[]{key} }.Check();
            return key;
        }
        internal static StudioFile Reopen(string root,PackRecord saved,int index)
        {
            saved.Check();
            var path=Path.Combine(root,"Studio",saved.Entries[index].Substring(0,36));
            if(Stamp(path)!=saved.Entries[index])throw new InvalidDataException("Model changed since checkpoint.");
            var design=CadDesign.Make(Kinds[index]);
            var encoding=new UTF8Encoding(false,true);
            string data=File.ReadAllText(EngineeringWorker.CheckFile(Path.Combine(path,Files[0]),12*1024*1024),encoding);
            string proof=File.ReadAllText(EngineeringWorker.CheckFile(Path.Combine(path,Files[1]),2048),encoding);
            var model=CadDocument.Parse(data,proof,design);
            return new StudioFile(path,design,model.Show(design));
        }
    }
}
