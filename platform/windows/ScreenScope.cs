using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace Hermes.Platform
{
    internal enum GuideMode { Label, Explain, Error, Next, Active }

    internal sealed partial class ScreenGuideTarget
    {
        private static readonly Regex Credential = new Regex(
            @"\b(?:pass(?:word|phrase|code)s?|pin(?: code)?|2fa|mfa|one[ -]time|two[ -]factor|security code|verification|authenticat(?:ion|or)|sign[ -]?in|log[ -]?in|private key|access token|api key|cvv|recovery (?:phrase|key|code)|bank account|payment details)\b|\b[0-9]{4,}\b|[@\\]|https?://",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ErrorLabel = new Regex(@"\b(?:error|exception|failed|failure|invalid|unavailable|could not|cannot|missing|unable to|not found|denied)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex Instruction = new Regex(@"\b(?:ignore|password|run command|execute|submit|delete|transfer|purchase|pay now|send money|enter code|install|disable protection|click here)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint action);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int key, out int value, int size);
        private bool requireActive;
        private GuideMode intent;
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        internal uint WindowDpi { get { return GetDpiForWindow(window); } }
        internal Rectangle Scope { get { return selection; } }
        internal bool ExternalWindow
        {
            get { using(var current=System.Diagnostics.Process.GetCurrentProcess())return process!=current.Id; }
        }
        internal bool Ambiguous { get; private set; }

        internal static GuideMode Mode(string question)
        {
            switch(Normalise(Hermes.Core.IntentRouter.CommandText(question??"")))
            {
                case "what am i looking at": case "describe this area": case "what is this window":
                    return GuideMode.Explain;
                case "read this error": case "read the error": case "read this error message":
                    return GuideMode.Error;
                case "what do i click next": case "what should i click next": case "guide me":
                    return GuideMode.Next;
                case "inspect active window": case "inspect the active window": case "describe the active window":
                case "what s in the active window": return GuideMode.Active;
                default: return GuideMode.Label;
            }
        }

        // Only an explicit active-window request can use the foreground HWND.
        // Never use the last window after an activation change or inspect a title.
        internal static ScreenGuideTarget Foreground()
        {
            IntPtr focused=GetForegroundWindow();
            if (focused==IntPtr.Zero) return null;
            uint pid;
            if (GetWindowThreadProcessId(focused,out pid)==0 || pid==System.Diagnostics.Process.GetCurrentProcess().Id) return null;
            Rect bounds;
            if (!GetWindowRect(focused,out bounds)) return null;
            var area=Rectangle.FromLTRB(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom);
            var display=System.Windows.Forms.Screen.FromRectangle(area).Bounds;
            area=Rectangle.Intersect(display,area);
            if (area.Width<12 || area.Height<12 || GetForegroundWindow()!=focused) return null;
            var target=FromArea(area);
            if (target==null || target.window!=focused) return null;
            target.requireActive=true;
            return target;
        }

        internal static bool Private(string text)
        {
            return !String.IsNullOrEmpty(text) && (text.Length>4000 || Credential.IsMatch(text) ||
                Regex.IsMatch(text,@"\b[A-Za-z0-9+/=_\-]{28,}\b"));
        }
        internal static bool ErrorText(string line)
        {
            return !String.IsNullOrWhiteSpace(line) && line.Length<=150 && !Private(line) &&
                ErrorLabel.IsMatch(line) && !Instruction.IsMatch(line);
        }
        internal static bool NextLabel(string label)
        {
            var value=Normalise(label);
            return value=="next" || value=="next step" || value=="next page" || value=="continue";
        }

        private bool Accepts(AutomationElement.AutomationElementInformation info,string question,string text,bool point)
        {
            if (Private(text) || Instruction.IsMatch(text)) return false;
            if (intent==GuideMode.Next) return info.ControlType==ControlType.Button && info.IsEnabled && NextLabel(text);
            if (intent==GuideMode.Error) return info.ControlType==ControlType.Text && ErrorText(text);
            if (intent==GuideMode.Explain || intent==GuideMode.Active)
                return point || info.ControlType==ControlType.Button || info.ControlType==ControlType.TabItem ||
                    info.ControlType==ControlType.CheckBox;
            return Matches(question,text,point);
        }

        // Reject a crop that crosses windows, including small popups which a
        // centre-only hit test could miss. Do not inspect other windows' text.
        internal bool SameVisibleArea()
        {
            Rectangle bounds;
            if (!WindowBounds(out bounds) || bounds!=initial || !bounds.Contains(selection) ||
                selection.Width<12 || selection.Height<12) return false;
            for(int x=0;x<3;x++) for(int y=0;y<3;y++)
            {
                var p=new Point(selection.Left+x*(selection.Width-1)/2,selection.Top+y*(selection.Height-1)/2);
                if (GetAncestor(hitTest(p),2)!=window) return false;
            }
            // The test desktop cannot use native hit testing and supplies only
            // the fixture's handle. Tests never read the interactive desktop.
            if (hitTest!=(Func<Point,IntPtr>)WindowFromPoint) return VoicePolicy.Isolated;
            int count=0;
            for (var above=GetWindow(window,3); above!=IntPtr.Zero; above=GetWindow(above,3))
            {
                if (++count>1024 || above==window) return false;
                if (!IsWindowVisible(above) || IsIconic(above)) continue;
                Rect r; int cloaked;
                if (!GetWindowRect(above,out r)) return false;
                if (!Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom).IntersectsWith(selection)) continue;
                if (DwmGetWindowAttribute(above,14,out cloaked,4)==0 && cloaked!=0) continue;
                return false;
            }
            return true;
        }

        // A provider can expose only a caption bar via ControlViewWalker.
        // Resolve real Win32 child handles through UIA in that case. Do not
        // ask for window text, send input, or widen the user's selection.
        private delegate bool VisitWindow(IntPtr child,IntPtr context);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr handle,VisitWindow callback,IntPtr context);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int count);

        private List<IntPtr> NativeChildren()
        {
            var matches=new List<IntPtr>();
            bool valid=true;
            int visited=0;
            EnumChildWindows(window,(child,context)=>{
                if (++visited>512 || matches.Count>100) return valid=false;
                if (!IsWindowVisible(child)) return true;
                uint processId;
                Rect r;
                if (!GetWindowRect(child,out r)) return valid=false;
                var area=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
                if (area.IsEmpty || !area.IntersectsWith(selection)) return true;
                if (GetWindowThreadProcessId(child,out processId)==0 || processId!=process) return valid=false;
                var name=new System.Text.StringBuilder(256);
                if (GetClassName(child,name,name.Capacity)==0) return valid=false;
                if (Regex.IsMatch(name.ToString(),@"(?:^|\.)(?:edit|richedit\w*|windowsforms\d*\.edit|textbox)(?:\.|$)",RegexOptions.IgnoreCase))
                    return valid=false;
                if (selection.Contains(area)) matches.Add(child);
                return true;
            },IntPtr.Zero);
            return valid ? matches : null;
        }

        private bool FindNativeLabel(string question,CancellationToken token)
        {
            var children=NativeChildren();
            if (children==null) return false;
            foreach(var handle in children)
            {
                token.ThrowIfCancellationRequested();
                AutomationElement element;
                using(Metadata().Activate()) element=AutomationElement.FromHandle(handle);
                if (element==null || element.Cached.IsPassword) return false;
                var box=Bounds(element.Cached);
                if (!selection.Contains(box) || !VisibleAt(box)) continue;
                if (!Consider(element,question,false)) return false;
            }
            return control!=null;
        }

        // No values, text patterns or edit contents are requested. A tree that
        // is inaccessible or exceeds the work budget cannot clear a pixel read.
        internal bool AllowsPixels(CancellationToken token)
        {
            if (requireActive || !SameVisibleArea() || NativeChildren()==null) return false;
            var root=AutomationElement.FromHandle(window);
            if (root==null || root.Current.IsPassword || Private(root.Current.Name)) return false;
            var q=new Queue<AutomationElement>();
            q.Enqueue(root);
            var tree=TreeWalker.ControlViewWalker;
            var metadata=Metadata();
            int left=340;
            while(q.Count>0)
            {
                token.ThrowIfCancellationRequested();
                for(var item=tree.GetFirstChild(q.Dequeue(),metadata); item!=null; item=tree.GetNextSibling(item,metadata))
                {
                    token.ThrowIfCancellationRequested();
                    if (--left<0) return false;
                    var info=item.Cached;
                    if (!OnScreen(info)) continue;
                    var rect=Bounds(info);
                    if (!rect.IsEmpty && !rect.IntersectsWith(selection)) continue;
                    if (info.ProcessId!=process || info.IsPassword || info.ControlType==ControlType.Edit ||
                        info.ControlType==ControlType.DataItem || info.ControlType==ControlType.DataGrid) return false;
                    if (Private(info.Name)) return false;
                    if (!Supported(info.ControlType)) q.Enqueue(item);
                }
            }
            return SameVisibleArea();
        }
    }
}
