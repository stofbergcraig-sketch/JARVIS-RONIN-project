using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    // Route a browser plus a destination as one reviewed visit, before the
    // multi-app parser can mistake the destination for another executable.
    internal sealed class BraveVisit
    {
        internal readonly string Alias, Address, Error, FilmPick;
        internal BraveVisit WithFilmPick(string recommendation)
        {
            return new BraveVisit(Alias,Address,Error,recommendation);
        }
        private BraveVisit(string alias, string address, string error, string filmPick = null)
        {
            Alias = alias;
            Address = address;
            Error = error;
            FilmPick = filmPick;
        }

        private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string Browser = @"brav{1,2}e(?: browser)?";
        private static readonly Regex Visit = new Regex(
            @"\A(?:(?:open|launch|start) (?:the )?" + Browser +
            @"(?:[,.]? (?:and |then |and then )?|,)(?:please )?(?:open|visit|go to|navigate to|load|take me to) " +
            @"(?<combined>.+)|(?:open|visit|go to|navigate to|take me to|bring up|pull up) (?<single>.+))\z", Flags);
        private static readonly Regex Link = new Regex(
            @"\A(?:(?:this|the|that|my|my copied|the copied|a) )?(?:web ?site|web ?page|site|link|url)(?:[,:]? +|\z)",Flags);

        internal static BraveVisit Parse(string text, Func<string> readClipboard)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength) return null;
            string request = IntentRouter.CommandText(text);
            if (Regex.IsMatch(request, @"\A(?:open|visit|launch|go to|bring up|pull up|take me to) (?:the )?letter ?box(?:d|ed)(?:\.com| website| site)?(?:,? please)?[.!?]*\z", Flags))
                return new BraveVisit(LaunchTargets.LinkAlias,"https://letterboxd.com/",null);
            var match = Visit.Match(request);
            if (!match.Success) return null;
            bool combined = match.Groups["combined"].Success;
            string target = match.Groups[combined ? "combined" : "single"].Value;
            if (target.IndexOfAny(new[]{'/','#'}) < 0 || target.EndsWith(" in Brave.",StringComparison.OrdinalIgnoreCase))
                target = Regex.Replace(target, @"(?:,? please)?[.!?]*\z", "", Flags);
            string clean = Regex.Replace(target, @" (?:in|on|using|with) (?:the )?" + Browser + @"\z","",Flags);
            bool brave = combined || clean != target;
            var prefix = Link.Match(clean);
            string name = clean.Substring(prefix.Length).Trim();
            bool copied = name.Length==0 && prefix.Success;
            if (copied)
            {
                // Never inspect the clipboard for a named site or ordinary chat.
                if (!Regex.IsMatch(clean,@"\b(?:this|that|copied|my)\b",Flags))
                    return Missing();
                try { name = (readClipboard() ?? "").Trim(); }
                catch (ExternalException) { return Missing(); }
                if (name.Length==0 || name.Length>1600 || !Regex.IsMatch(name,@"\Ahttps://",Flags))
                    return Missing();
            }
            else
            {
                if (Regex.IsMatch(name,@"\A(?:javascript|data|file|ms-settings|shell):",Flags)) return Missing();
                bool domain = Regex.IsMatch(name,@"(?:\w\.\w|://| dot |www\.|\A\w+:)",Flags);
                if (!brave && !prefix.Success && !Regex.IsMatch(name,@"\A(?:https?://|www\.)",Flags)) return null;
                if (!brave && !domain && !Regex.IsMatch(clean,@"\A(?:this|that) (?:website|site|link) ",Flags)) return null;
                if (!domain)
                {
                    // "The BBC website in Brave" is an explicit named-site
                    // request. Only offer known destinations here. Never
                    // turn an unknown name into a guessed address or a search.
                    string key = Regex.Replace(name.ToLowerInvariant(),@"\A(?:the )?([a-z0-9+ ]+?) (?:website|site)\z","$1");
                    switch (key)
                    {
                        case "you tube": key="youtube"; break;
                        case "g mail": key="gmail"; break;
                        case "chat gpt": case "chat g p t": key="chatgpt"; break;
                        case "disney+": key="disney plus"; break;
                    }
                    if (LaunchTargets.WebsiteAddress(key)!=null)
                        return new BraveVisit(key+LaunchTargets.BraveSuffix,null,null);
                    switch(key)
                    {
                        case "google": name="google.com"; break;
                        case "github": case "git hub": name="github.com"; break;
                        case "bbc": case "bbc news": name=key=="bbc" ? "bbc.co.uk" : "bbc.co.uk/news"; break;
                        case "imdb": case "i m d b": name="imdb.com"; break;
                        case "letterboxd": case "letterboxed": case "letter boxd": case "letter boxed": name="letterboxd.com"; break;
                        case "trainline": case "train line": name="thetrainline.com"; break;
                        default:
                            if (!combined && clean.StartsWith("website ",StringComparison.OrdinalIgnoreCase) && LocalTools.ValidAlias(key+LaunchTargets.BraveSuffix))
                                return null; // Existing website aliases have their own route.
                            return prefix.Success ? Missing() : null;
                    }
                }
                // Only translate spoken punctuation in a bare host. Never
                // rewrite the path, fragment or query string of a pasted URL.
                if (name.IndexOfAny(new[]{'/','?','#'}) < 0)
                    name=Regex.Replace(name,@" +dot +",".",Flags);
            }
            if (Regex.IsMatch(name,@"\.(?:exe|msi|bat|cmd|ps1|dll|pdf|docx?|xlsx?|txt|lnk|png|jpe?g|zip)\z",Flags) &&
                !name.Contains("/")) return Missing();
            var url = LaunchTargets.PublicAddress(name);
            if (url==null || url.AbsoluteUri.Length>1600 || name.IndexOfAny(new[]{'"','<','>'})>=0 ||
                !Regex.IsMatch(url.Host,@"\A[a-z0-9.-]+\z",Flags)) return Missing();
            return new BraveVisit(LaunchTargets.LinkAlias,url.AbsoluteUri,null);
        }

        private static BraveVisit Missing()
        {
            return new BraveVisit(null,null,"Which site? Say “Open YouTube in Brave”, or copy one HTTPS link and say “Open this website”.");
        }
    }

    internal sealed partial class MainWindow
    {
        private TableLayoutPanel launchReview;
        private RowStyle launchReviewRow;
        private TextBox reviewTarget;
        private Button browseTarget, openOnce, openAlways;
        private CommandRequest launchRequest;
        private LaunchCandidate launchCandidate;
        private bool pickedFile;
        private bool changingShortcut;
        private bool VoiceLaunchReview
        {
            get { return launchRequest != null && launchRequest.Source == CommandSource.Voice &&
                launchCandidate != null && launchCandidate.Identity != null; }
        }
        private const string SpokenLaunchPrompt = "Say “open it once” to confirm, or “cancel”.";

        private void AddLaunchReview(TableLayoutPanel chat)
        {
            launchReviewRow = new RowStyle(SizeType.Absolute, 0);
            chat.RowStyles.Add(launchReviewRow);
            launchReview = Grid(1, 2);
            launchReview.BackColor = surface;
            launchReview.Padding = new Padding(8);
            launchReview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            launchReview.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            reviewTarget = new TextBox
            {
                Name = "LaunchTarget", AccessibleName = "Target to approve", Dock = DockStyle.Fill, Multiline = true,
                ReadOnly = true, BackColor = surface, ForeColor = ink, ScrollBars = ScrollBars.Vertical
            };
            launchReview.Controls.Add(reviewTarget, 0, 0);

            var buttons = Grid(4, 1);
            for (int index = 0; index < 4; index++)
                buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            browseTarget = MakeButton("Change app…", false);
            openOnce = MakeButton("Open once", true);
            openAlways = MakeButton("Always", false);
            openAlways.AccessibleDescription = "Remember approval for this exact target.";
            var cancel = MakeButton("Cancel", false);
            browseTarget.Click += BrowseLaunchTarget;
            openOnce.Click += delegate { ApproveLaunch(false); };
            openAlways.Click += delegate { ApproveLaunch(true); };
            cancel.Click += delegate { FinishLaunchReview(true); };
            buttons.Controls.Add(browseTarget, 0, 0);
            buttons.Controls.Add(openOnce, 1, 0);
            buttons.Controls.Add(openAlways, 2, 0);
            buttons.Controls.Add(cancel, 3, 0);
            launchReview.Controls.Add(buttons, 0, 1);
            launchReview.Visible = false;
            chat.Controls.Add(launchReview, 0, 3);
        }

        private void ShowLaunchReview(CommandRequest request, LaunchCandidate candidate)
        {
            SetCompact(false);
            launchRequest = request;
            UpdateLaunchReview(candidate);
            launchReviewRow.Height = 126f * DeviceDpi / 96;
            launchReview.Visible = true;
            reviewTarget.Focus();
        }

        private void UpdateLaunchReview(LaunchCandidate candidate)
        {
            launchCandidate = candidate;
            reviewTarget.Text = candidate.Target == null ? "Choose an installed app or browse for the executable to use for “" + candidate.Alias + "”." :
                candidate.Address != null && candidate.Address != candidate.Target
                    ? candidate.Address + Environment.NewLine + candidate.Target : candidate.Target;
            reviewTarget.SelectionStart = 0;
            browseTarget.Enabled = candidate.Capability == Capability.App;
            openOnce.Enabled = candidate.Identity != null;
            openAlways.Enabled = openOnce.Enabled && launchRequest.BraveAddress == null;
        }

        private async void BrowseLaunchTarget(object sender, EventArgs args)
        {
            var request = launchRequest;
            if (request == null)
                return;
            var candidate = launchCandidate;
            string path;
            using (var picker = new AppPicker(candidate.Alias, false))
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                    return;
                path = picker.Target;
            }
            if (closing || launchRequest != request)
                return;
            browseTarget.Enabled = openOnce.Enabled = openAlways.Enabled = false;
            reviewTarget.Text = "Checking the selected executable…";
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                {
                    var selected = await Task.Run(() =>
                        WindowsLocalTools.IdentifyInstalledTarget(candidate.Alias, path, timeout.Token));
                    if (!closing && launchRequest == request)
                    {
                        if (selected == null)
                        {
                            UpdateLaunchReview(candidate);
                            ShowState("App unavailable");
                            return;
                        }
                        pickedFile = true;
                        UpdateLaunchReview(selected);
                    }
                }
            }
            catch (Exception error)
            {
                if (!(Program.IsStorageError(error) || error is Win32Exception || error is OperationCanceledException ||
                    error is System.Security.SecurityException || error is System.Security.Cryptography.CryptographicException))
                    throw;
                if (!closing && launchRequest == request)
                {
                    UpdateLaunchReview(candidate);
                    Append(HermesTheme.AssistantName, "I couldn’t verify that application. Choose a local application executable.", ink);
                }
            }
        }

        private async void ChangeAppShortcut(string alias)
        {
            if (assistant == null || voice == null || hasTurn || launchRequest != null || changingShortcut) return;
            changingShortcut = true;
            CancelVoice();
            voice.SuspendWake(true);
            try
            {
                string target;
                using (var picker = new AppPicker(alias, true))
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    target = picker.Target;
                }
                LaunchCandidate selected;
                using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    selected = await Task.Run(() => WindowsLocalTools.IdentifyInstalledTarget(alias, target, deadline.Token));
                if (closing || IsDisposed) return;
                if (selected == null || !assistant.Store.SetGrant(Capability.App, alias, selected.Identity))
                    ShowState("Shortcut could not be saved");
                else
                {
                    RefreshVoiceAliases();
                    ShowState("Shortcut saved");
                    Append(HermesTheme.AssistantName, "“" + alias + "” now opens " + selected.Target + ".", ink);
                }
            }
            catch (Exception error)
            {
                if (!(Program.IsStorageError(error) || error is Win32Exception || error is OperationCanceledException ||
                    error is System.Security.SecurityException || error is System.Security.Cryptography.CryptographicException)) throw;
                if (!closing && !IsDisposed) ShowState("Shortcut could not be saved");
            }
            finally
            {
                changingShortcut = false;
                if (!closing && !IsDisposed)
                {
                    ApplyVoiceSettings();
                    voice.SuspendWake(false);
                }
            }
        }

        private void ApproveLaunch(bool always)
        {
            if (launchRequest == null || launchCandidate == null || launchCandidate.Identity == null)
                return;
            if (always && launchRequest.BraveAddress != null) return;
            var original = launchRequest;
            var consent = new LaunchConsent(original, launchCandidate, always, pickedFile);
            bool routineStep = OwnsRoutineReview(original.Id);
            FinishLaunchReview(false);
            var approved = new CommandRequest(original.Id, original.Source, original.Scope, original.Text,
                original.Locale, consent, original.ReviewedApp, original.BraveAddress);
            if (routineStep) ContinueRoutineReview(approved);
            else Submit(original.Text, original.Source, approved);
        }

        private void FinishLaunchReview(bool cancelled)
        {
            var request = launchRequest;
            bool voiceReview = VoiceLaunchReview;
            launchRequest = null;
            launchCandidate = null;
            pickedFile = false;
            launchReview.Visible = false;
            launchReviewRow.Height = 0;
            reviewTarget.Clear();
            if (voice != null)
            {
                if (voiceReview)
                {
                    CancelVoice();
                    ApplyVoiceSettings();
                }
                voice.SuspendWake(false);
            }
            if (cancelled && request != null)
            {
                if (OwnsRoutineReview(request.Id)) CancelRoutine();
                Append(HermesTheme.AssistantName, "Opening cancelled.", ink);
                ShowState("Cancelled");
                Record(request.Id, LogEvent.Stopped);
                UpdateActions();
                command.Focus();
            }
        }
    }
}
