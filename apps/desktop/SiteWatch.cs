using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private SiteWatchWindow siteView;
        private Task previousSiteRelease = Task.CompletedTask;

        private string WatchCommand(string phrase)
        {
            bool stop = Regex.IsMatch(phrase, @"^(?:stop|end|cancel) (?:(?:tracking|watching|monitoring) (?:this |that |the )?(?:website|site|page)|(?:the )?(?:website|site) watch)$");
            if (!stop && !Regex.IsMatch(phrase, @"^(?:website watch status|is (?:the )?website watch (?:on|running)|has (?:the |that )?(?:website|site|page) changed|any (?:website|site|page) changes)$")) return null;
            if (siteView == null || siteView.IsDisposed) return "No website is being watched.";
            return siteView.WatchReport(stop);
        }

        private void ShowSiteWatch(string target, string term = "")
        {
            if (assistant == null) return;
            if (siteView == null || siteView.IsDisposed)
            {
                try
                {
                    siteView = new SiteWatchWindow(assistant.DataDirectory, surface, ink, accent, host => {
                        if (closing || tray == null) return;
                        AddRecap("Website changed",host,DateTime.UtcNow);
                        if (FocusQuiet) siteNoticeHeld = true;
                        else if (!QuietNotifications)
                            tray.ShowBalloonTip(5000, RoninIdentity.Display, "A watched page changed on " + host + ".", ToolTipIcon.Info);
                    }, previousSiteRelease);
                }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    ReportAttachment("Website watch couldn't open its private browser folder.", false);
                    return;
                }
                var view = siteView;
                view.ReviewDestination = ReviewWebsite;
                object cue=null;
                view.QuietMotion=assistant.Preferences.ReduceMotion;
                view.Cue=line=>{
                    if(voice==null)return;
                    if(cue!=null)voice.EndCue(cue);
                    cue=null;
                    if(!String.IsNullOrEmpty(line) && !closing && !hasTurn && !QuietSpeech && !ScreenInUse &&
                        assistant.Preferences.ReadTypedReplies && !Hermes.Platform.VoicePolicy.Isolated)
                        cue=voice.ReadCue(line);
                };
                TrackPresentation(view);
                view.NeedsAccess = url => new WebDecision(url,true).Hold(websiteDecisions);
                view.HandleCreated += delegate { ApplyDarkFrame(view.Handle); };
                view.Disposed += delegate {
                    // Hold the release signal, never the closed view and its private findings.
                    if (siteView != view) return;
                    previousSiteRelease = view.BrowserReleased;
                    if(guidedPreview==view)guidedPreview=null;
                    siteView = null;
                };
                view.Show(this);
            }
            if (siteView == null || siteView.IsDisposed) return;
            if (siteView.WindowState == FormWindowState.Minimized) siteView.WindowState = FormWindowState.Normal;
            siteView.Activate();
            if (!string.IsNullOrEmpty(target) || term.Length != 0) siteView.Offer(target, term);
        }
    }

    internal sealed class SiteWatch
    {
        internal static readonly string[] Sites = { "https://www.thetrainline.com/", "https://letterboxd.com/",
            "https://www.imdb.com/", "https://www.google.com/" };

        internal static bool Parse(string text, out string target)
        {
            string unused;
            return Parse(text, out target, out unused);
        }

        internal static bool Parse(string text, out string target, out string term)
        {
            target = term = "";
            var match = Regex.Match(text.Trim(), @"^(?:(?:hey )?" + RoninIdentity.Key + @"[, ]+)?(?:please )?(?:(?:can|could|would) you (?:please )?)?(?:(?:open |show |start )?(?:website watch|site watch|website tracker)|(?:track|watch|monitor) (?:a |this |the |live )?(?:website|web ?page|site|(?:website |site |page )?(train ?line|letterbox(?:e)?d|imdb|google|https?://\S+|[\w-]+(?:\.[\w-]+)+[a-z](?:/\S*)?)))(?: for (?:the phrase )?(?<term>[^\r\n]+?))?[.!?]?$", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                // Never pass a malformed watch link (which may contain private query text) to chat.
                if (!Regex.IsMatch(text, @"^(?:(?:hey )?" + RoninIdentity.Key + @"[, ]+)?(?:please )?(?:(?:can|could|would) you (?:please )?)?(?:track|watch|monitor) .*(?:://|www\.)", RegexOptions.IgnoreCase)) return false;
                target = "";
                return true;
            }
            target = match.Groups[1].Value;
            string requested = match.Groups["term"].Value.Trim();
            if (requested.Length > 1 && ((requested.StartsWith("\"") && requested.EndsWith("\"")) ||
                (requested.StartsWith("\u201c") && requested.EndsWith("\u201d"))))
                requested = requested.Substring(1, requested.Length - 2).Trim();
            if (match.Groups["term"].Success && (requested.Length == 0 || requested.Length > 150))
            {
                // Do not silently select a broader watch or truncate an exact phrase.
                target = "";
                return true;
            }
            term = requested;
            switch (target.ToLowerInvariant().Replace(" ",""))
            {
                case "trainline": target = Sites[0]; break;
                case "letterboxd": case "letterboxed": target = Sites[1]; break;
                case "imdb": target = Sites[2]; break;
                case "google": target = Sites[3]; break;
            }
            return true;
        }

        internal static Uri Address(string value) { return Hermes.Core.LaunchTargets.PublicAddress(value); }

        private static readonly Regex SecondsClock = new Regex(@"(?<!\d)(?:[01]?\d|2[0-3]):[0-5]\d:[0-5]\d(?!\d)");
        private string baseline, pending, priorText;
        internal string Change { get; private set; }
        private readonly decimal? below;
        private readonly string phrase;
        internal SiteWatch(string term)
        {
            phrase = Normalize(term);
            var price = Regex.Match(phrase, @"^(?:price )?(?:under|below) £?(\d{1,7}(?:\.\d{1,2})?)$", RegexOptions.IgnoreCase);
            if (price.Success) below = Decimal.Parse(price.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        private static string Normalize(string content) { return Regex.Replace(content, @"\s+", " ").Trim(); }
        internal string PhraseState
        {
            get
            {
                if (below.HasValue || phrase.Length == 0 || baseline == null) return "";
                return baseline == "present" ? " The phrase is present." : " The phrase is absent.";
            }
        }
        internal string LastStatus { get; private set; }
        internal void Suspend() { pending = null; }
        private static string Relevance(string before, string after)
        {
            const string unavailable = @"\b(?:sold out|out of stock|unavailable|cancelled)\b";
            bool wasUnavailable = Regex.IsMatch(before,unavailable,RegexOptions.IgnoreCase);
            bool nowUnavailable = Regex.IsMatch(after,unavailable,RegexOptions.IgnoreCase);
            if (wasUnavailable != nowUnavailable)
                return nowUnavailable ? "A new availability warning appeared. Check before travelling or ordering." :
                    "An availability warning disappeared. Check the listing before relying on it.";
            decimal? previous = SourceReview.SinglePrice(before), next = SourceReview.SinglePrice(after);
            if (previous.HasValue && next.HasValue && previous != next)
                return "The listed price " + (previous > next ? "fell" : "rose") + " by " +
                    Math.Abs(next.Value - previous.Value).ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("en-GB")) +
                    ". Confirm delivery and stock.";
            return "Page text changed";
        }
        internal bool Observe(string text)
        {
            string current = Normalize(text);
            if (current.Length == 0) { pending = null; LastStatus = "Waiting for readable page text"; return false; }
            if (Regex.IsMatch(current, @"\b(?:verify (?:you|that you) are human|access denied|unusual traffic from your computer|checking your browser|complete the captcha)\b", RegexOptions.IgnoreCase))
            {
                pending = null;
                LastStatus = "Waiting for access to the public page";
                return false;
            }
            string readable = SecondsClock.Replace(current, "[clock]");
            if (below.HasValue)
            {
                var amount = SourceReview.SinglePrice(current);
                if (!amount.HasValue)
                {
                    pending = null;
                    LastStatus = "Waiting for one unambiguous GBP price";
                    return false;
                }
                current = amount.Value < below.Value ? "below" : "above";
                LastStatus = "£" + amount.Value + (current == "below" ? " below " : " at or above ") + "£" + below;
                if (baseline == null) baseline = "above";
            }
            else if (phrase.Length > 0)
            {
                current = current.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0 ? "present" : "absent";
                LastStatus = "Phrase " + current;
            }
            else
            {
                // Ignore ticking clocks only in page mode. Preserve departure times and exact phrase searches.
                current = SecondsClock.Replace(current, "[clock]");
                using (var hash = SHA256.Create()) current = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(current)));
                LastStatus = "Watching page text (ignoring clocks with seconds)";
            }
            if (baseline == null) baseline = current;
            if (current == baseline) { priorText = readable; pending = null; return false; }
            if (pending != current) { pending = current; LastStatus = "Confirming a change"; return false; }
            baseline = current;
            pending = null;
            if (below.HasValue)
            {
                if (current != "below") return false;
                Change = LastStatus + " · matches your limit";
            }
            else if (phrase.Length > 0) Change = "Your chosen phrase is now " + current + ".";
            else
            {
                int i = 0;
                while (i < priorText.Length && i < readable.Length && priorText[i] == readable[i]) i++;
                i = Math.Max(0, i - 20);
                Change = Relevance(priorText,readable) + " · “" + priorText.Substring(i, Math.Min(60, priorText.Length-i)) +
                    "” → “" + readable.Substring(i, Math.Min(60, readable.Length-i)) + "”";
            }
            priorText = readable;
            return true;
        }
    }

    internal sealed partial class SiteWatchWindow : Form
    {
        private readonly WebView2 browser;
        // An InPrivate window can disappear before its browser process has
        // released the shared SiteWatchBrowser directory. Reopen asynchronously.
        internal Task BrowserReleased { get; private set; }
        internal Func<Uri,bool> ReviewDestination = url => true;
        internal Action<Uri> NeedsAccess;
        private bool accessReported;
        private void ReportAccess(Uri url)
        {
            if (accessReported || url == null || NeedsAccess == null) return;
            accessReported = true;
            NeedsAccess(new Uri(url.GetLeftPart(UriPartial.Authority)));
        }
        private readonly ComboBox address = new ComboBox { Dock = DockStyle.Fill, AccessibleName = "HTTPS website", MaxLength = 4096 };
        private readonly TextBox phrase = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Optional phrase to monitor", MaxLength = 150 };
        private readonly CheckBox reload = new HermesCheckBox { Text = "Reload every 5 min", Dock = DockStyle.Fill, AutoSize = true };
        private readonly Button go, watch, refresh;
        private readonly Button findings;
        private readonly List<string> recent = new List<string>();
        private readonly CheckBox privateOnly = new HermesCheckBox { Text = "Keep findings here", AutoSize = true, Dock = DockStyle.Fill };
        private bool paused;
        private readonly Label status, changes;
        private readonly Timer clock = new Timer { Interval = 5000 };
        private readonly Action<string> alert;
        private SiteWatch monitor;
        private Uri watched;
        private int generation, confirmed;
        private DateTime lastChange;
        internal bool HasWatch { get { return monitor!=null; } }
        internal string WatchReport(bool stop)
        {
            if (monitor == null) return "No website is being watched.";
            if (stop) { StopWatch(); return "Website watch stopped."; }
            if (paused) return "Website watch is paused. Select Resume on the original page to continue.";
            if (!loaded || monitor.LastStatus == null || monitor.LastStatus.StartsWith("Waiting"))
                return "Website watch is waiting for readable page text.";
            if (confirmed != 0)
                return "Website watch recorded " + confirmed + (confirmed == 1 ? " change" : " changes") +
                    ". The latest was at " + lastChange.ToString("HH:mm") + ". See the change in Website watch." + monitor.PhraseState;
            return "Website watch is running. No confirmed changes yet." + monitor.PhraseState;
        }

        private bool loaded, reading, shuttingDown;
        private string pendingDestination;
        private DateTime nextReload;
        private ulong navigation;

        internal SiteWatchWindow(string profile, Color surface, Color ink, Color accent, Action<string> notify, Task previousRelease = null)
        {
            SuspendLayout();
            BrowserReleased = previousRelease ?? Task.CompletedTask;
            alert = notify;
            Text = RoninIdentity.Display + "  \u00b7  Website watch";
            BackColor = Color.Black;
            ForeColor = ink;
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96);
            StartPosition = FormStartPosition.CenterParent;
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 5, Padding = new Padding(10) };
            foreach (int width in new[] { 128, 0, 180, 114 })
                grid.ColumnStyles.Add(width == 0 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, width));
            foreach (int height in new[] { 38, 38, 30, 0, 32 })
                grid.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            address.Items.AddRange(SiteWatch.Sites);
            PlannerStyle.Field(address);
            PlannerStyle.Field(phrase);
            PlannerStyle.Field(researchTabs);
            PlannerStyle.Field(pageLinks);
            if (!SystemInformation.HighContrast)
                address.FlatStyle = researchTabs.FlatStyle = pageLinks.FlatStyle = FlatStyle.Flat;
            go = ActionButton("Open", surface, ink);
            watch = ActionButton("Watch", surface, ink);
            PanelStyle.Action(watch,true);
            refresh = ActionButton("Refresh", surface, ink);
            grid.Controls.Add(Line("Website", ink), 0, 0);
            grid.Controls.Add(address, 1, 0);
            grid.Controls.Add(refresh, 2, 0);
            grid.Controls.Add(go, 3, 0);
            grid.Controls.Add(Line("Phrase", ink), 0, 1);
            grid.Controls.Add(phrase, 1, 1);
            grid.Controls.Add(reload, 2, 1);
            grid.Controls.Add(watch, 3, 1);
            status = Line("Opening private browser\u2026", ink);
            changes = Line("Leave Phrase blank for any text change. Keep this window open. Public pages only.", Paper.Note);
            grid.Controls.Add(status, 0, 2);
            grid.SetColumnSpan(status, 4);
            grid.Controls.Add(changes, 0, 4);
            grid.SetColumnSpan(changes, 4);
            browser = new WebView2 { Dock = DockStyle.Fill, CreationProperties = new CoreWebView2CreationProperties {
                UserDataFolder = Program.ValidateDataDirectory(Path.Combine(profile, "SiteWatchBrowser")), IsInPrivateModeEnabled = true } };
            grid.Controls.Add(browser, 0, 3);
            grid.SetColumnSpan(browser, 4);
            AddStudyTools(grid, surface, ink);
            AddNavigation(grid, surface, ink);
            BuildReadingBar(grid,surface,ink);
            status.UseMnemonic=changes.UseMnemonic=false;
            findings = ActionButton("Findings", surface, ink);
            grid.Controls.Add(privateOnly, 2, 6);
            grid.Controls.Add(findings, 3, 6);
            findings.Click += delegate { ShowEvidence("Recent findings · private session", String.Join("\r\n\r\n", recent)); };
            Controls.Add(grid);
            go.Click += delegate {
                if (monitor != null) { TakeOver(); return; }
                var url = SiteWatch.Address(address.Text);
                if (url == null) { status.Text = "Choose a public HTTPS address without credentials or a custom port."; return; }
                if (!ReviewDestination(url)) { status.Text = "Navigation cancelled."; return; }
                FinishTour(null);
                readOnlyPage=false;
                accessReported = false;
                StopWatch();
                pendingDestination = url.AbsoluteUri;
                try { browser.CoreWebView2.Navigate(url.AbsoluteUri); }
                catch (ArgumentException) { pendingDestination = null; status.Text = "Unsupported link. Choose another HTTPS page."; }
            };
            address.TextChanged += delegate {
                if (monitor == null && loaded && browser.Source != null)
                    watch.Enabled = refresh.Enabled = address.Text == browser.Source.AbsoluteUri;
            };
            reload.CheckedChanged += delegate { nextReload = DateTime.UtcNow.AddMinutes(5); };
            address.KeyDown += (s,e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; go.PerformClick(); } };
            refresh.Click += delegate { FinishTour(null); pendingDestination=browser.Source.AbsoluteUri; browser.Reload(); };
            watch.Click += async delegate {
                if (monitor != null) { StopWatch(); return; }
                if (!loaded || browser.Source == null || (watched = SiteWatch.Address(browser.Source.AbsoluteUri)) == null) return;
                FinishTour(null);
                confirmed = 0;
                monitor = new SiteWatch(phrase.Text);
                SyncGuideBar();
                changes.Text = "No confirmed changes yet. Watching the first 100,000 characters of rendered text.";
                watch.Text = "Stop";
                phrase.ReadOnly = true;
                paused = false;
                go.Text = "Take over";
                address.Enabled = false;
                nextReload = DateTime.UtcNow.AddMinutes(5);
                clock.Start();
                await Sample();
            };
            clock.Tick += async delegate {
                if (!loaded || monitor == null || paused || reading) return;
                if (reload.Checked && DateTime.UtcNow >= nextReload)
                {
                    nextReload = DateTime.UtcNow.AddMinutes(5);
                    browser.Reload();
                }
                else await Sample();
            };
            MinimumSize = new Size(736,490);
            Load += delegate {
                WindowEntrance.FitOwnedDialog(this);
                var area=Screen.FromControl(Owner ?? this).WorkingArea;
                Func<int,int> dip=value=>(value*DeviceDpi+48)/96;
                // Let WinForms scale the table and all nested bars together. Window bounds
                // are physical pixels and must also fit the actual monitor's work area.
                MinimumSize=new Size(Math.Min(dip(736),area.Width),Math.Min(dip(490),area.Height));
                var extent=new Size(Math.Min(dip(980),area.Width),Math.Min(dip(680),area.Height));
                Bounds=new Rectangle(area.X+(area.Width-extent.Width)/2,area.Y+(area.Height-extent.Height)/2,extent.Width,extent.Height);
            };
            Shown += async delegate { await InitializeBrowser(); };
            ResumeLayout(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !shuttingDown)
            {
                shuttingDown = true;
                FinishTour(null);
                Cue=null;
                generation++;
                loaded = false;
                monitor = null;
                watched = null;
                recent.Clear();
                sources.Clear();
                linkUrls.Clear();
                activePage = null;
                pendingDestination = null;
                NeedsAccess = null;
                ReviewDestination = url => false;
                clock.Stop();
                clock.Dispose();
                if (browser != null && !browser.IsDisposed)
                {
                    // Stop pending network requests before the parent destroys the HWND.
                    // Dispose only this private view, never a shared browser process.
                    try
                    {
                        var core = browser.CoreWebView2;
                        if (core != null) core.Stop();
                    }
                    catch (InvalidOperationException) { }
                    catch (System.Runtime.InteropServices.COMException) { }
                    browser.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        private void TakeOver()
        {
            if (!loaded || browser.Source == null || browser.Source.AbsoluteUri != watched.AbsoluteUri)
            {
                status.Text = "Wait for the watched page to finish loading.";
                return;
            }
            generation++;
            monitor.Suspend();
            paused = !paused;
            go.Text = paused ? "Resume" : "Take over";
            if (paused)
            {
                clock.Stop();
                status.Text = "Paused. You have control. Changing the address ends this watch.";
                return;
            }
            nextReload = DateTime.UtcNow.AddMinutes(5);
            clock.Start();
            status.Text = "Resumed on the original page. Checking for changes.";
        }

        private static Label Line(string text, Color colour)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = colour, AutoEllipsis = true };
        }

        private static Button ActionButton(string text, Color background, Color colour)
        {
            return new DesktopButton { Text = text, Dock = DockStyle.Fill, BackColor = background, ForeColor = colour, FlatStyle = FlatStyle.Flat, Enabled = false };
        }

        internal void Offer(string target, string term = "")
        {
            if (monitor != null) { status.Text = "Stop this watch before choosing another site."; return; }
            FinishTour(null);
            // A preview supersedes any earlier navigation. Its redirects,
            // completion and link scans must not replace the review address.
            bool loading = pendingDestination != null || (!loaded && navigation != 0);
            generation++;
            navigation = 0;
            pendingDestination = null;
            browser.Visible = false;
            ClearPageLinks();
            loaded = watch.Enabled = refresh.Enabled = false;
            if (loading && go.Enabled && browser.CoreWebView2 != null)
            {
                try { browser.CoreWebView2.Stop(); }
                catch (InvalidOperationException) { }
                catch (System.Runtime.InteropServices.COMException) { }
            }
            changes.Text = "Leave Phrase blank to track page text. Keep this window open.";
            SyncGuideBar();
            phrase.Text = term;
            address.Text = target;
            address.Focus();
            if (go.Enabled) status.Text = "Select Open to load the chosen address.";
        }

        private void StopWatch()
        {
            generation++;
            clock.Stop();
            watched = null;
            monitor = null;
            paused = false;
            go.Text = "Open";
            watch.Text = "Watch";
            phrase.ReadOnly = false;
            go.Visible = address.Enabled = go.Enabled = true;
            watch.Enabled = loaded;
            SyncGuideBar();
            status.Text = "Monitoring off.";
            changes.Text = "Leave Phrase blank to track page text. Keep this window open.";
        }

        internal static Task ObserveExit(CoreWebView2 core)
        {
            var released = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var process = System.Diagnostics.Process.GetProcessById(checked((int)core.BrowserProcessId));
            try
            {
                // Hold a handle to this specific process. A recycled PID must
                // never keep a later window waiting or give it a false release.
                process.Exited += delegate {
                    released.TrySetResult(true);
                    process.Dispose();
                };
                process.EnableRaisingEvents = true;
                return released.Task;
            }
            catch { process.Dispose(); throw; }
        }

        private async Task InitializeBrowser()
        {
            TaskCompletionSource<Task> starting = null;
            try
            {
                if (!BrowserReleased.IsCompleted)
                {
                    status.Text = "Waiting for the previous private browser to close…";
                    await Task.WhenAny(BrowserReleased, Task.Delay(12000));
                    if (shuttingDown || IsDisposed) return;
                    if (!BrowserReleased.IsCompleted)
                    {
                        status.Text = "The previous browser is still closing. Close this window and try again shortly.";
                        return;
                    }
                }
                // Closing the form while EnsureCoreWebView2Async is running must
                // not let another window overtake this creation attempt.
                if (shuttingDown || IsDisposed) return;
                starting = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
                BrowserReleased = starting.Task.Unwrap();
                await browser.EnsureCoreWebView2Async(null);
                if (shuttingDown || IsDisposed) return;
                var core = browser.CoreWebView2;
                starting.SetResult(ObserveExit(core));
                core.IsMuted = true;
                RestrictGuideRequests(core);
                browser.AllowExternalDrop = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.PermissionRequested += (s,e) => e.State = CoreWebView2PermissionState.Deny;
                core.NewWindowRequested += (s,e) => e.Handled = true;
                core.BasicAuthenticationRequested += (s,e) => {
                    e.Cancel = true;
                    ReportAccess(SiteWatch.Address(e.Uri));
                };
                core.DownloadStarting += (s,e) => e.Cancel = true;
                core.ProcessFailed += (s,e) => {
                    if (shuttingDown || IsDisposed || e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
                    loaded = false;
                    StopWatch();
                    go.Enabled = refresh.Enabled = false;
                    FinishTour(null);
                    status.Text = "Browser closed. Reopen Website watch to reconnect.";
                };
                core.NavigationStarting += (s,e) => {
                    if (shuttingDown) { e.Cancel = true; return; }
                    if (!CheckTourNavigation(e.Uri,e.IsRedirected)) { e.Cancel=true; return; }
                    // A suspended page can still issue a redirect. Only a reviewed
                    // destination may start a new navigation from the hidden view.
                    if (!browser.Visible && !(e.IsRedirected && navigation == e.NavigationId) && e.Uri != pendingDestination)
                    {
                        e.Cancel = true;
                        return;
                    }
                    pendingDestination = null;
                    ClearPageLinks();
                    navigation = e.NavigationId;
                    generation++;
                    loaded = refresh.Enabled = false;
                    SyncGuideBar();
                    var url = SiteWatch.Address(e.Uri);
                    if (monitor != null && (url == null || url.AbsoluteUri != watched.AbsoluteUri)) StopWatch();
                    watch.Enabled = monitor != null;
                    e.Cancel = url == null || !e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                    status.Text = e.Cancel ? "Navigation blocked." : "Loading page\u2026";
                };
                core.SourceChanged += (s,e) => {
                    if (shuttingDown || navigation == 0) return;
                    ClearPageLinks();
                    address.Text = core.Source;
                    if(tourActive)FinishTour("The page has changed. Start a new tour to review it.");
                    if (monitor != null && watched.AbsoluteUri != core.Source)
                    {
                        StopWatch();
                        status.Text = "Website watch stopped because the address changed.";
                    }
                };
                core.ContentLoading += (s,e) => {
                    // Search pages can replace their document via script before
                    // NavigationCompleted. Only expose the newly committed page
                    // belonging to this navigation, never a suspended tab.
                    if (!shuttingDown && !e.IsErrorPage && navigation != 0 && navigation == e.NavigationId &&
                        SiteWatch.Address(core.Source) != null) browser.Visible = true;
                };
                core.NavigationCompleted += (s,e) => {
                    if (shuttingDown || navigation != e.NavigationId) return;
                    if (e.IsSuccess) address.Text = core.Source;
                    loaded = e.IsSuccess && e.HttpStatusCode < 400 && SiteWatch.Address(core.Source) != null;
                    if (!loaded)
                    {
                        if (e.HttpStatusCode == 401 || e.HttpStatusCode == 403)
                            ReportAccess(SiteWatch.Address(core.Source));
                        StopWatch();
                        FinishTour(null);
                        status.Text = "Page unavailable. Check the address or access restrictions.";
                        return;
                    }
                    watch.Enabled = refresh.Enabled = true;
                    ShowResearchPage(core.Source);
                    SyncGuideBar();
                    if(afterLoad!=null)
                    {
                        afterLoad=null;
                        if (TopicSearch.ReadOnlyLink(core.Source)==null)
                        { FinishTour("Review the destination before proceeding.");return; }
                        MoveTour("start");
                        return;
                    }
                    status.Text = monitor == null ? "Check the page, then choose Watch." :
                        paused ? "Paused. Select Resume when ready." : "Checking refreshed text\u2026";
                };
                go.Enabled = true;
                status.Text = "Choose a site or paste a public link, then select Open.";
                if(afterLoad!=null) NavigateTour();
            }
            catch (Exception)
            {
                if(!IsDisposed)
                {
                    FinishTour(null);
                    status.Text="The private browser couldn’t start. Check the WebView2 runtime.";
                }
            }
            finally
            {
                // An aborted start has no observed process to await.
                if (starting != null) starting.TrySetResult(Task.CompletedTask);
            }
        }

        private async Task Sample()
        {
            if (reading || monitor == null || paused || !loaded) return;
            reading = true;
            int id = generation;
            try
            {
                string json = await browser.ExecuteScriptAsync("document.body ? document.body.innerText.slice(0,100000) : ''");
                if (IsDisposed || id != generation || monitor == null || !loaded || browser.Source.AbsoluteUri != watched.AbsoluteUri) return;
                var text = new JavaScriptSerializer { MaxJsonLength = 650000 }.Deserialize<string>(json);
                bool changed = monitor.Observe(text ?? "");
                if (monitor.LastStatus == "Waiting for access to the public page") ReportAccess(watched);
                else accessReported = false;
                status.Text = monitor.LastStatus + "  \u00b7  " + DateTime.Now.ToString("HH:mm:ss") + "  \u00b7  " + watched.Host;
                if (changed)
                {
                    confirmed++;
                    lastChange = DateTime.Now;
                    changes.Text = lastChange.ToString("HH:mm:ss") + "  ·  " + monitor.Change;
                    recent.Insert(0, lastChange.ToString("g") + " · " + watched.GetLeftPart(UriPartial.Path) + "\r\n" + monitor.Change);
                    if (recent.Count > 15) recent.RemoveAt(15);
                    findings.Enabled = true;
                    if (!privateOnly.Checked) alert(watched.Host);
                }
            }
            catch (Exception)
            {
                if (!IsDisposed && id == generation) { StopWatch(); status.Text = "Page text unavailable. Reload and try again."; }
            }
            finally { reading = false; }
        }
    }
}
