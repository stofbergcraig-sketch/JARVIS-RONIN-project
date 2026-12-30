using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Core
{
    internal sealed class LaunchCandidate
    {
        internal readonly Capability Capability;
        internal readonly string Alias, Target, Identity, Address;

        internal LaunchCandidate(Capability capability, string alias, string target, string identity, string address = null)
        {
            Capability = capability;
            Alias = alias;
            Target = target;
            Identity = identity;
            Address = address;
        }
    }

    internal sealed class LaunchConsent
    {
        private readonly Guid task;
        private readonly CommandSource source;
        internal readonly LaunchCandidate Candidate;
        internal readonly bool Always;
        internal readonly bool PickedFile;
        private int used;

        internal LaunchConsent(CommandRequest request, LaunchCandidate candidate, bool always, bool pickedFile)
        {
            task = request.Id;
            source = request.Source;
            Candidate = candidate;
            Always = always;
            PickedFile = pickedFile;
        }

        internal bool Matches(CommandRequest request, Capability capability, string alias)
        {
            return task == request.Id && source == request.Source && capability == Candidate.Capability &&
                string.Equals(alias, Candidate.Alias, StringComparison.Ordinal) && Candidate.Identity != null &&
                Interlocked.Exchange(ref used, 1) == 0;
        }
    }

    internal sealed class LaunchTargets
    {
        internal const string BraveSuffix = " in brave";
        internal const string LinkAlias = "selected link" + BraveSuffix;
        internal const string TuneAlias = "back in black" + BraveSuffix;
        internal const string TuneUrl = "https://www.youtube.com/watch?v=pAgnJDJN4VA&autoplay=1";
        internal const string TuneCommand = "open website " + TuneAlias;
        private static readonly Dictionary<string, string> Websites = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "chatgpt", "https://chatgpt.com/" }, { "gmail", "https://mail.google.com/" },
            { "youtube", "https://www.youtube.com/" }, { "spotify", "https://open.spotify.com/" },
            { "prime", "https://www.primevideo.com/" }, { "netflix", "https://www.netflix.com/" },
            { "disney plus", "https://www.disneyplus.com/" }
        };
        private readonly SettingsStore store;
        private readonly WindowsLocalTools windows;
        private readonly LinkedList<LaunchCandidate> openedOnce = new LinkedList<LaunchCandidate>();

        internal LaunchTargets(SettingsStore store, WindowsLocalTools windows)
        {
            this.store = store;
            this.windows = windows;
        }

        internal static Uri PublicAddress(string value)
        {
            value = value.Trim();
            if (value.Length == 0 || value.Length > 4096 || value.Contains("\\") || Regex.IsMatch(value, @"\s")) return null;
            Uri uri;
            if (!value.Contains("://")) value = "https://" + value;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || uri.Scheme != "https" || !uri.IsDefaultPort ||
                uri.UserInfo.Length > 0 || uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback) return null;
            string host;
            try { host = uri.IdnHost.TrimEnd('.').ToLowerInvariant(); }
            catch (UriFormatException) { return null; }
            if (!host.Contains(".") || Regex.IsMatch(host, @"\.(localhost|local|internal|lan|home|corp|arpa|test|onion|\d+)$")) return null;
            return uri;
        }

        internal static string WebsiteAddress(string alias)
        {
            string address;
            return Websites.TryGetValue(alias, out address) ? address : null;
        }

        internal TurnResult CloseApp(CommandRequest request, string alias, CancellationToken cancellation)
        {
            string name;
            if (!LocalIntents.BuiltInCloseNames.TryGetValue(alias, out name)) name = alias;
            LaunchCandidate once;
            lock (openedOnce)
                once = openedOnce.FirstOrDefault(candidate => candidate.Alias == alias);
            if (!windows.CloseAppWindow(alias, store.FindGrant(Capability.App, alias), once, cancellation))
                return new TurnResult(request.Id, TurnState.Unavailable,
                    "I couldn’t find a single verified " + name + " app window. If it’s open in a browser tab, close the tab there.");
            return new TurnResult(request.Id, TurnState.Complete, "I asked Windows to close the " + name + " app.",
                completedAction: Capability.CloseApp);
        }

        internal TurnResult Execute(CommandRequest request, Capability capability, string alias, CancellationToken cancellation)
        {
            var consent = request.Consent;
            if (consent != null && !consent.Matches(request, capability, alias))
                return new TurnResult(request.Id, TurnState.Denied, "This approval has expired. Ask me to open the target again.");

            bool visit = request.BraveAddress != null;
            if (visit && (capability != Capability.Website || alias != LinkAlias ||
                (consent != null && (consent.Always || consent.PickedFile))))
                return new TurnResult(request.Id, TurnState.Denied, "This link needs a one-time review.");
            string saved = visit ? null : store.FindGrant(capability, alias);
            var candidate = windows.ResolveLaunch(capability, alias, saved,
                consent != null && consent.PickedFile ? consent.Candidate.Target : null, cancellation, request.BraveAddress);
            if (candidate == null && visit)
                return new TurnResult(request.Id, TurnState.Unavailable, "I couldn't verify Brave or the link. Nothing opened.");
            if (candidate == null)
                return new TurnResult(request.Id, TurnState.Unavailable, "I couldn’t resolve “" + alias + "” on this PC.");

            if (consent == null && (request.ReviewedApp != null || candidate.Identity == null || !string.Equals(saved, candidate.Identity, StringComparison.Ordinal)))
                return new TurnResult(request.Id, TurnState.NeedsApproval,
                    visit ? "Open " + new Uri(candidate.Address).IdnHost + " in Brave?" :
                    candidate.Target == null ? "Choose the application for “" + alias + "”." :
                    "Review the target for “" + alias + "” before opening it.", launch: candidate);

            if (consent != null && !string.Equals(consent.Candidate.Identity, candidate.Identity, StringComparison.Ordinal))
                return new TurnResult(request.Id, TurnState.Denied, "The target changed during approval. Ask me to open it again.");

            cancellation.ThrowIfCancellationRequested();
            if (consent != null && consent.Always && !store.SetGrant(capability, alias, candidate.Identity))
                return new TurnResult(request.Id, TurnState.Unavailable,
                    "I couldn’t save the approval. Clear an existing approval or choose Open once.");
            if (capability == Capability.App)
            {
                lock (openedOnce)
                {
                    var previous = openedOnce.FirstOrDefault(entry => entry.Alias == alias);
                    if (previous != null) openedOnce.Remove(previous);
                }
            }
            string message = windows.LaunchResolved(candidate, cancellation);
            if (message != null && capability == Capability.App && consent != null && !consent.Always)
            {
                lock (openedOnce)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (openedOnce.Count >= 32) openedOnce.RemoveLast();
                    openedOnce.AddFirst(candidate);
                }
            }
            return new TurnResult(request.Id, message == null ? TurnState.Unavailable : TurnState.Complete,
                message ?? "Windows couldn’t open that target. Check the target and try again.", completedAction: capability);
        }
    }
}
