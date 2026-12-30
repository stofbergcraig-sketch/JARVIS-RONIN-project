using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private static readonly Regex ClipboardCommand = new Regex(
            @"\A(?<action>calculate|tidy|explain)(?: (?:the|my) clipboard| (?:what'?s|the text) on (?:the|my) clipboard)\z",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        internal static string ClipboardPreview(string action, string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return "The clipboard has no plain text.";
            if (text.Length > 12000) return "Copy up to 12,000 characters for a preview.";
            if (action == "tidy")
                return String.Join(Environment.NewLine, Regex.Split(text.Trim(), @"\r\n|\r|\n").Select(line => line.TrimEnd()));
            if (action == "calculate" || (action == "explain" && text.Length <= 240))
            {
                if (text.Length > 240 || text.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    return "Copy one calculation up to 240 characters.";
                var request = new CommandRequest(Guid.NewGuid(), CommandSource.Desktop, CommandScope.LocalSystem,
                    "Calculate clipboard", CultureInfo.CurrentCulture);
                var result = Calculator.TryCalculate(request, text, null);
                if (result != null && (action == "calculate" || result.State == TurnState.Complete))
                    return result.Message;
                if (action == "calculate") return "Copy an expression such as (8 + 4) × 3.";
            }
            Uri address;
            if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out address) &&
                (address.Scheme == "http" || address.Scheme == "https"))
                return "This text is a web address on " + address.IdnHost + ". " + RoninIdentity.Display + " hasn't opened it.";
            int lines = Regex.Split(text, @"\r\n|\r|\n").Length;
            int words = Regex.Matches(text, @"\S+").Count;
            return "Plain text · " + words + " words · " + lines + " lines · " + text.Length +
                " characters. Try “Tidy my clipboard” to preview a cleaned copy.";
        }

        private bool TryClipboardReview(string text, bool fromComposer)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.', '?', '!').Trim());
            var match = ClipboardCommand.Match(phrase);
            if (!match.Success) return false;
            if (fromComposer) command.Clear();
            string action = match.Groups["action"].Value.ToLowerInvariant();
            string contents;
            try { contents = Clipboard.GetText(TextDataFormat.UnicodeText); }
            catch (ExternalException) { ShowState("Clipboard busy"); return true; }
            string preview = ClipboardPreview(action, contents);
            if (voice != null) { CancelVoice(); voice.SuspendWake(true); }
            try
            {
                using (var dialog = UtilityWindow("Clipboard preview · local", new Size(520, 290)))
                {
                    if (!SystemInformation.HighContrast) dialog.BackColor=PanelStyle.Canvas;
                    var context = new Label { Text="Local preview   ·   Your clipboard stays unchanged until you copy.",
                        Dock=DockStyle.Top, Height=44, TextAlign=ContentAlignment.MiddleLeft, ForeColor=SystemInformation.HighContrast ? ink : PanelStyle.Primary };
                    var box = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Local clipboard preview", Text = preview,
                        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle=BorderStyle.FixedSingle, BackColor = SystemInformation.HighContrast ? surface : PanelStyle.Field, ForeColor = ink };
                    var actions = Grid(2, 1);
                    actions.Dock = DockStyle.Bottom;
                    actions.Height = 42;
                    actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                    actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                    var copy = MakeButton("Copy preview", false);
                    copy.Visible = action == "tidy" && contents.Length <= 12000 && !String.IsNullOrWhiteSpace(contents);
                    copy.Click += delegate {
                        try { Clipboard.SetText(preview); copy.Text = "Copied"; }
                        catch (ExternalException) { copy.Text = "Try copying again"; }
                    };
                    var close = MakeButton("Close", false);
                    close.DialogResult = DialogResult.Cancel;
                    dialog.CancelButton = close;
                    actions.Controls.Add(copy, 0, 0);
                    actions.Controls.Add(close, 1, 0);
                    dialog.Controls.Add(box);
                    PanelStyle.Action(copy,true);
                    PanelStyle.Action(close);
                    dialog.Controls.Add(context);
                    dialog.Controls.Add(actions);
                    dialog.ResumeLayout(true);
                    dialog.ShowDialog(this);
                }
            }
            finally { if (voice != null && !closing) voice.SuspendWake(false); }
            return true;
        }
    }
}
