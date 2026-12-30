using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed class AssistantRuntime
    {
        internal readonly SettingsStore Store;
        internal readonly ConversationEngine Engine;
        private readonly string dataDirectory;
        internal string DataDirectory { get { return dataDirectory; } }
        internal readonly GemmaConversationProvider Chat = new GemmaConversationProvider(automatic:true);
        internal AssistantPreferences Preferences { get; private set; }
        internal CommandRequest LastQuestion;
        internal TurnResult LastAnswer;

        internal AssistantRuntime(SettingsStore store, string dataDirectory, ConversationEngine engine)
        {
            Store = store;
            Engine = engine;
            this.dataDirectory = dataDirectory;
            Engine.ProjectDirectory = dataDirectory;
            Preferences = store.GetAssistantPreferences();
            Preferences.VoiceVolume = 25; // A predictable launch gain, independent of Windows output.
            PublishPreferences();
            Engine.Configure(Chat, false);
        }

        internal AssistantPreferences EditPreferences()
        {
            var next = Store.GetAssistantPreferences();
            next.VoiceVolume = Preferences.VoiceVolume;
            return next;
        }

        internal void Apply(AssistantPreferences next)
        {
            Store.SaveAssistantPreferences(next);
            // Updating speech or appearance must not clear chat history.
            Preferences = next;
            PublishPreferences();
        }

        private void PublishPreferences()
        {
            // Use automatic routing even for legacy profiles without migrating saved settings.
            Chat.Preference = (ReplyPreference)Preferences.ChatRoute;
            Preferences.AutoChat = true;
            Preferences.LightConversation = false;
            DesktopButton.SetHoverAppearance((ButtonHoverEffect)Preferences.ButtonHover, Preferences.ReduceMotion);
            PublishDialogue();
            Engine.AllowDebriefs(Preferences.CalendarDebrief);
            Engine.CommandsOnly=Preferences.CommandsOnly;
            VoicePolicy.ShortWake = Preferences.ShortWake;
            VoicePolicy.StrictWake = Preferences.StrictWake;
            VoicePolicy.Patient = Preferences.Patient;
            VoicePolicy.AdaptiveSpeech = Preferences.AdaptiveSpeech;
        }

        internal DialogueOptions Dialogue { get; private set; }

        internal void PublishDialogue()
        {
            try { Dialogue = Store.ReadDialogue(); }
            catch (System.Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                Dialogue = new DialogueOptions { Address = "" };
            }
            VoicePolicy.NeutralAddress = !string.Equals(Dialogue.Address, "sir", System.StringComparison.OrdinalIgnoreCase);
        }

        internal RecordedVoice OpeningVoice(int mode)
        {
            if (mode == 1) return OpeningAudio.Load(true);
            if (mode != 0) return null;
            return OpeningAudio.Load(VoicePolicy.NeutralAddress);
        }

        internal RecordedVoice StartupVoice()
        {
            return RecordedVoice.LoadSaved(dataDirectory);
        }

        internal void SetStartupVoice(RecordedVoice clip)
        {
            RecordedVoice.Save(dataDirectory, clip);
        }

        internal void ResetContext()
        {
            LastQuestion = null;
            LastAnswer = null;
            Engine.ClearContext();
        }

        internal string RememberLastExchange()
        {
            if (!Store.GetConversationPreferences().Enabled)
                return "Enable saved exchanges in Assistant settings before saving a conversation.";
            if (LastQuestion == null || LastAnswer == null)
                return "There is no recent answer to save. Ask a question first.";
            return Store.SaveConversationExchange(LastQuestion.Id, LastQuestion.Text, LastAnswer.Message)
                ? "Exchange saved on this PC." : "That exchange is already saved or cannot be saved.";
        }
    }
}
