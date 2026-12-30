using System;
using System.Threading.Tasks;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly MemoryWatch watch;
        private TurnState? lastOutcome;

        private enum CheckRequest { None, Start, Stop, StopAll, Status, Result }

        private static CheckRequest MemoryRequest(string text)
        {
            if (text.Length > 128) return CheckRequest.None;
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text)
                .TrimEnd('.', '!', '?', ' ').Replace('’', '\'').ToLowerInvariant());
            switch (phrase)
            {
                case "monitor ram": case "monitor my ram": case "monitor my memory":
                case "check ram in the background": case "check my ram in the background":
                case "start a ram check": case "start monitoring ram": case "monitor ram for 15 seconds":
                    return CheckRequest.Start;
                case "cancel ram check": case "cancel the ram check": case "stop monitoring ram":
                case "stop monitoring my ram": case "stop the ram check": case "cancel my ram check":
                    return CheckRequest.Stop;
                case "stop all tasks": return CheckRequest.StopAll;
                case "ram check status": case "are you still monitoring ram": case "is the ram check running":
                case "how many ram readings have you taken": case "how many readings have you taken":
                    return CheckRequest.Status;
                case "what did the ram check find": case "what did the ram check show":
                case "how's my ram check going": case "how is my ram check going":
                case "how's the ram check going": case "how is the ram check going":
                case "what's the status of my ram check": case "what are the results of the ram check":
                case "has the ram check finished": case "show my last ram check": case "ram check results":
                    return CheckRequest.Result;
                default: return CheckRequest.None;
            }
        }

        private bool HandleMemoryCheck(string text, bool composer, CommandSource? source = null)
        {
            var request = MemoryRequest(text);
            if (request == CheckRequest.None) return false;
            if (composer) command.Clear();
            if (source.HasValue) Append("You", text, ink);
            if (request == CheckRequest.StopAll) StopTurn(true);
            if (request == CheckRequest.Stop || request == CheckRequest.StopAll)
            {
                if (watch.Running)
                {
                    watch.Cancel();
                    return true; // RunWatch owns the single terminal announcement.
                }
                if (request == CheckRequest.StopAll) return true;
            }
            if (request == CheckRequest.Start && !watch.Running && allowed)
                RunWatch(source);
            else
                CheckReply(!allowed ? "RAM readings are disabled." :
                    request == CheckRequest.Result ? watch.Result : watch.Status, source);
            return true;
        }

        private void CheckReply(string message, CommandSource? source)
        {
            Append(HermesTheme.AssistantName, message, ink);
            // A progress query must not take ownership of a concurrent conversation.
            if (hasTurn || launchRequest != null) return;
            lastReply = message;
            if (voice != null && source.HasValue && !voice.IsTurnActive)
            {
                var id = Guid.NewGuid();
                BeginTurnVoice(source.Value, id);
                CompleteTurnVoice(new TurnResult(id, TurnState.Complete, message));
            }
            UpdateActions();
        }

        private async void RunWatch(CommandSource? source)
        {
            Task<string> work = watch.RunAsync();
            var id = watch.Id;
            RefreshWatch();
            if (!work.IsCompleted) CheckReply("RAM check started. Six readings over 15 seconds. Cancel in Tasks.", source);
            string summary = await work;
            if (!closing && !IsDisposed && watch.Id == id)
                CheckReply(summary, null);
        }
    }
}
