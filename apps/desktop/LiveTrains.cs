using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Hermes.Core;

namespace Hermes.Desktop
{
    // Explicit, one-shot GB board queries. Never infer a location from personal data.
    internal sealed class LiveTrains
    {
        internal const string Help = "Which station? Try “Next trains from Brighton to London Victoria”. I check Trainiac online.";
        internal const string Unavailable = "I couldn't verify live departures. Please check National Rail.";
        private const string Impaired = "Live rail updates are unreliable at the moment. Check National Rail before travelling. For booked times only, ask for scheduled trains from your station.";
        private static readonly Regex Request = new Regex(
            @"^(?:(?:check|show|find|tell|give|look up|get)(?: me)? |when(?:'s| is| are) |what(?:'s| is| are| time is| time are) )?" +
            @"(?:the |my |any )?(?:next |live |upcoming |(?<schedule>scheduled) )?(?:trains?|train times|train departures|rail departures|departures)" +
            @"(?: (?:leaving )?(?:from|at) (?<from>.+?)(?: (?:to|towards|calling at) (?<to>.+))?| to (?<to>.+?)(?: from (?<from>.+))?)?$");
        private static readonly Regex Arrival = new Regex(
            @"^(?:when (?:will|do) i get to (?<to>.+?) on (?:the )?next train from (?<from>.+)|" +
            @"(?:when|what time) (?:does|will) (?:the )?next train from (?<from>.+?) (?:get to|arrive (?:at|in)) (?<to>.+))$");
        private static readonly Regex SpokenDeparture = new Regex(
            @"^(?:(?:tell me )?(?:when|what time)(?: does| will| is)? (?:the )?(?<route>(?:next )?train (?:from|to) .+?) (?:due to )?(?:leaves?|departs?|leaving|departing)|" +
            @"(?:which|what) platform (?:does|is|will|for) (?:the )?(?<route>(?:next )?train (?:from|to) .+?)(?: leave from| leaving from| depart from| departing from| on)?|" +
            @"is (?:the )?(?<route>(?:next )?train (?:from|to) .+?) (?:delayed|late|on time)|" +
            @"are there (?:any )?(?<route>trains (?:from|to) .+))$");
        private static readonly Regex Station = new Regex(@"^\p{L}[\p{L}' &()-]{0,52}\z");
        private static readonly Regex Extra = new Regex(@"\b(?:and|then|tomorrow|today|tonight|next|yesterday|from|after|before|at|to|or|my|the|send|open|email|please|via|this|morning|afternoon|evening)\b");
        internal readonly string Address;
        private readonly RailWindow window;
        private readonly bool badTimes;
        internal readonly bool NeedsOrigin;
        internal string Prompt {get{
            if(badTimes)return "Please give a valid time range within one day, such as 08:00 to 09:30.";
            if(NeedsOrigin)return "Which station for "+window.Span+"? Say “From Brighton to London Victoria”, for example. I'll check Trainiac.";
            return Help;
        }}
        private readonly bool filtered;
        private readonly bool scheduleOnly, wantsPlatform, wantsWait;
        private readonly bool upcomingOnly;
        private readonly string origin, destination;

        private LiveTrains(string from, string to, bool scheduled, bool platform, bool wait, RailWindow times, bool invalid, bool next)
        {
            scheduleOnly = scheduled;
            wantsPlatform = platform;
            wantsWait = wait;
            upcomingOnly = next || scheduled || wait || platform;
            window=times;
            badTimes=invalid;
            if(invalid)return;
            NeedsOrigin=times!=null && from.Length==0 && (to.Length==0 || Valid(to));
            if(NeedsOrigin){destination=to;return;}
            if (!Valid(from) || (to.Length > 0 && !Valid(to))) return;
            origin = from;
            destination = to;
            filtered = to.Length > 0;
            Address = "https://api.traini.ac/v1/departures/" + Uri.EscapeDataString(from)
                + (window==null?"?limit=6":"?limit=20"+window.Query)
                + (filtered ? "&calling_at=" + Uri.EscapeDataString(to) : "");
        }

        private static bool Valid(string value)
        {
            return Station.IsMatch(value) && !Extra.IsMatch(value) && !Regex.IsMatch(value,
                @"\b(?:please|between|until|till|through|delete|run|search|check|password|secret|private|token|key|close|show|copy|cancel|stop)\b");
        }

        internal LiveTrains FollowUp(string text)
        {
            if(!NeedsOrigin || String.IsNullOrWhiteSpace(text) || text.Length>155)return null;
            string q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).Replace('’','\'').ToLowerInvariant().TrimEnd('.','!','?'));
            if(!Regex.IsMatch(q,@"^(?:trains? )?from "))return null;
            var stations=Parse(q.StartsWith("from ")?"trains "+q:q);
            if(stations==null||stations.Address==null||stations.window!=null)return null;
            return new LiveTrains(stations.origin,stations.filtered ? stations.destination : destination,
                scheduleOnly,wantsPlatform,wantsWait,window,false,upcomingOnly);
        }

        internal static LiveTrains Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 220) return null;
            string phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).Replace('’','\'').ToLowerInvariant().TrimEnd('.','!','?'));
            phrase = Regex.Replace(phrase, @"^(?:(?:hey )?" + RoninIdentity.Key + @"[, ]+)?(?:please )?(?:(?:can|could|would) you (?:please )?)?", "");
            phrase = Regex.Replace(phrase, @"\bst\. ", "st ");
            // Whisper often punctuates the city and terminal as two clauses.
            // Keep arbitrary comma-separated text out of the online query.
            phrase = Regex.Replace(phrase, @"\b(london|manchester|birmingham|glasgow|edinburgh|bristol|liverpool|cardiff), (?=(?:victoria|euston|king'?s cross|waterloo|bridge|paddington|st pancras|charing cross|liverpool street|marylebone|piccadilly|new street|central|queen street|waverley|temple meads|lime street)\b)", "$1 ");
            phrase = Regex.Replace(phrase, @" (?:right )?now$", "");
            bool invalid;
            var times=RailWindow.Extract(ref phrase,out invalid);
            // Bare route requests need the word platform. Both stations still
            // pass through the same validation as an explicit train request.
            phrase = Regex.Replace(phrase, @"^(?:(?:what(?:'s| is)|which is|show me|tell me) )?(?:the )?next ([^,]+?) to ([^,]+?) (?:train )?platform$",
                "which platform for the next train from $1 to $2");
            phrase = Regex.Replace(phrase, @"^(?:(?:what(?:'s| is)|show me|tell me) )?(?:the )?platform for (?:the )?next (?:train )?(?:from )?([^,]+?) to ([^,]+?)$",
                "which platform for the next train from $1 to $2");
            bool platform = Regex.IsMatch(phrase, @"^(?:what|which) platform ");
            bool wait = Regex.IsMatch(phrase, @"^how (?:long|many minutes) (?:until|till|before) (?:(?:the|my) )?next train (?:from|to) ");
            if (wait) phrase = phrase.Substring(phrase.IndexOf("next train ",StringComparison.Ordinal));
            var spoken = SpokenDeparture.Match(phrase);
            if (spoken.Success) phrase = spoken.Groups["route"].Value;
            phrase = Regex.Replace(phrase, @"^(?:when|what time) (?:does|will) (?:the )?(?:next )?train to (.+?) (?:leave|depart from) (.+)$", "train from $2 to $1");
            var m = Arrival.Match(phrase);
            if (!m.Success) m = Request.Match(phrase);
            if (!m.Success || (times==null && !invalid && (phrase=="train" || phrase=="departures"))) return null;
            return new LiveTrains(m.Groups["from"].Value.Trim(), m.Groups["to"].Value.Trim(), m.Groups["schedule"].Success,
                platform,wait,times,invalid,Regex.IsMatch(phrase,@"\b(?:next|upcoming|live)\b"));
        }

        internal async Task<string> Fetch(CancellationToken token)
        {
            if (Address == null) return Prompt;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false,
                UseDefaultCredentials=false }) { MaxResponseContentBufferSize=524288 })
            {
                timeout.CancelAfter(6500);
                try
                {
                    using (var result = await client.GetAsync(Address,timeout.Token).ConfigureAwait(false))
                    {
                        if ((int)result.StatusCode == 429) return "Too many train requests. Try again in a minute.";
                        if (!result.IsSuccessStatusCode && (int)result.StatusCode != 400 && (int)result.StatusCode != 404) return Unavailable;
                        var json = await result.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return Format(json, DateTimeOffset.UtcNow);
                    }
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); return Unavailable; }
                catch (HttpRequestException) { return Unavailable; }
                catch (IOException) { return Unavailable; }
            }
        }

        // Read only board fields. Neither provider messages nor free-form delay explanations are spoken.
        private sealed class Row
        {
            public string type { get; set; }
            public string query { get; set; }
            public string name { get; set; }
            public string crs { get; set; }
            public string number { get; set; }
            public string source { get; set; }
            public string id { get; set; }
            public string condition { get; set; }
            public Row[] feeds { get; set; }
            public string service_class { get; set; }
            public string generated_at { get; set; }
            public string scheduled { get; set; }
            public string at { get; set; }
            public Row station { get; set; }
            public Row destination { get; set; }
            public Row departs { get; set; }
            public Row platform { get; set; }
            public Row estimate { get; set; }
            public Row time { get; set; }
            public Row error { get; set; }
            public Row live_data { get; set; }
            public Row[] data { get; set; }
            public Row[] calling_points { get; set; }
            public Row[] candidates { get; set; }
            public Row[] did_you_mean { get; set; }
            public Row request { get; set; }
            public Row calling_at { get; set; }
            public Row resolution { get; set; }
            public Row[] stations { get; set; }
            public bool advertised { get; set; }
        }

        private static bool Time(string value, out DateTimeOffset time)
        {
            time = default(DateTimeOffset);
            // A missing date or zone must never be inferred from the PC clock.
            return value != null && value.Length <= 35 &&
                Regex.IsMatch(value, @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)\z") &&
                DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out time);
        }

        private static readonly TimeZoneInfo Britain = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
        private static string Clock(DateTimeOffset value, DateTimeOffset now)
        {
            var local = TimeZoneInfo.ConvertTime(value, Britain);
            var today = TimeZoneInfo.ConvertTime(now, Britain).Date;
            return local.ToString("HH:mm",CultureInfo.InvariantCulture) + (local.Date == today ? "" :
                local.Date == today.AddDays(1) ? " tomorrow" : local.ToString(" d MMM",CultureInfo.InvariantCulture));
        }

        private static bool Named(Row place)
        {
            return place != null && place.name != null && Station.IsMatch(place.name);
        }

        private static HashSet<string> StationCodes(Row argument)
        {
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var resolved = argument == null ? null : argument.resolution;
            if (resolved == null) return codes;
            if (!string.IsNullOrEmpty(resolved.crs)) codes.Add(resolved.crs);
            if (resolved.stations != null)
                foreach (var station in resolved.stations)
                    if (station != null && !string.IsNullOrEmpty(station.crs)) codes.Add(station.crs);
            return codes;
        }

        private static bool MatchesStation(Row place, string requested, HashSet<string> codes)
        {
            if (!Named(place)) return false;
            if (codes.Count > 0) return codes.Contains(place.crs);
            return string.Equals(requested,place.crs,StringComparison.OrdinalIgnoreCase) ||
                string.Equals(place.name.Replace("'",""),requested.Replace("'",""),StringComparison.OrdinalIgnoreCase);
        }

        internal string Format(string json, DateTimeOffset now)
        {
            Row board;
            try { board = new JavaScriptSerializer { MaxJsonLength=524288, RecursionLimit=16 }.Deserialize<Row>(json); }
            catch (Exception e)
            {
                if (!(e is ArgumentException || e is InvalidOperationException || e is FormatException ||
                    e is OverflowException || e is InvalidCastException || e is System.Reflection.TargetInvocationException)) throw;
                return Unavailable;
            }
            if (board == null || Address == null) return Unavailable;
            if (board.type=="error" && board.error != null)
            {
                var choices = board.error.candidates ?? board.error.did_you_mean ?? new Row[0];
                var names = choices.Where(Named).Select(s=>s.name).Take(3).ToArray();
                if (names.Length != 0) return "Which station did you mean? " + string.Join(" or ",names) + "?";
                if (board.error.type=="station_not_found" || board.error.type=="station_ambiguous")
                    return "I couldn't identify the station. Try its full name or three-letter code.";
                if (board.error.type=="same_station") return "Please give me two different stations.";
                return Unavailable;
            }
            DateTimeOffset generated;
            if (board.type!="ok" || board.data==null || !Time(board.generated_at,out generated) ||
                Math.Abs((now-generated).TotalMinutes)>3) return Unavailable;
            // TRUST reports actual movements. Darwin forecasts are separate.
            // Only a known TRUST delay can permit a forecast-only board.
            var health = board.live_data;
            bool forecastOnly = !scheduleOnly && health!=null && health.type=="impaired" &&
                health.feeds!=null && health.feeds.Length==1 && health.feeds[0]!=null &&
                health.feeds[0].id=="trust" && health.feeds[0].condition=="behind";
            if (!scheduleOnly && !forecastOnly && (health==null || health.type!="arriving")) return Impaired;
            var from = board.request == null ? null : board.request.station;
            var to = board.request == null ? null : board.request.calling_at;
            if ((from != null && from.query != null && !origin.Equals(from.query,StringComparison.OrdinalIgnoreCase)) ||
                (to != null && (!filtered || (to.query != null && !destination.Equals(to.query,StringComparison.OrdinalIgnoreCase)))))
                return Unavailable;
            var origins = StationCodes(from);
            var destinations = StationCodes(to);
            var lines = new List<string>();
            var departed = new List<string>();
            foreach(var train in board.data)
            {
                if (train==null || !train.advertised || train.service_class!="passenger" ||
                    !MatchesStation(train.station,origin,origins) || !Named(train.destination)) continue;
                var d = train.departs;
                DateTimeOffset booked, expected = default(DateTimeOffset);
                if (d==null || d.estimate==null || !Time(d.scheduled,out booked)) continue;
                if(window!=null && !window.Contains(TimeZoneInfo.ConvertTime(booked,Britain).DateTime,
                    TimeZoneInfo.ConvertTime(now,Britain).Date))continue;
                var status = d.estimate.type;
                bool cancelled = status=="cancelled";
                if (status=="actual" && (window==null || upcomingOnly)) continue;
                if (forecastOnly && (status!="forecast" || d.estimate.source!="darwin")) continue;
                Row calling = null;
                if (filtered)
                {
                    var stops = train.calling_points;
                    if (stops != null) calling = stops.FirstOrDefault(p=>p!=null && p.time!=null &&
                        p.time.estimate!=null && (cancelled || p.time.estimate.type!="cancelled") &&
                        MatchesStation(p.station,destination,destinations));
                    if (calling == null) continue;
                }
                string line = Clock(booked,now)+" from "+train.station.name+" to "+train.destination.name;
                if (calling != null && train.destination.name != calling.station.name)
                    line += " calling at " + calling.station.name;
                // A bounded UK board can include journeys that have already
                // left. Only report a confirmed movement in the past tense.
                // Keep it separate from platform advice or the next train.
                if(status=="actual")
                {
                    DateTimeOffset left;
                    if(Time(d.estimate.at,out left) && left<=now && Math.Abs((booked-left).TotalHours)<12)
                        departed.Add(line+" left at "+Clock(left,now)+".");
                    continue;
                }
                if (scheduleOnly)
                {
                    if (cancelled || booked<now) continue;
                    DateTimeOffset stop;
                    if (calling!=null && Time(calling.time.scheduled,out stop) &&
                        stop>booked && stop-booked<TimeSpan.FromDays(1))
                        line += ". Scheduled at "+calling.station.name+" at "+Clock(stop,now);
                    lines.Add(line+".");
                    if (lines.Count==3) break;
                    continue;
                }
                if (booked<now && status=="no_information") continue;
                if (cancelled) line += ", cancelled";
                else if (status=="delayed_no_estimate") line += ", delayed, no estimate yet";
                else if (status=="no_information") line += ", scheduled only";
                else if (status=="forecast" && Time(d.estimate.at,out expected))
                {
                    if (expected < (forecastOnly ? now : now.AddSeconds(-30))) continue;
                    line += forecastOnly ? (expected==booked ? ", forecast to leave as scheduled" : ", forecast for "+Clock(expected,now)) :
                        d.estimate.source=="live_report" ? ", estimated at "+Clock(expected,now)+" from the last report" :
                        expected==booked ? ", on time" : ", expected at "+Clock(expected,now);
                    if (wantsWait)
                    {
                        int minutes = (int)Math.Floor((expected-now).TotalMinutes);
                        line += minutes<1 ? ", due now" : minutes==1 ? ", in about a minute" :
                            ", in about " + minutes + " minutes";
                    }
                }
                else continue;
                var pform = train.platform;
                if (!forecastOnly && !cancelled && pform!=null && pform.type=="known" && Regex.IsMatch(pform.number??"", @"^[0-9A-Za-z]{1,5}\z"))
                    line += (pform.source=="actual" ? ", platform " : pform.source=="forecast" ? ", expected platform " :
                        ", unconfirmed platform ") + pform.number;
                else if (wantsPlatform && !cancelled) line += ", no verified platform";
                if (calling!=null && !cancelled)
                {
                    DateTimeOffset arrival;
                    var estimate = calling.time.estimate;
                    if (status=="forecast" && estimate.type=="forecast" && (!forecastOnly || estimate.source=="darwin") && Time(estimate.at,out arrival) &&
                        arrival>expected && arrival-expected<TimeSpan.FromDays(1))
                        line += ". Due at "+calling.station.name+" at "+Clock(arrival,now);
                    else line += ". No live arrival estimate";
                }
                lines.Add(line+".");
                if(lines.Count==3) break;
            }
            if (forecastOnly && lines.Count==0) return Impaired;
            if (lines.Count==0 && departed.Count>0)lines.AddRange(departed.Take(3));
            var fromName = from != null && Named(from.resolution) ? from.resolution.name : origin;
            var toName = to != null && Named(to.resolution) ? to.resolution.name : destination;
            var check="\nTrainiac, checked at "+Clock(generated,now)+" on "+
                TimeZoneInfo.ConvertTime(generated,Britain).ToString("ddd d MMM",CultureInfo.GetCultureInfo("en-GB"))+" UK time.";
            if (window!=null && lines.Count==0)
                return "No verified departures on this board for "+window.Span+". Check National Rail for alternatives."+check;
            if (lines.Count==0 && board.data.Length>0) return "I couldn't verify a suitable departure. Check National Rail for alternatives.";
            if (forecastOnly) lines.Insert(0,"National Rail forecasts only. Movement reports are delayed, so check for cancellations before travelling.");
            return (window==null?"":"Departures from "+window.Span+" UK time, up to three results.\n")+
                (scheduleOnly ? "Timetable only. Check for changes and cancellations before travelling.\n" : "")+
                (lines.Count==0 ? "No direct departures on this board"+(filtered ? " from "+fromName+" to "+toName : "")+
                    ". Check National Rail for alternatives and service changes." : string.Join("\n",lines))+
                check;
        }
    }
}
