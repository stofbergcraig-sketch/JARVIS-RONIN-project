using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // One WebView process tree. Inactive research tabs retain only the public URL
    // and the review subject. A deliberate tab switch reloads its public page.
    internal sealed partial class SiteWatchWindow
    {
        private sealed class ResearchPage
        {
            internal string Url, Subject;
            public override string ToString()
            {
                var uri = SiteWatch.Address(Url ?? "");
                return uri == null ? "New tab" : uri.GetLeftPart(UriPartial.Path);
            }
        }

        private readonly ComboBox researchTabs = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Research tabs. Switching reloads a public page.", Dock = DockStyle.Fill };
        private readonly ComboBox pageLinks = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Choose a link to review before opening", Dock = DockStyle.Fill };
        private readonly List<string> linkUrls = new List<string>();
        private ResearchPage activePage;
        private bool changingTab;

        private void AddNavigation(TableLayoutPanel grid, Color surface, Color ink)
        {
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 6, Margin = Padding.Empty };
            foreach (int width in new[] { 0, 84, 77, 110, 0, 96 })
                bar.ColumnStyles.Add(width == 0 ? new ColumnStyle(SizeType.Percent, 50) : new ColumnStyle(SizeType.Absolute,width));
            var add = ActionButton("New tab",surface,ink);
            var close = ActionButton("Close",surface,ink);
            var discover = ActionButton("Page links",surface,ink);
            var shop = ActionButton("Find offers",surface,ink);
            add.Name = "NewResearchTab";
            close.Name = "CloseResearchTab";
            discover.Name = "FindPageLinks";
            shop.Name = "FindOffers";
            shop.Enabled = discover.Enabled = add.Enabled = true;
            researchTabs.BackColor = pageLinks.BackColor = surface;
            researchTabs.ForeColor = pageLinks.ForeColor = ink;
            researchTabs.DropDownWidth = pageLinks.DropDownWidth = 460;
            HermesTheme.StyleChoice(researchTabs);
            HermesTheme.StyleChoice(pageLinks);
            bar.Controls.Add(researchTabs,0,0);
            bar.Controls.Add(add,1,0);
            bar.Controls.Add(close,2,0);
            bar.Controls.Add(discover,3,0);
            bar.Controls.Add(pageLinks,4,0);
            bar.Controls.Add(shop,5,0);
            grid.RowCount = 8;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            grid.Controls.Add(bar,0,7);
            grid.SetColumnSpan(bar,4);
            activePage = new ResearchPage();
            researchTabs.Items.Add(activePage);
            researchTabs.SelectedIndex = 0;
            Func<bool> available = () => {
                if (monitor == null && go.Enabled) return true;
                status.Text = "Finish this watch or wait for the browser before switching pages.";
                return false;
            };
            add.Click += delegate {
                if (!available()) return;
                if (researchTabs.Items.Count >= 4) { status.Text = "Close a tab before opening another."; return; }
                researchTabs.SelectedIndex = researchTabs.Items.Add(new ResearchPage());
            };
            close.Click += delegate {
                if (!available() || researchTabs.Items.Count < 2) return;
                var old = activePage;
                researchTabs.SelectedIndex = researchTabs.SelectedIndex == 0 ? 1 : researchTabs.SelectedIndex - 1;
                researchTabs.Items.Remove(old);
                close.Enabled = researchTabs.Items.Count > 1;
            };
            researchTabs.SelectedIndexChanged += delegate {
                var candidate = researchTabs.SelectedItem as ResearchPage;
                if (changingTab || candidate == activePage || candidate == null) return;
                if (!available())
                {
                    changingTab = true;
                    researchTabs.SelectedItem = activePage;
                    changingTab = false;
                    return;
                }
                activePage.Subject = phrase.Text;
                activePage = candidate;
                close.Enabled = researchTabs.Items.Count > 1;
                Offer(candidate.Url ?? "", candidate.Subject ?? phrase.Text);
                if (!String.IsNullOrEmpty(candidate.Url)) go.PerformClick();
                else status.Text = "New tab. Paste a public URL or search for a dish or product. Other tabs reload when selected.";
            };
            shop.Click += delegate {
                if (!available()) return;
                var query = phrase.Text.Trim();
                if (query.Length == 0) { status.Text = "Enter a product and specification in Phrase first."; return; }
                Offer(SiteWatch.Sites[3] + "search?q=" + Uri.EscapeDataString(query + " UK price delivery in stock"),query);
                status.Text = "Review the product search above. Select Open to send it to Google.";
            };
            discover.Click += async delegate {
                if (!available() || !loaded) { status.Text = "Open a public page and finish any active watch first."; return; }
                var id = generation;
                var original = browser.Source;
                try
                {
                    string json = await browser.ExecuteScriptAsync(@"(()=>Array.from(document.links).slice(0,300)
                        .filter(a=>a.getClientRects().length && a.innerText.trim() && !a.download && a.href.length<=2048)
                        .slice(0,60).map(a=>[a.innerText.slice(0,96),a.href]))()");
                    if (IsDisposed || generation != id || !loaded || monitor != null || browser.Source != original) return;
                    ClearPageLinks();
                    foreach (var pair in new JavaScriptSerializer().Deserialize<string[][]>(json) ?? new string[0][])
                    {
                        if (pair == null || pair.Length != 2 || String.IsNullOrWhiteSpace(pair[0]) ||
                            String.IsNullOrWhiteSpace(pair[1]) || !pair[1].StartsWith("https://",StringComparison.OrdinalIgnoreCase)) continue;
                        var url = SiteWatch.Address(pair[1]);
                        if (url == null || linkUrls.Contains(url.AbsoluteUri)) continue;
                        var name = Regex.Replace(pair[0], @"[\s\p{Cf}]+", " ").Trim();
                        linkUrls.Add(url.AbsoluteUri);
                        pageLinks.Items.Add(url.IdnHost + " · " + name);
                    }
                    status.Text = pageLinks.Items.Count == 0 ? "No readable HTTPS menu links found." :
                        "Choose a link beside Page links, review its address and select Open.";
                }
                catch (Exception) { if (!IsDisposed && generation == id) status.Text = "The page links could not be read."; }
            };
            pageLinks.SelectionChangeCommitted += delegate { PreviewPageLink(pageLinks.SelectedIndex); };
        }

        private void PreviewPageLink(int index)
        {
            if (index < 0 || index >= linkUrls.Count || monitor != null || !go.Enabled) return;
            address.Text = linkUrls[index];
            status.Text = "Review the selected public link. Select Open to follow it.";
        }

        private void ClearPageLinks()
        {
            linkUrls.Clear();
            pageLinks.Items.Clear();
        }

        private void ShowResearchPage(string url)
        {
            browser.Visible = true;
            activePage.Url = url;
            changingTab = true;
            try
            {
                int index = researchTabs.Items.IndexOf(activePage);
                if (index >= 0) researchTabs.Items[index] = activePage;
            }
            finally { changingTab = false; }
        }
    }
}
