using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // Called after the same source, pending-approval and busy checks as
        // Personal tools. Do not let aliases re-enter Submit or become a
        // fallback OS command when a view is closed or unavailable.
        private bool TryShowcase(ref string text, CommandSource source, bool fromComposer)
        {
            var commandText = Lexicon.Resolve(text);
            if (commandText==null) return false;
            if (commandText.Length==0)
            {
                ShowState("Which view? Try “Show off CAD”, “Show me films”, “Display stock” or “Reveal stories”.");
                return true;
            }
            // Preserve existing scoped reads, question context and explicit
            // Work chat requests. No view takes their place or grants access.
            if (commandText=="list reminders" || commandText=="show me my agenda")
            {
                if (!DailyBriefing.Matches(text) && IntentRouter.Route(new CommandRequest(
                    System.Guid.NewGuid(),source,CommandScope.LocalSystem,text,System.Globalization.CultureInfo.CurrentCulture))==null)
                    text=commandText;
                return false;
            }
            if ((commandText=="open work chat settings" && WorkChatRequest(text)) ||
                (commandText=="open heard phrases" && HistoryQuery(PersonalToolInfo.Request(text))) ||
                (commandText=="open file browser" && DescriptionQuery.ParseRequest(PersonalToolInfo.Request(text))!=null))
                return false;
            if (fromComposer) command.Clear();
            // Resolve exact named views before general noun handlers. In
            // particular "document studio" is not a document named Studio.
            switch(commandText)
            {
                case "open calendar": ShowWeek(null); return true;
                case "list protocols": TryFilmProtocol(FilmProtocol.Help,text,source); return true;
                case "tour this page": TourCommand(commandText); return true;
                case "open document studio": OpenStudio(null,System.EventArgs.Empty); return true;
                case "open lecture search":
                    ShowPlannerWindow(()=>new LectureSearch(assistant.DataDirectory,surface,ink,accent));
                    return true;
            }
            if (TrySettingsNavigation(commandText,false) || TryCadShow(commandText,source,false) ||
                TryShowReel(commandText,source) || TryMission(commandText,source) ||
                TryLesson(commandText,source) || TryPlannerAndNotebook(commandText,source) ||
                TryResponsibilities(commandText,source) || StudioCommand(commandText,source) ||
                TryPilotCommand(commandText,source,false) || TryEngineeringViewer(commandText,false)) return true;
            ShowState("This view is unavailable. Try “Open the command guide”.");
            return true;
        }
    }
}
