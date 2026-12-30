using System;
using System.Linq;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool TryFilmProtocol(FilmProtocol protocol, string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            if (protocol == FilmProtocol.None) return false;

            Append("You", text, ink);
            string reply;
            switch (protocol)
            {
                case FilmProtocol.Home:
                    if (settings != null) BeginIntro(false);
                    reply = Homecoming(DateTime.UtcNow);
                    break;
                case FilmProtocol.Systems:
                    if (settings != null) BeginIntro(false);
                    reply = "Microphone " + (MicrophoneBlocked ? "muted" : "enabled") +
                        ", voice " + (QuietSpeech ? "muted" : "at " + orbVolume.Level + "%") +
                        ". " + (OrbFileCount == 0 ? "No files attached." :
                            OrbFileCount == 1 ? "One file attached." : OrbFileCount + " files attached.");
                    break;
                case FilmProtocol.SuitUp:
                case FilmProtocol.StandDown:
                    reply = SetSuitHud(protocol == FilmProtocol.SuitUp);
                    break;
                case FilmProtocol.Assemble:
                    // Keep the real preview and its confirmation step.
                    OpenWorkspaceManager("default", false, source);
                    return true;
                case FilmProtocol.Briefing:
                    workQuestion = null;
                    RunBriefing(false, source);
                    return true;
                case FilmProtocol.Impact:
                    reply = "Your calendar is unavailable.";
                    if (settings != null)
                    {
                        try { reply = Countdown(DateTime.UtcNow, settings.ListScheduled(), null); }
                        catch (Exception ex) { if (!Program.IsStorageError(ex)) throw; }
                    }
                    break;
                case FilmProtocol.Party:
                    core.Celebrate(true);
                    reply = core.Celebrating ? AddressLine("House party protocol engaged. I'll spare the ceiling, sir.") :
                        "The fireworks are on hold whilst animations are off.";
                    break;
                case FilmProtocol.EndParty:
                    core.Celebrate(false);
                    reply = "Party over. The ceiling survived.";
                    break;
                case FilmProtocol.Help:
                    reply = "Wake up, Daddy's home — welcome, next reminder time and Back in Black in Brave.\n" +
                        "Play a tune — open AC/DC's Back in Black in Brave.\n" +
                        "Run a systems check — microphone, voice and files.\n" +
                        "Suit up or stand down — turn the voice HUD on or off.\n" +
                        "Avengers, assemble — preview your workspace.\n" +
                        "Mission briefing — today's agenda. Time to impact — next reminder.\n" +
                        "House party protocol — fireworks. Party's over — stop them.";
                    break;
                default: return false;
            }

            ReportAttachment(reply, ShouldReadAttachment(source));
            if (protocol == FilmProtocol.Home && source == CommandSource.Voice && voice != null &&
                assistant.Preferences.HandsFree && !MicrophoneBlocked && !QuietSpeech && orbVolume.Level > 0)
                voice.ListenAfterReply();
            return true;
        }

        private string Homecoming(DateTime now)
        {
            string greeting = AddressLine("Welcome home, sir. ");
            // Announce timing only. A reminder's contents may be private.
            if (settings != null)
            {
                try
                {
                    var next = settings.ListScheduled().Where(i => !i.Timer && i.DueUtc >= now)
                        .OrderBy(i => i.DueUtc).FirstOrDefault();
                    if (next != null && next.DueUtc.ToLocalTime().Date == now.ToLocalTime().Date)
                        return greeting + "Your next reminder is at " + next.DueUtc.ToLocalTime().ToString("HH:mm") + ".";
                }
                catch (Exception ex) { if (!Program.IsStorageError(ex)) throw; }
            }
            return greeting + "Shall we get to work, or are we calling it research again?";
        }

        private string SetSuitHud(bool enabled)
        {
            if (settings == null || !storageAvailable) return "I can't save HUD settings at the moment.";
            if (controlOptions.HudEnabled != enabled)
            {
                var next = controlOptions.Copy();
                next.HudEnabled = enabled;
                string error = SaveControlChanges(next);
                if (!String.IsNullOrEmpty(error)) return error;
            }
            else ApplyVoiceHud();
            return enabled ? AddressLine("Voice HUD enabled. Armour sold separately, sir.") : "Voice HUD disabled. Standing down.";
        }
    }
}
