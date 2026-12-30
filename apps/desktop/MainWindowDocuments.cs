using System;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool BrowseDocuments(string q,CommandSource source)
        {
            bool active=studio!=null && !studio.IsDisposed && !studio.Failed &&
                studio.Plan!=null && studio.Plan.Kind=="files";
            if(active && studio.DocumentAction(q))return true;
            var request=DocumentRequest.Parse(q);
            if(request==null)return false;
            if(settings==null || !request.Valid)
            {
                ShowState("Search for a simple, non-sensitive filename in a local project folder.");
                return true;
            }
            ++studioGeneration;
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Studio · local documents"));
            if(!active)
            {
                ShowStudio(new ScenePlan("files","Local files","On this PC   ·   Read only",
                    "Searches stay in this view",new string[0],
                    new[]{SceneAsset.Json("data",new {limit=12})},
                    new SceneBeat("Choose a folder","Search filenames on this PC.",60,speech:"")),source);
            }
            if(studio!=null && !studio.IsDisposed)
            {
                if(studio.WindowState==System.Windows.Forms.FormWindowState.Minimized)
                    studio.WindowState=System.Windows.Forms.FormWindowState.Normal;
                studio.RequestFiles(request);
            }
            return true;
        }
    }
}
