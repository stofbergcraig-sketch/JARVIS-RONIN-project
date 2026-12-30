using System;
using System.Drawing;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed class VoiceCaption : Form
    {
        private readonly Label words;

        internal VoiceCaption(Color ink, Color background)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AccessibleName = "Live voice captions";
            Font = SystemFonts.MessageBoxFont;
            words = new Label { Dock = DockStyle.Fill, UseMnemonic = false, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft, BackColor = background, ForeColor = ink };
            Controls.Add(words);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get { var parameters = base.CreateParams; parameters.ExStyle |= 0x08000080; return parameters; }
        }

        internal void UpdateCaption(Form owner, string text, int width, int height, int gap)
        {
            if (words.Text != text) words.Text = text;
            words.Padding = new Padding(gap, 0, gap, 0);
            Rectangle area = Screen.FromControl(owner).WorkingArea;
            width = Math.Min(width, area.Width);
            int left = Math.Max(area.Left, Math.Min(area.Right - width, owner.Right - width));
            int top = owner.Bottom + gap + height <= area.Bottom ? owner.Bottom + gap :
                Math.Max(area.Top, owner.Top - height - gap);
            var bounds = new Rectangle(left, top, width, height);
            if (Bounds != bounds) Bounds = bounds;
            if (!Visible) Show(owner);
        }
    }
}
