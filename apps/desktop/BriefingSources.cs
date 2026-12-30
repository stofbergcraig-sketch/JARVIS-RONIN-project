using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;
using Hermes.Storage;

namespace Hermes.Desktop
{
    // Only explicit briefing preferences enable these fixed, read-only public endpoints.
    internal static class BriefingSources
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        internal static async Task<string> Extras(BriefingSettings prefs, CancellationToken cancel)
        {
            bool weather = !String.IsNullOrWhiteSpace(prefs.Town);
            if (!weather && !prefs.Headlines) return "";
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
                UseDefaultCredentials = false }) { MaxResponseContentBufferSize = 131072 })
            {
                lifetime.CancelAfter(4500);
                var tasks = new List<Task<string>>();
                if (weather) tasks.Add(Read(http, prefs.Town, lifetime.Token));
                if (prefs.Headlines) tasks.Add(Read(http, null, lifetime.Token));
                var results = await Task.WhenAll(tasks).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                return " " + String.Join(" ", results);
            }
        }

        private static async Task<string> Get(HttpClient client, string url, CancellationToken token)
        {
            using (var response = await client.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        internal static string TownSearch(string town)
        {
            // "UK" isn't the ISO country code that the geocoder expects. Keep
            // an explicit region such as England, but disambiguate the country.
            string place=town.Trim();
            var suffix=Regex.Match(place,@"(?:,\s*|\s+)(uk|gb|great britain|united kingdom|england|scotland|wales|northern ireland)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if(suffix.Success && suffix.Index>0)
            {
                var region=suffix.Groups[1].Value;
                place=place.Substring(0,suffix.Index).TrimEnd(' ',',');
                if(Regex.IsMatch(region,@"^(?:england|scotland|wales|northern ireland)$",RegexOptions.IgnoreCase))
                    place+=", "+region;
            }
            return "https://geocoding-api.open-meteo.com/v1/search?count=1&language=en&name="+
                Uri.EscapeDataString(place)+(suffix.Success && suffix.Index>0?"&countryCode=GB":"");
        }

        private static async Task<string> Read(HttpClient client, string town, CancellationToken token)
        {
            try
            {
                if (town == null)
                    return Headlines(await Get(client, "https://feeds.bbci.co.uk/news/rss.xml", token).ConfigureAwait(false));
                string location = await Get(client,TownSearch(town),token).ConfigureAwait(false);
                return await Forecast(location, url => Get(client, url, token)).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (!(e is HttpRequestException || e is OperationCanceledException || e is IOException || e is InvalidDataException ||
                    e is XmlException || e is InvalidOperationException || e is ArgumentException ||
                    e is FormatException || e is OverflowException || e is InvalidCastException)) throw;
                return town == null ? "BBC News is unavailable." : "The forecast is unavailable.";
            }
        }

        private static IDictionary<string, object> Parse(string json)
        {
            var result = new JavaScriptSerializer { RecursionLimit = 12, MaxJsonLength = 131072 }
                .DeserializeObject(json) as IDictionary<string, object>;
            if (result == null) throw new InvalidDataException();
            return result;
        }

        private static object Value(IDictionary<string, object> row, string name, bool first = false)
        {
            object value;
            if (row != null && row.TryGetValue(name, out value) && value != null)
            {
                if (!first) return value;
                var array = value as IList;
                if (array != null && array.Count != 0 && array[0] != null) return array[0];
            }
            throw new InvalidDataException();
        }

        private static double Number(object input, int min, int max)
        {
            if (!(input is int || input is decimal || input is double || input is long)) throw new InvalidDataException();
            double n = Convert.ToDouble(input, Invariant);
            if (Double.IsNaN(n) || n < min || n > max) throw new InvalidDataException();
            return n;
        }

        internal static async Task<string> Forecast(string location, Func<string, Task<string>> fetch)
        {
            var root = Parse(location);
            if (!root.ContainsKey("results")) return "I couldn't find that town. Add a country in briefing settings.";
            var place = Value(root, "results", true) as IDictionary<string, object>;
            var name = Value(place, "name") as string;
            var country = Value(place, "country") as string;
            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(country) ||
                name.Length + country.Length > 120 || (name + country).Any(char.IsControl))
                throw new InvalidDataException();
            string url = String.Format(Invariant, "https://api.open-meteo.com/v1/forecast?latitude={0:0.###}&longitude={1:0.###}" +
                "&daily=temperature_2m_max,precipitation_probability_max&timezone=auto&forecast_days=1",
                Number(Value(place, "latitude"), -90, 90), Number(Value(place, "longitude"), -180, 180));
            var bulletin = Parse(await fetch(url).ConfigureAwait(false));
            var day = Value(bulletin, "daily") as IDictionary<string, object>;
            // A saved town can be on the other side of midnight from the PC.
            // Check the provider’s local day before describing a forecast as today's.
            var offset = Number(Value(bulletin,"utc_offset_seconds"), -43200, 50400);
            DateTime date;
            if (!DateTime.TryParseExact(Value(day,"time",true) as string, "yyyy-MM-dd", Invariant, DateTimeStyles.None, out date) ||
                date != DateTime.UtcNow.AddSeconds(offset).Date)
                return "Open-Meteo did not provide today's forecast for " + name + ".";
            double high = Number(Value(day,"temperature_2m_max",true),-95,65);
            double probability = Number(Value(day,"precipitation_probability_max",true),0,100);
            return String.Format(Invariant, "Open-Meteo forecasts a high of {0:0} degrees Celsius in {1}, {2}, on {4:dddd d MMMM}, with up to a {3:0}% chance of precipitation.",
                high, name, country, probability, date);
        }

        private static readonly object weatherGate=new object();
        private static readonly Dictionary<string,Tuple<DateTime,string>> cityWeather=new Dictionary<string,Tuple<DateTime,string>>();
        private static DateTime weatherNext;
        // The globe supplies public city centroids only. No IP geolocation or
        // automatic polling. Cache for five minutes and honour provider limits.
        internal static async Task<string> AtlasWeather(double latitude,double longitude,CancellationToken cancel)
        {
            if(!(latitude>=-90&&latitude<=90&&longitude>=-180&&longitude<=180))throw new ArgumentException("Invalid coordinates.");
            cancel.ThrowIfCancellationRequested();
            string key=String.Format(Invariant,"latitude={0:0.00}&longitude={1:0.00}",latitude,longitude);
            lock(weatherGate)
            {
                Tuple<DateTime,string> cached;
                if(cityWeather.TryGetValue(key,out cached) && (DateTime.UtcNow-cached.Item1).TotalMinutes<5)return cached.Item2;
                if(DateTime.UtcNow<weatherNext)return "Open-Meteo is on a short pause. Try again later.";
                weatherNext=DateTime.UtcNow.AddSeconds(10);
            }
            try
            {
                using(var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false})
                    { MaxResponseContentBufferSize=65536,Timeout=TimeSpan.FromSeconds(6)})
                {
                    var url="https://api.open-meteo.com/v1/forecast?"+key+"&current=temperature_2m,wind_speed_10m,weather_code&timezone=GMT&forecast_days=1";
                    using(var response=await http.GetAsync(url,cancel).ConfigureAwait(false))
                    {
                        if((int)response.StatusCode==429){
                            lock(weatherGate)weatherNext=DateTime.UtcNow.AddHours(1);
                            return "Open-Meteo has reached its request limit. Try later.";
                        }
                        response.EnsureSuccessStatusCode();
                        var result=ReadWeather(await response.Content.ReadAsStringAsync().ConfigureAwait(false),DateTime.UtcNow);
                        lock(weatherGate){
                            if(cityWeather.Count>=32)cityWeather.Clear();
                            cityWeather[key]=Tuple.Create(DateTime.UtcNow,result);
                        }
                        return result;
                    }
                }
            }
            catch(Exception ex)
            {
                cancel.ThrowIfCancellationRequested();
                if(!(ex is OperationCanceledException||ex is InvalidDataException||ex is HttpRequestException||
                    ex is IOException||ex is FormatException||ex is InvalidOperationException||ex is ArgumentException||ex is OverflowException))throw;
                return "Current weather is unavailable. The offline map still works.";
            }
        }

        internal static string ReadWeather(string json,DateTime utc)
        {
            var doc=Parse(json);
            var values=Value(doc,"current") as IDictionary<string,object>;
            var units=Value(doc,"current_units") as IDictionary<string,object>;
            if(Number(Value(doc,"utc_offset_seconds"),0,0)!=0 || (Value(units,"temperature_2m") as string)!="°C" ||
                (Value(units,"wind_speed_10m") as string)!="km/h")throw new InvalidDataException();
            var ts=DateTime.ParseExact(Value(values,"time") as string,"yyyy-MM-dd'T'HH:mm",Invariant,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
            if(ts>utc.AddMinutes(20)||ts<utc.AddHours(-2))return "Open-Meteo did not provide a current reading.";
            var air=Number(Value(values,"temperature_2m"),-95,65);
            var wind=Number(Value(values,"wind_speed_10m"),0,500);
            var code=Number(Value(values,"weather_code"),0,99);
            string sky=code==0?"clear sky":code==1?"mainly clear":code==2?"partly cloudy":code==3?"overcast":
                code==45||code==48?"fog":code>=51&&code<=57?"drizzle":code>=61&&code<=67?"rain":
                code>=71&&code<=77?"snow":code>=80&&code<=82?"rain showers":code==85||code==86?"snow showers":
                code>=95?"thunderstorms":"sky condition unavailable";
            return String.Format(Invariant,"{0:0.#} °C, {1}. Wind {2:0} km/h. Open-Meteo model · {3:HH:mm} UTC.",air,sky,wind,ts);
        }

        internal static string Headlines(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 131072 }))
                doc.Load(reader);
            var titles = doc.SelectNodes("/rss/channel/item/title").Cast<XmlNode>()
                .Select(t => Regex.Replace(t.InnerText, @"\s+", " ").Trim())
                .Where(t => t.Length > 0 && t.Length <= 150 && t.IndexOfAny(new[] { '<', '>' }) < 0)
                .Take(2).ToArray();
            if (titles.Length == 0) throw new InvalidDataException();
            return "From BBC News. " + String.Join(". ", titles) + ".";
        }
    }
}
