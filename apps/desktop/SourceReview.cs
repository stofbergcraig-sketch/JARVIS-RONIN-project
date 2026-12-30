using System;
using System.Collections.Generic;
using System.Globalization;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // The web page supplies evidence only. It has no path to the command dispatcher.
    internal sealed class SourceReview
    {
        internal readonly Uri Link;
        internal readonly DateTime Captured;
        internal readonly string Excerpt;
        internal readonly decimal? Price, Delivery, Stars, Miles;
        internal readonly bool Unavailable, InStock;
        internal readonly string Specification;
        internal static string MenuSearch(string dish, string near)
        {
            dish = (dish ?? "").Trim();
            near = (near ?? "").Trim();
            if (dish.Length == 0 || near.Length == 0 || dish.Length > 100 || near.Length > 80) return null;
            return SiteWatch.Sites[3] + "search?q=" + Uri.EscapeDataString(dish + " restaurant menus near " + near);
        }
        private const string Amount = @"£\s*([0-9]{1,3}(?:,[0-9]{3}){1,2}|[0-9]{1,7})(\.[0-9]{1,2})?(?!\w|[.,]\d)";
        private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");
        internal static decimal? SinglePrice(string content)
        {
            if (String.IsNullOrWhiteSpace(content) || Regex.IsMatch(content,
                @"\b(?:save|from|was|up to|delivery|shipping|postage|discount|deposit)\s*:?\s*£|" +
                Amount + @"\s*(?:[/–-]|(?:a|per|each)\s+(?:day|week|month|year)|postage|off\b|delivery\b|shipping\b)", IgnoreCase))
                return null;
            decimal? single = null;
            int count = 0;
            foreach (Match m in Regex.Matches(content, Amount))
            {
                decimal value;
                if (!Decimal.TryParse(m.Groups[1].Value + m.Groups[2].Value, NumberStyles.Number, Uk, out value) ||
                    (single.HasValue && single.Value != value)) return null;
                single = value;
                count++;
            }
            // A second malformed amount must never make a different price look unique.
            return count == content.Count(c => c == '£') ? single : null;
        }

        private static decimal? Number(string content, string pattern)
        {
            var matches = Regex.Matches(content,pattern, IgnoreCase);
            decimal value;
            return matches.Count == 1 && Decimal.TryParse(matches[0].Groups[1].Value, NumberStyles.Number, Uk, out value) ? value : (decimal?)null;
        }

        internal SourceReview(Uri link, string source, DateTime now)
        {
            if (link == null || SiteWatch.Address(link.AbsoluteUri) == null || String.IsNullOrWhiteSpace(source) || source.Length > 1800)
                throw new ArgumentException("Select up to 1,800 characters on a public page.");
            Link = link;
            Captured = now;
            Excerpt = Regex.Replace(source, @"\s+", " ").Trim();
            var deliveries = Regex.Matches(Excerpt, @"\bfree (?:delivery|shipping)\b|\b(?:delivery|shipping)[: ]+(?:free\b|" + Amount + ")", IgnoreCase);
            if (deliveries.Count == 1 && !Regex.IsMatch(Excerpt,
                    @"\b(?:over|above|minimum|orders|eligible|members|selected|conditions|when|if|on purchases|from)\b|(?:delivery|shipping)\s+with\b", IgnoreCase))
            {
                var delivery = deliveries[0];
                Delivery = delivery.Value.Contains("£") ? SinglePrice(delivery.Value.Substring(delivery.Value.IndexOf('£'))) : 0m;
                Price = SinglePrice(Excerpt.Remove(delivery.Index, delivery.Length));
            }
            else Price = SinglePrice(Excerpt);
            Stars = Number(Excerpt, @"(?<![\d.])\b([0-5](?:\.\d{1,2})?)\s*(?:stars?\b|/\s*5\b|out of 5\b)");
            if (Stars > 5) Stars = null;
            Miles = Number(Excerpt, @"(?<![\d.])\b(\d{1,3}(?:\.\d{1,2})?)\s*(?:miles?|mi)\b");
            Unavailable = Regex.IsMatch(Excerpt, @"\b(sold out|out of stock|unavailable|not available|not in stock|temporarily closed|permanently closed|discontinued|pre-?order)\b", IgnoreCase);
            InStock = !Unavailable && Regex.IsMatch(Excerpt, @"\b(?:in stock|available now|ready to ship)\b", IgnoreCase);
            Specification = String.Join(", ", Regex.Matches(Excerpt,
                @"\b\d+(?:\.\d+)?\s*(?:TB|GB|MB|MHz|GHz|Hz|W|mAh|Wh|mm|cm|inch(?:es)?|kg)\b", IgnoreCase)
                .Cast<Match>().Select(m => Regex.Replace(m.Value, @"\s+", "").ToUpperInvariant().Replace("INCHES","INCH"))
                .Distinct().OrderBy(x=>x).Take(12));
        }

        private string Details()
        {
            var details = new List<string>();
            if (Unavailable) details.Add("Unavailable");
            if (Stars.HasValue) details.Add(Stars + "/5");
            if (Miles.HasValue) details.Add(Miles + " miles");
            if (Specification.Length > 0) details.Add(Specification);
            if (Price.HasValue)
            {
                if (!Unavailable) details.Add(InStock ? "In stock" : "Stock unconfirmed");
                details.Add(Price.Value.ToString("C2",Uk));
                details.Add(Delivery.HasValue ? "Delivery " + Delivery.Value.ToString("C2",Uk) + " · Total " +
                    (Price.Value + Delivery.Value).ToString("C2",Uk) : "Delivery unknown");
            }
            return details.Count == 0 ? "" : String.Join(" · ", details) + "\r\n";
        }

        internal static string Compare(IList<SourceReview> sources, string subject)
        {
            if (sources.Count < 2) return "Select text on at least two public pages and add each to this review.";
            var now = DateTime.Now;
            var terms = Regex.Replace(subject ?? "", @"\s+", " ").Split(';')
                .Select(t=>t.Trim()).Where(t=>t.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var key = terms.FirstOrDefault() ?? "";
            Func<SourceReview,string,bool> mentions = (x,term) =>
                Regex.IsMatch(x.Excerpt, @"(?<!\w)" + Regex.Escape(term) + @"(?!\w)", IgnoreCase);
            var eligible = sources.Where(x => key.Length > 0 && !x.Unavailable && x.Captured >= now.AddMinutes(-30) &&
                x.Captured <= now && mentions(x,key))
                .GroupBy(x => x.Link).Select(group => group.Last()).ToList();
            string answer = "No reliable ranking. Check the excerpts, especially availability and specification.";
            if (eligible.Count > 1 && terms.Count > 1)
            {
                var coverage = eligible.Select(item => new {
                    Index = sources.IndexOf(item) + 1,
                    Covered = terms.Skip(1).Where(t=>mentions(item,t)).ToList()
                }).OrderByDescending(item => item.Covered.Count).ToList();
                var leaders = coverage.Where(item => item.Covered.Count == coverage[0].Covered.Count);
                answer = (coverage[0].Covered.Count == 0 ? "None of the selected sources mentions the requested criteria." :
                    "For “" + key + "”, start with " + String.Join(" and ",leaders.Select(item => "[" + item.Index + "]")) +
                    ". These excerpts cover the most requested terms. A mention alone cannot confirm a claim.") +
                    "\r\n" + String.Join("\r\n",coverage.Select(item => "[" + item.Index + "] " +
                        item.Covered.Count + "/" + (terms.Count - 1) + " · " + String.Join(", ",item.Covered)));
            }
            else if (eligible.Count > 1 && eligible.All(x => x.Stars.HasValue && x.Miles.HasValue))
            {
                var top = eligible.OrderByDescending(x => x.Stars).ThenBy(x => x.Miles).First();
                answer = "Best listed rating, then shortest distance · [" + (1 + sources.IndexOf(top)) + "] " +
                    top.Stars + "/5, " + top.Miles + " miles. Confirm the menu before travelling.";
            }
            else if (eligible.Count > 1 && eligible.All(x => x.Price.HasValue && x.Delivery.HasValue))
            {
                if (eligible.Select(x=>x.Specification).Distinct().Count() > 1)
                    answer = "No reliable ranking. The specifications differ or are missing. Include the required size or capacity in Phrase.";
                else
                {
                    var cheapest = eligible.OrderByDescending(x => x.InStock).ThenBy(x => x.Price + x.Delivery).First();
                    answer = (cheapest.InStock ? "Lowest listed in-stock total" : "Lowest listed total") +
                        " · [" + (1 + sources.IndexOf(cheapest)) + "] " +
                        (cheapest.Price.Value + cheapest.Delivery.Value).ToString("C2", Uk) + " including delivery. Check the specification and stock.";
                }
            }
            else if (eligible.Count > 1 && eligible.All(x => !x.Price.HasValue && !x.Stars.HasValue))
            {
                answer = "Found “" + key + "” in " + eligible.Count + " sources. Add comparison terms to Phrase, e.g. “" +
                    key + "; warranty; repair”.";
            }
            if (key.Length == 0) answer += " Enter a shared product or dish in Phrase.";
            return answer + "\r\n\r\n" + String.Join("\r\n\r\n", sources.Select((x,i) =>
                "[" + (i+1) + "] " + x.Link.AbsoluteUri + "  ·  " + x.Captured.ToString("g", Uk) + "\r\n" +
                (x.Captured < now.AddMinutes(-30) ? "Older than 30 minutes. Recheck this listing. " : "") +
                x.Details() + x.Excerpt));
        }
    }

    internal sealed partial class SiteWatchWindow
    {
        private readonly List<SourceReview> sources = new List<SourceReview>();

        private void AddStudyTools(TableLayoutPanel grid, Color surface, Color ink)
        {
            var add = ActionButton("Add selection", surface, ink);
            var review = ActionButton("Compare sources", surface, ink);
            var reset = ActionButton("Clear", surface, ink);
            var menus = ActionButton("Find menus", surface, ink);
            var area = new TextBox { AccessibleName = "Town or postcode for menu search", MaxLength = 80,
                BackColor = surface, ForeColor = ink, Dock = DockStyle.Fill };
            menus.Enabled = true;
            menus.Click += delegate {
                if (monitor != null || !go.Enabled) { status.Text = "Finish the current watch before searching."; return; }
                var url = SourceReview.MenuSearch(phrase.Text, area.Text);
                if (url == null) { status.Text = "Enter a dish in Phrase and a town or postcode below."; return; }
                Offer(url,phrase.Text);
                status.Text = "Review the Google menu search above. Select Open to send the dish and area to Google.";
            };
            grid.RowCount = 7;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            grid.Controls.Add(add, 0, 5);
            grid.Controls.Add(Line("Phrase can also compare terms, e.g. Laptop; repair; warranty",ink),1,5);
            grid.Controls.Add(review,2,5);
            grid.Controls.Add(reset,3,5);
            grid.Controls.Add(menus,0,6);
            var place = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            place.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
            place.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            place.Controls.Add(Line("Near", ink),0,0);
            place.Controls.Add(area,1,0);
            grid.Controls.Add(place,1,6);
            add.Enabled = true;
            reset.Click += delegate {
                sources.Clear();
                review.Enabled = reset.Enabled = false;
                status.Text = "Source review cleared.";
            };
            add.Click += async delegate {
                if (!loaded || browser.CoreWebView2 == null) return;
                Uri link = browser.Source;
                int id = generation;
                try
                {
                    string json = await browser.ExecuteScriptAsync("String(window.getSelection()).slice(0,1801)");
                    if (IsDisposed || !loaded || id != generation || link != browser.Source) return;
                    var quote = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string>(json);
                    var source = new SourceReview(link,quote,DateTime.Now);
                    sources.RemoveAll(item => item.Link == link);
                    if (sources.Count >= 6) { status.Text = "Six sources saved. Clear this review to start another."; return; }
                    sources.Add(source);
                    reset.Enabled = true;
                    review.Enabled = sources.Count > 1;
                    status.Text = "Saved locally in this window · " + sources.Count + " sources. Add another page or compare.";
                }
                catch (ArgumentException e) { if (!IsDisposed) status.Text = e.Message; }
                catch (Exception) { if (!IsDisposed) status.Text = "Selection unavailable. Please try again on the loaded page."; }
            };
            review.Click += delegate { ShowEvidence("Source comparison · private session", SourceReview.Compare(sources, phrase.Text.Trim())); };
        }

        private void ShowEvidence(string title, string text)
        {
            using (var result = new Form { Text = title, Size = new Size(730,530),
                StartPosition = FormStartPosition.CenterParent, BackColor = address.BackColor, ForeColor = ForeColor })
            {
                var details = new TextBox { Multiline = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                    BackColor = address.BackColor, ForeColor = ForeColor, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = Font,
                    Text = text, AccessibleName = title };
                result.Padding = new Padding(18);
                result.Controls.Add(details);
                result.ShowDialog(this);
            }
        }
    }
}
