using System.Drawing;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal static class PanelStyle
    {
        internal static Color Canvas { get { return Paper.Card; } }
        internal static Color Field { get { return Paper.Control; } }
        internal static Color Today { get { return Paper.Shade(40); } }
        internal static Color Primary { get { return Paper.Ink; } }
        internal static void Action(Button button,bool primary=false)
        {
            if(SystemInformation.HighContrast) return;
            var desktop=button as DesktopButton;
            if(desktop!=null) desktop.GradientFill=primary;
            button.BackColor=primary ? Primary : Field;
            button.ForeColor=primary ? Paper.Ground : Paper.Ink;
            button.FlatAppearance.BorderColor=primary ? Primary : Color.FromArgb(65,65,67);
            button.FlatAppearance.MouseOverBackColor=primary ? Color.White : Paper.Shade(47);
            button.FlatAppearance.MouseDownBackColor=primary ? Paper.Shade(200) : Today;
        }
    }
}
