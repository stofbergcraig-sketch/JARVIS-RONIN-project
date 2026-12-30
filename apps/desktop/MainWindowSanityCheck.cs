using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    // There is no saved consent, generic "yes" route or model permission. The caller
    // keeps the exact target, and the existing action/permission checks still run.
    internal sealed class SanityCheck : Form
    {
        internal static bool Open(Form owner)
        {
            return owner.OwnedForms.Any(f => f is SanityCheck || Open(f));
        }

        internal static void Dismiss(Form owner)
        {
            foreach (var child in owner.OwnedForms)
                if (child is SanityCheck) child.DialogResult = DialogResult.Cancel;
                else Dismiss(child);
        }

        private SanityCheck(string action, string consequence, string alternative)
        {
            SuspendLayout();
            PlannerStyle.Window(this, "Sanity Check", new Size(486,244), new Size(340,216));
            MinimizeBox = MaximizeBox = false;
            var grid = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(16)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
            var detail = new TextBox {
                Name = "Consequence", AccessibleName = "Consequence and safer option",
                Text = consequence + "\r\n\r\n" + alternative, BorderStyle = BorderStyle.None,
                Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
                TabStop = false, BackColor = BackColor, ForeColor = ForeColor
            };
            Paper.NativeDetail(detail);
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var keep = PlannerStyle.Button("Cancel", () => DialogResult = DialogResult.Cancel);
            var approve = PlannerStyle.Button(action, () => DialogResult = DialogResult.OK);
            approve.Name = "Proceed";
            keep.Name = "Keep";
            row.Controls.Add(keep);
            row.Controls.Add(approve);
            grid.Controls.Add(detail,0,0);
            grid.Controls.Add(row,0,1);
            Controls.Add(grid);
            CancelButton = AcceptButton = keep;
            ResumeLayout(true);
            Shown += delegate { keep.Focus(); };
        }

        internal static bool Confirm(Form owner, string action, string consequence, string alternative)
        {
            // Embedded settings are child controls. Associate confirmations with
            // the actual top-level window so close, focus and cancellation agree.
            var frame = owner.TopLevelControl as Form ?? owner;
            if (owner.IsDisposed || owner.Disposing || frame.IsDisposed || frame.Disposing || Open(frame)) return false;
            using (var review = new SanityCheck(action, consequence, alternative))
                return review.ShowDialog(frame) == DialogResult.OK && !owner.IsDisposed && !owner.Disposing;
        }

        internal static bool ReviewLaunches(Form owner, RoutinePlan plan)
        {
            var names = plan.Steps.Where(s => s.AppAlias != null).Select(s => s.AppAlias).ToArray();
            return names.Length < 3 || Confirm(owner, "Continue",
                "Starting " + string.Join(", ", names) + " together can slow other work. Stopping halfway leaves opened apps running.",
                "Cancel and open the most important app first, or continue with the usual permissions.");
        }

        internal static string Advice(string input)
        {
            if (string.IsNullOrWhiteSpace(input) || input.Length > CommandRequest.MaxTextLength) return null;
            var text = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(input).TrimEnd(' ','.','!','?').ToLowerInvariant());
            text = Regex.Replace(text, @"\A(?:please )?(?:(?:could|can|would|will) you (?:please )?)?", "");
            if (text == "sanity check" || text == "what is sanity check" || text == "what's sanity check")
                return "I pause before risky changes, sir. Try “Sanity check deleting files” or ask to launch three apps together. You can always cancel the review.";
            text = Regex.Replace(text, @"\A(?:sanity check(?: on)?|review the risk of)(?:[,:]?\s+)", "");
            // Detaching a slot leaves the original on disk. Do not intercept the orb's own requests.
            if (Regex.IsMatch(text, @"\Adelete (?:the )?routine\b|\Aremove (?:both files|file (?:one|two|1|2)|the (?:first|second) file|(?:that|this|the) file from (?:your|the) orb)\z")) return null;
            // These operations have no execution path. Give guidance locally and never
            // reflect file names, command lines or other potentially private arguments.
            if (Regex.IsMatch(text, @"\A(?:(?:permanently )?(?:delete|deleting|erase|wipe|remove|purge|clear|destroy) (?:everything\b|all\z|(?:.*\b)?(?:files?|folders?|directory|directories|downloads|drive|disk|backups?|scripts?|source code|repository|database|recycle bin)\b|[a-z]:\\|.*\.[a-z0-9]{1,8}\z)|empty (?:the |my )?recycle bin|format (?:the |my |this )?(?:drive|disk|[a-z]:)|rm -[rf]+\b|del /[sq]\b)"))
                return "That could permanently remove files, sir. I haven’t deleted anything. Review the selection in File Explorer, back up anything important, then use the Recycle Bin where available.";
            if (Regex.IsMatch(text, @"\A(?:(?:overwrite|overwriting|replace|replace all|write over|save over|truncate) (?:.*\b(?:files?|code|script|project|database|document|original|copy|folder|source)\b|[a-z]:\\|.*\.[a-z0-9]{1,8}\z)|git (?:reset --hard|clean -[a-z]*f|push --force)\b)"))
                return "That could replace work you still need, sir. Nothing was changed. Save a separate copy or commit your current work first, then compare the changes.";
            if (Regex.IsMatch(text, @"\A(?:(?:run|start|launch|execute|kick off|running) (?:.*\b(?:build|compilation|stress test|benchmark|training run|render)\b)|(?:compile|rebuild|build) (?:the |my |a |this )?(?:whole |entire |full |local )*(?:project|solution|codebase|repository|app)\b|dotnet (?:build|publish)\b|npm run build\b)"))
                return "A full build or intensive run could tie up memory and slow your PC, sir. I haven’t started one. Check RAM usage first and run a small test in your editor.";
            if (Regex.IsMatch(text, @"\A(?:force[- ]?(?:quit|close|stop)|kill (?:all |the )?(?:process|app)|taskkill|shutdown|shut down (?:my |the )?(?:pc|computer)|restart (?:my |the )?(?:pc|computer))\b"))
                return "That could lose unsaved work, sir. Nothing was stopped. Save your changes first, then close each app normally.";
            return null;
        }
    }

    internal sealed partial class MainWindow
    {
        private bool TrySanityCheck(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            var reply = SanityCheck.Advice(text);
            if (reply == null) return false;
            Append("You", "Sanity check", ink);
            ReportLocalReply(AddressLine(reply),source);
            return true;
        }

        private bool ReviewScheduleChange(CommandRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Text)) return true;
            long id;
            if (TurnSession.IsUndoRequest(request.Text))
            {
                var undo=session.UndoCreation;
                if (undo==null) return true;
                id=undo.Id;
            }
            else
            {
                if (request.Text.IndexOf("cancel",StringComparison.OrdinalIgnoreCase)<0) return true;
                var proposal = IntentRouter.Route(request);
                if (proposal == null || proposal.ToolId != LocalTools.Id(Capability.CancelScheduled)) return true;
                id = (long)proposal.Arguments["id"];
            }
            try
            {
                if (settings == null || !storageAvailable) return false;
                var item = settings.ListScheduled().FirstOrDefault(s => s.Id == id);
                if (item == null) return true; // normal no-such-item reply
                string label = (item.Timer ? "Timer" : "Reminder") + " #" + id + " at " +
                    item.DueUtc.ToLocalTime().ToString("ddd d MMM HH:mm") + " · " + item.Message;
                return SanityCheck.Confirm(this, "Remove", label + "\r\nThis alert will no longer go off.",
                    item.Timer ? "Cancel to keep it running." : "Cancel and edit the time in Calendar if you still need the reminder.");
            }
            catch (Exception ex) { if (!Program.IsStorageError(ex)) throw; return false; }
        }
    }
}
