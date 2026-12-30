using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // Fade the live native surface. Resizing a WinForms window every frame
    // would reflow editors, alter saved placement and clip native child HWNDs.
    // No snapshot, hidden owner, input interception or work after close.
    internal sealed class WindowEntrance
    {
        private readonly Form host;
        private readonly Timer pulse=new Timer { Interval=15 };
        private readonly long start=Stopwatch.GetTimestamp();
        private double last;
        private bool finished;

        internal static void Prepare(Form window)
        {
            window.Load+=OnLoad;
        }

        private static void OnLoad(object sender,EventArgs e)
        {
            var window=(Form)sender;
            window.Load-=OnLoad;
            if(!window.TopLevel)return;
            // Show the owner's mark on the first frame, before Application.Idle.
            if(window.Owner!=null && window.ShowIcon)window.Icon=window.Owner.Icon;
            FitOwnedDialog(window);
            Play(window);
        }

        // On Framework 4.8 a centred dialog can be born on the owner's
        // secondary display with a 168-dpi HWND, but a 96-dpi Form, font
        // and layout. A real monitor boundary crossing before first paint
        // lets WinForms scale the whole tree, including native children.
        // Don't send a synthetic DPI message or rescale individual controls.
        internal static void FitOwnedDialog(Form window)
        {
            var owner=window.Owner;
            if(owner==null || !owner.IsHandleCreated || window.StartPosition!=FormStartPosition.CenterParent ||
                window.AutoScaleMode!=AutoScaleMode.Dpi || window.WindowState!=FormWindowState.Normal)return;
            var target=Screen.FromControl(owner);
            int initial=window.DeviceDpi;
            var minimum=window.MinimumSize;
            if(initial<=0)return;
            if(!minimum.IsEmpty)
            {
                // Framework may retain the entire pre-move window as its new
                // minimum when returning to a lower DPI. Keep the designed
                // minimum proportional and independent of the last resize.
                Action fitMinimum=()=>{
                    if(window.IsDisposed || window.Disposing || !window.IsHandleCreated)return;
                    double scale=window.DeviceDpi/(double)initial;
                    var area=Screen.FromControl(window).WorkingArea;
                    window.MinimumSize=new Size(Math.Min(area.Width,(int)Math.Round(minimum.Width*scale)),
                        Math.Min(area.Height,(int)Math.Round(minimum.Height*scale)));
                };
                window.DpiChanged+=delegate {if(window.IsHandleCreated)window.BeginInvoke(fitMinimum);};
            }
            if(initial==owner.DeviceDpi || target.Primary)return;
            var primary=Screen.PrimaryScreen;
            if(primary==null)return;
            if(Screen.FromControl(window).Equals(target))window.Location=primary.WorkingArea.Location;
            window.Location=target.WorkingArea.Location;
            var centered=new Rectangle(owner.Left+(owner.Width-window.Width)/2,
                owner.Top+(owner.Height-window.Height)/2,window.Width,window.Height);
            window.Bounds=MainWindow.FitWindow(centered,target.WorkingArea);
        }

        internal static void Play(Form window)
        {
            if(!DesktopButton.SurfaceMotionEnabled || !window.IsHandleCreated || window.IsDisposed ||
                window.Disposing || window.AllowTransparency || window.RightToLeftLayout ||
                window.FormBorderStyle==FormBorderStyle.None || window.Opacity!=1 ||
                window.WindowState==FormWindowState.Minimized || SystemInformation.TerminalServerSession)return;
            new WindowEntrance(window);
        }

        private WindowEntrance(Form window)
        {
            host=window;
            pulse.Tick+=Step;
            host.VisibleChanged+=Visibility;
            host.HandleDestroyed+=Finish;
            host.ResizeBegin+=Finish;
            host.FormClosed+=Finish;
            host.Disposed+=Finish;
            Set(.93);
            if(!finished)pulse.Start();
        }

        private void Visibility(object sender,EventArgs e)
        {
            if(!host.Visible)Finish(sender,e);
        }

        private void Set(double value)
        {
            host.Opacity=value;
            last=host.Opacity;
        }

        private void Step(object sender,EventArgs e)
        {
            float t=SurfaceMotion.Progress(start,SurfaceMotion.Control);
            if(t>=1 || !host.Visible || host.Disposing || !host.IsHandleCreated ||
                !DesktopButton.SurfaceMotionEnabled || host.Opacity!=last)
                Finish(sender,e);
            else Set(.93+.07*SurfaceMotion.Ease(t));
        }

        private void Finish(object sender,EventArgs e)
        {
            if(finished)return;
            finished=true;
            pulse.Stop();
            pulse.Tick-=Step;
            pulse.Dispose();
            host.VisibleChanged-=Visibility;
            host.HandleDestroyed-=Finish;
            host.ResizeBegin-=Finish;
            host.FormClosed-=Finish;
            host.Disposed-=Finish;
            if(!host.IsDisposed && !host.Disposing && host.Opacity==last)
            {
                host.Opacity=1;
                if(host.TransparencyKey.IsEmpty)host.AllowTransparency=false;
            }
        }
    }
}
