using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private GeoJourney journey,placeQuestion;
        private DateTime placeAsked;
        private CancellationTokenSource weatherRead;

        private Place CurrentPin
        {
            get {
                if(journey==null || journey.Markers==null || studio==null || studio.IsDisposed || studio.Plan.Kind!="earth")return null;
                int index;
                var key=studio.Selected??"";
                if(key.StartsWith("pin",StringComparison.Ordinal)&&int.TryParse(key.Substring(3),out index)&&index>=0&&index<journey.Markers.Length)
                    return journey.Markers[index];
                return journey.From;
            }
        }
        private bool AtlasCommand(string text,string q,CommandSource input)
        {
            if(q.Length>240)return false;
            var current=CurrentPin;
            bool globe=studio!=null&&!studio.IsDisposed&&studio.Plan.Kind=="earth";
            if(globe)
            {
                if(Regex.IsMatch(q,@"^(?:show |show me |enable |turn on |hide |disable |turn off )?(?:the )?(?:day and night|day night|daylight|night side|terminator)(?: mode| view)?$"))
                {
                    studio.GlobeDaylight(!Regex.IsMatch(q,@"^(?:hide|turn off|disable)"));return true;
                }
                if((q=="how far is that" || q=="what is the distance" || q=="how far apart are they") && journey!=null && journey.To!=null)
                {
                    Append("You",text,ink);
                    ReportLocalReply(GeoJourney.Km(journey.From.Distance(journey.To))+" by great circle between "+
                        journey.From.Label+" and "+journey.To.Label+", assuming a spherical Earth.",input);return true;
                }
                if(Atlas.NamedCountry(q))q="globe "+q;
            }
            if(globe && studio.Ready)
            {
                if(q=="reset globe"||q=="reset the globe")return studio.Action("reset");
                if(q=="zoom in"||q=="zoom out"||q=="show the whole globe"||q=="fit globe")
                {
                    studio.Action("pause");studio.ControlScene(q=="zoom in"?"closer":q=="zoom out"?"further":"fit");return true;
                }
                if((q=="what time is it there"||q=="what's the local time"||q=="what time is it in that city")&&current!=null)
                {
                    var time=GeoJourney.Clock(current,DateTimeOffset.UtcNow);
                    ReportLocalReply(time.Length>0 ? "It's "+time+" in "+current.Name+".":"Choose a city for local time.",input);return true;
                }
                if(q=="highlight the destination"||q=="highlight the origin"||q=="follow the route")
                {
                    if(journey==null||journey.To==null){ShowState("Choose two places first.");return true;}
                    if(q=="follow the route"&&journey.Route)studio.Timeline.Seek(2,0,true);
                    else {studio.Action("pause");studio.ControlScene("pin",q=="highlight the origin"?"pin0":"pin1");}
                    return true;
                }
                if(q=="pause flight"||q=="pause the flight"||q=="pause the route")return studio.Action("pause");
                if(q=="resume flight"||q=="resume the flight"||q=="resume the route")return studio.Action("play");
                if(q=="stop flight"||q=="stop the flight"||q=="stop the route")return studio.Action("stop");
            }
            var previous=placeQuestion;
            placeQuestion=null;
            if(q=="cancel"||q=="stop"||q=="never mind")return false;
            GeoJourney request;
            try
            {
                request=previous!=null && (DateTime.UtcNow-placeAsked).TotalMinutes<2 && previous.Answer(q)?previous:GeoJourney.Parse(q,current);
            }
            catch(Exception ex)
            {
                if(!(ex is InvalidDataException||ex is IOException||ex is FormatException))throw;
                ReportLocalReply("The offline map index isn't available.",input);return true;
            }
            if(request==null)return false;
            Append("You",text,ink);
            if(!request.Ready)
            {
                if(request.Options!=null){placeQuestion=request;placeAsked=DateTime.UtcNow;}
                ReportLocalReply(request.Prompt,input);return true;
            }
            if(request.Weather && !request.From.City){ReportLocalReply("Which city do you want the weather for?",input);return true;}
            if(request.To!=null && request.To==request.From){ReportLocalReply("Those are the same place. Which other endpoint shall I use?",input);return true;}
            if(request.Live && !request.Route){ReportLocalReply("I don't have a live flight feed. I can draw a route between two airports.",input);return true;}
            PresentAtlas(request,input);
            return true;
        }
        private void CancelForecast()
        {
            var check=weatherRead;weatherRead=null;
            if(check!=null)check.Cancel();
        }
        private async void PresentAtlas(GeoJourney request,CommandSource source)
        {
            var generation=++studioGeneration;
            CancelForecast();
            ShowState(request.Route?"Plotting an illustrative great circle…":"Opening the offline atlas…");
            if(studio!=null && !studio.IsDisposed)studio.Action("pause");
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Studio · offline atlas"));
            try
            {
                var plan=await Task.Run(()=>request.Scene());
                if(closing||IsDisposed||generation!=studioGeneration)return;
                ShowStudio(plan,source);
                if(studio==null || studio.IsDisposed || studio.Plan!=plan)return;
                journey=request;
                studio.CountrySelected=code=>{
                    if (closing || IsDisposed || studio==null || studio.IsDisposed || studio.Plan!=plan) return;
                    var point=Atlas.Book.Countries.FirstOrDefault(p=>p.Code==code);
                    if(point!=null)PresentAtlas(new GeoJourney{Mode="country",From=point},CommandSource.Desktop);
                };
                Append(HermesTheme.AssistantName,plan.Beats[0].Caption,ink);
                if(!request.Weather)return;
                using(var cancel=new CancellationTokenSource())
                {
                    weatherRead=cancel;
                    try
                    {
                        var forecast=await BriefingSources.AtlasWeather(request.From.Latitude,request.From.Longitude,cancel.Token);
                        if(!closing && !IsDisposed && generation==studioGeneration && studio!=null && !studio.IsDisposed &&
                            studio.Plan==plan && !cancel.IsCancellationRequested)
                        {
                            studio.Weather(forecast);
                            ReportLocalReply(request.From.Name+" · "+forecast,source);
                        }
                    }
                    finally{if(weatherRead==cancel)weatherRead=null;}
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex)
            {
                if(!(ex is InvalidDataException||ex is IOException||ex is InvalidOperationException||ex is ArgumentException))throw;
                if(!closing&&!IsDisposed && generation==studioGeneration)ShowState("The local atlas couldn't open. Try another place.");
            }
        }
    }
}
