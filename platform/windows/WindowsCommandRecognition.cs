using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Media.Devices;
using Windows.Media.SpeechRecognition;
using Hermes.Core;

namespace Hermes.Platform
{
    // A local grammar fallback when the desktop dictation engine is unavailable.
    internal static class WindowsCommandRecognition
    {
        private static readonly string[] Commands =
        {
            "how much ram am i using", "ram usage", "how much memory am i using", "memory usage",
            "cpu usage", "gpu usage", "vram usage",
            "monitor ram", "ram check status", "ram check results", "cancel ram check", "stop monitoring ram",
            "what is using the most ram", "volume", "what time is it", "list reminders",
            "have i got any reminders", "do i have any reminders", "what reminders do i have",
            "check the calendar for reminders", "check my calendar for reminders", "i've got any reminders",
            "remove that file from your orb", "detach the file",
            "compare these", "compare both files", "what changed between these", "remove file one", "remove file two", "remove file three", "remove file four", "clear attachments", "clear both attachments", "clear all attachments", "compare all four",
            "hold that thought", "where was i", "save thought", "save this note", "save it", "discard saved thought", "reopen that app", "cancel",
            "catch that", "empty my inbox", "review my thoughts", "dismiss", "make it a reminder", "finish reviewing",
            "remember that", "remember this exchange", "what did i ask last time",
            "open microsoft teams", "open teams", "open great launcher", "open file explorer", "open calculator", "open it once",
            "open prime", "open netflix", "put netflix on", "put prime video on", "show my timers", "show my reminders",
            "turn down the volume", "turn up the volume", "turn the volume down", "turn the volume up",
            "lower the volume", "raise the volume", "volume up", "volume down",
            "turn it down", "turn it up", "turn your voice down", "turn your voice up",
            "mute system volume", "unmute system volume", "make it quieter", "make it louder",
            "what is the time", "tell me the time", "what is the volume", "check the volume", "what reminders do i have",
            "what can i say", "what can you do", "how are you", "hello", "good morning", "good afternoon", "good evening", "thank you",
            "one sec", "one sec ronin", "one second ronin", "i'm back", "i'm back ronin", "i am back", "i am back ronin",
            "take a five minute break", "lock in for forty five minutes",
            "pause break timer", "resume break timer", "cancel break timer", "break timer status",
            "pause focus timer", "resume focus timer", "cancel focus timer", "focus timer status",
            "clear my screen", "restore my screen", "go on",
            "list timers", "open steam", "open brave", "open brave browser", "what is twelve plus six", "set a timer for fifteen minutes", "open spotify", "open gmail in brave", "stop", "let's talk", "that's all"
        };

        private static readonly string[] StandardCommands = Commands
            .Concat(LocalIntents.LaunchAliases.Keys.Select(alias => "open " + alias))
            .Concat(LocalIntents.SpokenDestinations.SelectMany(alias => new[] {
                "launch " + alias, "pull up " + alias, "open " + alias
            }))
            .Concat(new[] { "fire up steam", "watch netflix", "watch prime video", "watch disney plus", "put disney plus on", "what timers are running" })
            .Concat(LocalIntents.SpokenCloseCommands)
            .Concat(LocalIntents.SpokenCloseAlternatives)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        internal static bool IsAvailable
        {
            get
            {
                try { return FindLanguage() != null; }
                catch (ExternalException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
                catch (InvalidOperationException) { return false; }
            }
        }

        internal static string[] CopyCommands(string[] approvedApps = null)
        {
            if (approvedApps == null || approvedApps.Length == 0)
                return (string[])StandardCommands.Clone();
            return StandardCommands.Concat(approvedApps.SelectMany(alias => new[] { "open " + alias, "close app " + alias }))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static Language FindLanguage()
        {
            var languages = SpeechRecognizer.SupportedGrammarLanguages;
            return languages.FirstOrDefault(l => l.LanguageTag == "en-GB") ??
                languages.FirstOrDefault(l => l.LanguageTag.StartsWith("en-", StringComparison.OrdinalIgnoreCase));
        }

        internal static async Task<bool> CheckGrammar()
        {
            var language = FindLanguage();
            if (language == null)
                return false;
            using (var engine = new SpeechRecognizer(language))
            {
                SetGrammar(engine, StandardCommands);
                var outcome = await Await(engine.CompileConstraintsAsync(), CancellationToken.None, 8).ConfigureAwait(false);
                return outcome.Status == SpeechRecognitionResultStatus.Success;
            }
        }

        internal static async Task<AudioOutcome> Recognize(bool wake, CancellationToken token, Action<string> status, string[] approvedApps = null)
        {
            token.ThrowIfCancellationRequested();
            VoicePolicy.RequireLiveAudio();
            var language = FindLanguage();
            if (language == null)
                return new AudioOutcome(null, "Windows has no local English speech grammar. Type instead or add Speech in Windows.", true);
            using (var engine = new SpeechRecognizer(language))
            using (var capture = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var phrases = wake ? (VoicePolicy.ShortWake ? WindowsSpeech.WakePhrases : new[] { RoninIdentity.FullWake })
                    .Concat(WindowsSpeech.WakeDistractors).Concat(WindowsSpeech.WakeDistractors.Select(x => "hey " + x)).ToArray()
                    : CopyCommands(approvedApps);
                SetGrammar(engine, phrases);
                var compilation = await Await(engine.CompileConstraintsAsync(), token, 8).ConfigureAwait(false);
                if (compilation.Status != SpeechRecognitionResultStatus.Success)
                    return new AudioOutcome(null, "Windows could not prepare offline voice commands. Type instead.", true);
                engine.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(5);
                engine.Timeouts.EndSilenceTimeout = TimeSpan.FromMilliseconds(wake ? 460 : SpeechEndpoint.EndSilenceMilliseconds);
                engine.Timeouts.BabbleTimeout = TimeSpan.FromSeconds(4);
                TypedEventHandler<SpeechRecognizer, SpeechRecognizerStateChangedEventArgs> changed = (_, args) =>
                {
                    if (args.State == SpeechRecognizerState.Capturing)
                        status(wake ? "Wake listening · microphone active." : "Listening for a local command · microphone active.");
                    else if (!wake && args.State == SpeechRecognizerState.SpeechDetected)
                        status("Recording · microphone active.");
                    else if (!wake && args.State == SpeechRecognizerState.Processing)
                        status("Transcribing…");
                };
                TypedEventHandler<object, DefaultAudioCaptureDeviceChangedEventArgs> device = (_, __) =>
                {
                    try { capture.Cancel(); }
                    catch (ObjectDisposedException) { }
                };
                engine.StateChanged += changed;
                MediaDevice.DefaultAudioCaptureDeviceChanged += device;
                try
                {
                    if (wake)
                        return await ListenForWake(engine.ContinuousRecognitionSession, capture.Token).ConfigureAwait(false);
                    var result = await Await(engine.RecognizeAsync(), capture.Token, 14).ConfigureAwait(false);
                    if (result.Status != SpeechRecognitionResultStatus.Success ||
                        (result.Confidence != SpeechRecognitionConfidence.High && result.Confidence != SpeechRecognitionConfidence.Medium) ||
                        string.IsNullOrWhiteSpace(result.Text) ||
                        !phrases.Contains(result.Text.Trim().TrimEnd('.', '?', '!'), StringComparer.OrdinalIgnoreCase))
                        return new AudioOutcome(null, "I didn't catch a local command. Try “What time is it?” or type.");
                    return new AudioOutcome(result.Text.Trim().TrimEnd('.', '?', '!'), "Voice ready.");
                }
                catch (OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    return AudioOutcome.DefaultMicrophoneChanged();
                }
                catch (TimeoutException)
                {
                    return new AudioOutcome(null, "Listening timed out. Use Talk or type.");
                }
                finally
                {
                    MediaDevice.DefaultAudioCaptureDeviceChanged -= device;
                    engine.StateChanged -= changed;
                }
            }
        }

        private static void SetGrammar(SpeechRecognizer engine, string[] phrases)
        {
            // The default with no constraints is a web service. Always install an explicit local list.
            engine.Constraints.Add(new SpeechRecognitionListConstraint(phrases));
        }

        private static async Task<AudioOutcome> ListenForWake(SpeechContinuousRecognitionSession session, CancellationToken token)
        {
            var hit = Signal<bool>();
            var complete = Signal<SpeechRecognitionResultStatus>();
            var stop = Signal<bool>();
            TypedEventHandler<SpeechContinuousRecognitionSession, SpeechContinuousRecognitionResultGeneratedEventArgs> result =
                (_, update) =>
                {
                    if (update.Result.Status == SpeechRecognitionResultStatus.Success &&
                        update.Result.Confidence == SpeechRecognitionConfidence.High &&
                        WindowsSpeech.IsWake(update.Result.Text.TrimEnd('.', '?', '!'), 1))
                        hit.TrySetResult(true);
                };
            TypedEventHandler<SpeechContinuousRecognitionSession, SpeechContinuousRecognitionCompletedEventArgs> ended =
                (_, update) => complete.TrySetResult(update.Status);
            session.ResultGenerated += result;
            session.Completed += ended;
            try
            {
                session.AutoStopSilenceTimeout = TimeSpan.FromMinutes(10);
                await Await(session.StartAsync(), token, 6).ConfigureAwait(false);
                using (token.Register(() => stop.TrySetResult(true)))
                {
                    var winner = await Task.WhenAny(hit.Task, complete.Task, stop.Task).ConfigureAwait(false);
                    if (winner != complete.Task)
                    {
                        try { await Await(session.CancelAsync(), CancellationToken.None, 2).ConfigureAwait(false); }
                        catch (InvalidOperationException) { }
                        catch (TimeoutException) { }
                    }
                    token.ThrowIfCancellationRequested();
                    if (hit.Task.IsCompleted)
                        return new AudioOutcome(null, "Wake detected.", false, true);
                    var completion = await complete.Task.ConfigureAwait(false);
                    if (completion == SpeechRecognitionResultStatus.TimeoutExceeded || completion == SpeechRecognitionResultStatus.Success)
                        return new AudioOutcome(null, null);
                    return new AudioOutcome(null, "Wake stopped. Use Talk or Voice settings to reconnect.", true);
                }
            }
            finally
            {
                session.Completed -= ended;
                session.ResultGenerated -= result;
            }
        }

        private static Task<T> Await<T>(IAsyncOperation<T> operation, CancellationToken token, int seconds)
        {
            var done = Signal<T>();
            operation.Completed = (value, _) =>
            {
                try { done.TrySetResult(value.GetResults()); }
                catch (Exception error) { done.TrySetException(error); }
            };
            return Limit(operation, done, token, seconds);
        }

        private static Task<bool> Await(IAsyncAction operation, CancellationToken token, int seconds)
        {
            var done = Signal<bool>();
            operation.Completed = (value, _) =>
            {
                try { value.GetResults(); done.TrySetResult(true); }
                catch (Exception error) { done.TrySetException(error); }
            };
            return Limit(operation, done, token, seconds);
        }

        private static async Task<T> Limit<T>(IAsyncInfo operation, TaskCompletionSource<T> done, CancellationToken token, int seconds)
        {
            var stopped = Signal<bool>();
            using (token.Register(() => stopped.TrySetResult(true)))
            using (var timeout = new CancellationTokenSource())
            {
                var first = await Task.WhenAny(done.Task, stopped.Task, Task.Delay(TimeSpan.FromSeconds(seconds), timeout.Token))
                    .ConfigureAwait(false);
                timeout.Cancel();
                if (first != done.Task)
                {
                    if (!done.TrySetCanceled() && done.Task.IsFaulted)
                        GC.KeepAlive(done.Task.Exception);
                    try { operation.Cancel(); }
                    catch (ExternalException) { }
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("Windows speech operation exceeded its deadline.");
                }
                return await done.Task.ConfigureAwait(false);
            }
        }

        private static TaskCompletionSource<T> Signal<T>()
        {
            return new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
