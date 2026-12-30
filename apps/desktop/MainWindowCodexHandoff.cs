using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private static readonly Regex CodexHandoff = new Regex(
            @"\A(?:prepare|draft|open) (?:a )?(?:codex brief|codex handoff|handoff to codex)(?:\s*:\s*(?<draft>[\s\S]+))?[.!?]?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool TryCodexDraft(string text, out string draft)
        {
            var match = CodexHandoff.Match(IntentRouter.CommandText(text).Trim());
            draft = match.Groups["draft"].Value.Trim();
            return match.Success;
        }

        private const int LocalBriefLimit = 1800;
        private static readonly Regex ResultLine = new Regex(@"^(PASS(?:ED)?|FAIL(?:ED)?|ERROR|SKIP(?:PED)?)(?:\s+|$)", RegexOptions.CultureInvariant);
        private static readonly Regex ResultCount = new Regex(@"\b(?:(?<n>\d{1,7})\s+(?<kind>passed|failed|skipped|errors?)|(?<kind>passed|failed|skipped|errors?)\s*:\s*(?<n>\d{1,7}))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Log excerpts are for local review only. The draft receives generated counts, never paths or log text.
        internal static string ReviewCodexTests(string[] files, out string review)
        {
            if (files == null || files.Length == 0 || files.Length > 3)
                throw new InvalidDataException("Select one to three reports.");
            var display = new StringBuilder();
            var continuation = new StringBuilder("Continue from these local test reports. Verify the current build before relying on them.");
            for (int index = 0; index < files.Length; index++)
            {
                string extension = Path.GetExtension(files[index]);
                if (!String.Equals(extension,".txt",StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(extension,".log",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Select a .log or .txt test report.");
                int passed = 0, failed = 0, skipped = 0, failuresShown = 0;
                string totals = null;
                var details = new StringBuilder();
                using (var local = new LocalPaths(files[index],false))
                using (var stream = File.Open(local.Pathname,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var reader = new StreamReader(stream,new UTF8Encoding(false,true)))
                {
                    if (stream.Length > 256*1024) throw new InvalidDataException("Each report must be at most 256 KB.");
                    string line;
                    while ((line=reader.ReadLine())!=null)
                    {
                        if (line.IndexOf('\0')>=0) throw new InvalidDataException("Choose plain text test output.");
                        line = line.Trim();
                        var mark = ResultLine.Match(line);
                        if (mark.Success)
                        {
                            if (mark.Value.StartsWith("PASS",StringComparison.Ordinal)) passed++;
                            else if (mark.Value.StartsWith("SKIP",StringComparison.Ordinal)) skipped++;
                            else
                            {
                                failed++;
                                if (failuresShown++ < 2)
                                    details.AppendLine(line.Length > 96 ? line.Substring(0,95)+"…" : line);
                            }
                        }
                        else if (line.Length <= 300 && (line.StartsWith("=",StringComparison.Ordinal) ||
                            (line.Length > 0 && Char.IsDigit(line[0])) || line.StartsWith("Failed!",StringComparison.OrdinalIgnoreCase) ||
                            line.StartsWith("Passed!",StringComparison.OrdinalIgnoreCase) || line.StartsWith("Tests:",StringComparison.OrdinalIgnoreCase)))
                        {
                            var counts = new StringBuilder();
                            foreach (Match item in ResultCount.Matches(line))
                            {
                                if (counts.Length > 0) counts.Append(", ");
                                counts.Append(item.Groups["n"].Value+" "+item.Groups["kind"].Value.ToLowerInvariant());
                                if (counts.Length > 95) break;
                            }
                            if (counts.Length > 0) totals = counts.ToString();
                        }
                    }
                }
                string summary = passed+failed+skipped > 0 ?
                    "Result lines · "+passed+" passed, "+failed+" failures/errors, "+skipped+" skipped." :
                    "No recognised result lines.";
                if (totals != null) summary += " Last reported totals · "+totals+".";
                string number = "Report "+(index+1);
                display.AppendLine(number+" · "+Path.GetFileName(files[index])).AppendLine(summary).Append(details).AppendLine();
                continuation.AppendLine().Append(number+" · "+summary);
            }
            review = display.ToString();
            return continuation.AppendLine().Append("Investigate any failures, rerun affected tests and identify remaining gaps.").ToString();
        }

        private bool TryCodexHandoff(string text, bool fromComposer)
        {
            string draft;
            if (!TryCodexDraft(text, out draft)) return false;
            if (fromComposer) command.Clear();
            if (voice != null) { CancelVoice(); voice.SuspendWake(true); }
            bool open = false;
            try
            {
                using (var dialog = UtilityWindow("Codex handoff", new Size(655, 422)))
                {
                    var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new Padding(14) };
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
                    layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
                    var explanation = new Label { Dock = DockStyle.Fill, Text =
                        "Copy the brief yourself. Choose Project to open a local folder in Codex. Only the folder path is passed. You decide what to send." };
                    var editor = new TextBox { AccessibleName = "Local Codex brief", Dock = DockStyle.Fill, Multiline = true,
                        ScrollBars = ScrollBars.Vertical, MaxLength = LocalBriefLimit, BackColor = surface, ForeColor = ink };
                    editor.Text = draft.Length != 0 ? draft :
                        "Project or folder:" + Environment.NewLine + "Task:" + Environment.NewLine +
                        "Constraints:" + Environment.NewLine + "How to verify:";
                    var status = new Label { Dock = DockStyle.Fill, AccessibleName = "Clipboard status" };
                    var actions = Grid(5, 1);
                    for (int index = 0; index < 5; index++) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
                    var results = MakeButton("Review tests…",false);
                    results.Click += delegate {
                        using (var picker = new OpenFileDialog { Title="Choose up to three local test reports", Multiselect=true,
                            Filter="Text test reports (*.log, *.txt)|*.log;*.txt", CheckFileExists=true })
                        {
                            if (picker.ShowDialog(dialog)!=DialogResult.OK) return;
                            try
                            {
                                string preview;
                                string addition = ReviewCodexTests(picker.FileNames,out preview);
                                if (MessageBox.Show(dialog,preview+"Reports are unverified. Add a follow-up with counts only to your local draft? Nothing is sent.",
                                    "Review test reports", MessageBoxButtons.YesNo, MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                                string combined = (editor.Text.TrimEnd()+"\r\n\r\n"+addition).TrimStart();
                                if (combined.Length > editor.MaxLength) { status.Text="Shorten your draft before adding results."; return; }
                                editor.Text=combined;
                                editor.SelectionStart=editor.TextLength;
                                editor.ScrollToCaret();
                                status.Text="Follow-up added locally. Review it before copying.";
                            }
                            catch (InvalidDataException error) { status.Text=error.Message; }
                            catch (Exception error)
                            {
                                if (!(error is IOException || error is ArgumentException || error is UnauthorizedAccessException ||
                                    error is System.ComponentModel.Win32Exception)) throw;
                                status.Text="Choose a readable, local text report. The draft is unchanged.";
                            }
                        }
                    };
                    var copy = MakeButton("Copy brief", false);
                    var launch = MakeButton("Open Codex", true);
                    var close = MakeButton("Close", false);
                    close.DialogResult = DialogResult.Cancel;
                    dialog.CancelButton = close;
                    copy.Click += delegate {
                        if (String.IsNullOrWhiteSpace(editor.Text)) { status.Text = "Add a brief before copying."; return; }
                        try { Clipboard.SetText(editor.Text); status.Text = "Brief copied. Paste it in the chosen Codex project."; }
                        catch (ExternalException) { status.Text = "The clipboard is busy. Try copying again."; }
                    };
                    launch.Click += delegate { open = true; dialog.Close(); };
                    var project = MakeButton("Project…",false);
                    project.Click += async delegate {
                        using (var picker = new FolderBrowserDialog { Description="Choose the local project to open in Codex", ShowNewFolderButton=false })
                        {
                            if (picker.ShowDialog(dialog)!=DialogResult.OK) return;
                            try
                            {
                                using (var selected = new LocalPaths(picker.SelectedPath,true))
                                {
                                    var plan = WindowsLocalTools.CodexWorkspace(selected.Pathname);
                                    if (plan == null) { status.Text="Project launch unavailable. Use Open Codex and choose the folder."; return; }
                                    if (MessageBox.Show(dialog,"Open this folder in Codex?\r\n\r\n"+selected.Pathname+
                                        "\r\n\r\nThe draft will stay here.","Review project",MessageBoxButtons.OKCancel,
                                        MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
                                    project.Enabled=false;
                                    using (var app=System.Diagnostics.Process.Start(plan))
                                    {
                                        bool exited=await System.Threading.Tasks.Task.Run(()=>app.WaitForExit(4000));
                                        if (!dialog.IsDisposed) status.Text=exited && app.ExitCode!=0 ?
                                            "Codex couldn't open the project." : "Folder requested. Check the active Codex project before pasting.";
                                    }
                                }
                            }
                            catch (Exception error)
                            {
                                if (!Program.IsStorageError(error) && !(error is System.ComponentModel.Win32Exception)) throw;
                                if (!dialog.IsDisposed) status.Text="Choose a readable local project and check the Codex installation.";
                            }
                            finally { if (!dialog.IsDisposed) project.Enabled=true; }
                        }
                    };
                    actions.Controls.Add(copy, 0, 0);
                    actions.Controls.Add(launch, 1, 0);
                    actions.Controls.Add(project, 2, 0);
                    actions.Controls.Add(results, 3, 0);
                    actions.Controls.Add(close, 4, 0);
                    layout.Controls.Add(explanation, 0, 0);
                    layout.Controls.Add(editor, 0, 1);
                    layout.Controls.Add(status, 0, 2);
                    layout.Controls.Add(actions, 0, 3);
                    dialog.Controls.Add(layout);
                    dialog.ResumeLayout(true);
                    dialog.ShowDialog(this);
                }
            }
            finally { if (voice != null && !closing) voice.SuspendWake(false); }
            if (open && !closing)
                Submit("Open app Codex", CommandSource.Desktop);
            return true;
        }
    }
}
