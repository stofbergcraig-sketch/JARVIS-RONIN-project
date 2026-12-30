using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Form filmSettings;

        private void ShowFilmProtocols()
        {
            if (filmSettings != null && !filmSettings.IsDisposed) { filmSettings.Activate(); return; }
            if (settings == null || assistant == null) return;
            var form = filmSettings = UtilityWindow("Film protocols", new Size(532, 503));
            var layout = Grid(1, 8);
            foreach (int height in new[] { 36, 55, 51, 40, 37, 0, 42, 46 })
                layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,height));
            var heading = MakeLabel(form,"Back in Black   /   AC/DC", 16, FontStyle.Bold, ink, ContentAlignment.MiddleLeft);
            layout.Controls.Add(heading,0,0);
            var lines = MakeLabel(form,"“Wake up, Daddy's home”    ·    Greeting and music\r\n“" + RoninIdentity.Spoken + ", play a tune”    ·    Music only",
                10, FontStyle.Regular, ink, ContentAlignment.MiddleLeft);
            layout.Controls.Add(lines,0,1);
            layout.Controls.Add(MakeLabel(form,"Opens the official YouTube video in Brave. The first time, choose Open once or Always. Brave may ask you to press Play.",
                9.5f,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft),0,2);
            var approval = Grid(2,1);
            approval.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            approval.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,163));
            var statusLabel = MakeLabel(form,"",10,FontStyle.Regular,ink,ContentAlignment.MiddleLeft);
            statusLabel.Name = "TrackApproval";
            var revoke = MakeButton("Forget approval",false);
            approval.Controls.Add(statusLabel,0,0);
            approval.Controls.Add(revoke,1,0);
            layout.Controls.Add(approval,0,3);
            Action refresh = () => {
                try
                {
                    var saved = settings.FindGrant(Capability.Website,LaunchTargets.TuneAlias);
                    revoke.Enabled = saved != null;
                    statusLabel.Text = saved == null ? "Ask before opening" : "Approval saved for this track";
                }
                catch (Exception ex)
                {
                    if (!Program.IsStorageError(ex)) throw;
                    statusLabel.Text = "Approval unavailable";
                    revoke.Enabled = false;
                }
            };
            revoke.Click += delegate {
                try
                {
                    settings.SetGrant(Capability.Website,LaunchTargets.TuneAlias,null);
                    refresh();
                }
                catch (Exception ex)
                {
                    if (!Program.IsStorageError(ex)) throw;
                    statusLabel.Text = "Could not remove approval";
                }
            };
            form.Activated += delegate { refresh(); };
            refresh();
            layout.Controls.Add(MakeLabel(form,"Voice commands",11,FontStyle.Bold,ink,ContentAlignment.MiddleLeft),0,4);
            var commands = new ListBox { Dock = DockStyle.Fill, Name = "FilmCommands", AccessibleName = "Film commands",
                BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.None, IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed };
            const string prefix = "Film protocols · ";
            var examples = Guide.Where(s => s.StartsWith(prefix,StringComparison.Ordinal))
                .Select(s => s.Substring(prefix.Length).Split('|')).ToArray();
            commands.DrawItem += (sender,e) => {
                if (e.Index < 0 || e.Index >= commands.Items.Count) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using (var fill = new SolidBrush(selected ? Paper.Shade(43) : surface))
                    e.Graphics.FillRectangle(fill,e.Bounds);
                if (selected) using (var stripe = new SolidBrush(ink))
                    e.Graphics.FillRectangle(stripe,e.Bounds.Left,e.Bounds.Top,3,e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics,commands.Items[e.Index].ToString(),e.Font,
                    Rectangle.Inflate(e.Bounds,-8,0),ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
            Action fitRows = () => {
                int height = commands.ClientSize.Height;
                int minimum = commands.Font.Height + 8;
                if (height >= minimum) commands.ItemHeight = height / (height / minimum);
            };
            commands.SizeChanged += delegate { fitRows(); };
            form.Shown += delegate { fitRows(); };
            foreach (var example in examples) commands.Items.Add(example[1]);
            layout.Controls.Add(commands,0,5);
            var hint = MakeLabel(form,"",9.5f,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft);
            layout.Controls.Add(hint,0,6);
            var actions = Grid(2,1);
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));
            var insert = MakeButton("Insert command",true);
            var done = MakeButton("Done",false);
            actions.Controls.Add(insert,0,0);
            actions.Controls.Add(done,1,0);
            layout.Controls.Add(actions,0,7);
            commands.SelectedIndexChanged += delegate {
                if (commands.SelectedIndex < 0) return;
                hint.Text = examples[commands.SelectedIndex][0];
            };
            commands.SelectedItem = RoninIdentity.Spoken + ", play a tune";
            insert.Click += delegate {
                if (commands.SelectedIndex < 0) return;
                if (!TryInsertCommand((string)commands.SelectedItem))
                {
                    hint.Text = "Finish the current request or clear your draft first.";
                    return;
                }
                form.Close();
                command.Focus();
            };
            done.Click += delegate { form.Close(); };
            form.CancelButton = done;
            form.Controls.Add(layout);
            form.FormClosed += delegate { filmSettings = null; };
            form.ResumeLayout(true);
            form.Show(this);
        }
    }
}
