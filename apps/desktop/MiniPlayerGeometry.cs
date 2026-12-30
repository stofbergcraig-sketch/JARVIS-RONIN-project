using System;
using System.Drawing;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal static class MiniPlayerGeometry
    {
        internal static Size Minimum(Rectangle workArea, int dpi, bool compact)
        {
            return new Size(Math.Min(workArea.Width, Pixels(compact ? 432 : 790, dpi)),
                Math.Min(workArea.Height, Pixels(compact ? 420 : 620, dpi)));
        }

        internal static Rectangle CompactBounds(Rectangle saved, Rectangle workArea, int dpi)
        {
            var minimum = Minimum(workArea, dpi, true);
            if (saved.IsEmpty || !workArea.IntersectsWith(saved) ||
                saved.Width > workArea.Width + Pixels(80, dpi) || saved.Height > workArea.Height + Pixels(80, dpi))
            {
                int width = Math.Min(workArea.Width, Pixels(520, dpi));
                int height = Math.Min(workArea.Height, Pixels(450, dpi));
                saved = new Rectangle(workArea.Right - width - Pixels(20, dpi),
                    workArea.Bottom - height - Pixels(20, dpi), width, height);
            }
            saved.Size = new Size(Math.Max(saved.Width, minimum.Width), Math.Max(saved.Height, minimum.Height));
            return MainWindow.FitWindow(saved, workArea);
        }

        internal static Rectangle DashboardBounds(Rectangle restored, Rectangle workArea, int dpi)
        {
            var minimum = Minimum(workArea, dpi, false);
            int gutterX = Math.Min(Pixels(20, dpi), Math.Max(0, (workArea.Width - minimum.Width) / 2));
            int gutterY = Math.Min(Pixels(20, dpi), Math.Max(0, (workArea.Height - minimum.Height) / 2));
            var fitArea = Rectangle.Inflate(workArea, -gutterX, -gutterY);
            var size = new Size(
                Math.Min(fitArea.Width, restored.IsEmpty ? Pixels(1100, dpi) : Math.Max(restored.Width, minimum.Width)),
                Math.Min(fitArea.Height, restored.IsEmpty ? Pixels(710, dpi) : Math.Max(restored.Height, minimum.Height)));
            if (!workArea.IntersectsWith(restored))
                restored.Location = new Point(fitArea.Left + (fitArea.Width - size.Width) / 2,
                    fitArea.Top + (fitArea.Height - size.Height) / 2);
            restored.Size = size;
            return MainWindow.FitWindow(restored, fitArea);
        }

        private static int Pixels(int value, int dpi)
        {
            return (int)Math.Round(value * dpi / 96d);
        }

        internal static bool Adjust(Form form, Keys keys)
        {
            var key = keys & Keys.KeyCode;
            var modifiers = keys & Keys.Modifiers;
            int step = Math.Max(8, 16 * form.DeviceDpi / 96);
            var bounds = form.Bounds;
            if (modifiers == Keys.Alt)
            {
                switch (key)
                {
                    case Keys.Left: bounds.X -= step; break;
                    case Keys.Right: bounds.X += step; break;
                    case Keys.Up: bounds.Y -= step; break;
                    case Keys.Down: bounds.Y += step; break;
                    default: return false;
                }
                // Leave screen-edge movement to Windows so adjacent displays remain reachable.
                form.Location = bounds.Location;
                if (Array.TrueForAll(Screen.AllScreens,s => !s.WorkingArea.IntersectsWith(new Rectangle(form.Left,form.Top,form.Width,step))))
                    form.Bounds = MainWindow.FitWindow(form.Bounds, Screen.FromControl(form).WorkingArea);
                return true;
            }
            if (modifiers != Keys.Control && modifiers != (Keys.Control | Keys.Shift)) return false;
            int direction;
            if (key == Keys.Add || key == Keys.Oemplus) direction = 1;
            else if (key == Keys.Subtract || key == Keys.OemMinus) direction = -1;
            else return false;
            var workArea = Screen.FromControl(form).WorkingArea;
            var minimum = Minimum(workArea, form.DeviceDpi, true);
            bounds.Width = Math.Max(minimum.Width, Math.Min(workArea.Width, bounds.Width + 3 * step * direction));
            bounds.Height = Math.Max(minimum.Height, Math.Min(workArea.Height, bounds.Height + 2 * step * direction));
            form.Bounds = MainWindow.FitWindow(bounds, workArea);
            return true;
        }
    }
}
