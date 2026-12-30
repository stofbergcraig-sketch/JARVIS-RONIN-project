using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly ThoughtCheckpoint checkpoint = new ThoughtCheckpoint();
        private IntPtr previousAppWindow;
        private uint previousAppPid;
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

        // WM_ACTIVATE provides the previously active window when the user clicks the composer.
        // Keep its identity in memory. Read an app name only when the user starts a checkpoint.
        private void TrackPreviousApp(IntPtr previous)
        {
            uint pid;
            if (previous == IntPtr.Zero || GetWindowThreadProcessId(previous, out pid) == 0) return;
            using (var self = Process.GetCurrentProcess())
                if (pid == self.Id) return;
            previousAppWindow = previous;
            previousAppPid = pid;
        }

        private string CheckpointApp()
        {
            uint pid;
            var current = GetForegroundWindow();
            if (GetWindowThreadProcessId(current, out pid) == 0) return null;
            using (var self = Process.GetCurrentProcess())
                if (pid == self.Id && (previousAppWindow == IntPtr.Zero ||
                    GetWindowThreadProcessId(previousAppWindow, out pid) == 0 || pid != previousAppPid)) return null;
            try
            {
                using (var active = Process.GetProcessById((int)pid))
                {
                    string name = active.ProcessName.ToLowerInvariant();
                    switch (name)
                    {
                        case "explorer": return "file explorer";
                        case "ms-teams": return "microsoft teams";
                        case "msedge": return "microsoft edge";
                        case "winword": return "microsoft word";
                        case "chrome": return "google chrome";
                    }
                    return LocalTools.ValidAlias(name) ? name : null;
                }
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (Win32Exception) { return null; }
        }

        private bool HandleCheckpoint(string text, CommandSource source, bool fromComposer, out CommandRequest review)
        {
            review = null;
            string response, reopen = null;
            bool changed = false;
            try
            {
                string phrase = IntentRouter.CommandText(text).TrimEnd('.', '!', '?').ToLowerInvariant();
                bool discard = !checkpoint.Pending && (phrase == "discard saved thought" || phrase == "forget my thought" || phrase == "discard that thought");
                bool replace = checkpoint.Pending && !checkpoint.AwaitingNote &&
                    (phrase == "save this note" || phrase == "save it" || phrase == "save thought" || phrase == "save that thought");
                if ((discard || replace) && storageAvailable && settings != null && settings.ReadCheckpoint() != null &&
                    !SanityCheck.Confirm(this,discard ? "Discard" : "Replace",
                        "You have one saved thought. This will remove the old note and its app reference.",
                        "Cancel, ask “Where was I?” and copy the previous thought before you change it."))
                {
                    checkpoint.Cancel();
                    response = "I kept your saved thought.";
                }
                else response = checkpoint.Handle(text, storageAvailable ? settings : null, CheckpointApp, out changed, out reopen);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                response = "Local thought storage is unavailable.";
            }
            if (response == null) return false;
            if (fromComposer) command.Clear();
            if (changed) ClearActionUndo();
            workQuestion = null;
            if (reopen != null)
            {
                review = new CommandRequest(Guid.NewGuid(), source, CommandScope.LocalSystem, "Reopen that app",
                    CultureInfo.GetCultureInfo("en-GB"), reviewedApp: reopen);
                return true;
            }
            Append("You", text, ink);
            Append(HermesTheme.AssistantName, response, ink);
            ShowState("Ready");
            lastReply = response;
            if (voice != null)
            {
                BeginTurnVoice(source);
                ApplyVoiceSettings();
                if (checkpoint.AwaitingReply && source == CommandSource.Voice && assistant.Preferences.HandsFree)
                {
                    conversationInvitation = true;
                    followUps = Math.Max(1, followUps);
                }
                CompleteTurnVoice(new TurnResult(Guid.NewGuid(), TurnState.Complete, response));
            }
            UpdateActions();
            return true;
        }
    }
}
