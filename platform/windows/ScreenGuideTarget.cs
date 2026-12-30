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
    // Native accessibility only. No text field values, screenshots, actions or
    // cross-application search. UIA and the selector both use screen pixels.
    internal sealed partial class ScreenGuideTarget
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flag);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        private readonly IntPtr window;
        private readonly uint process, thread;
        private readonly Rectangle selection, initial;
        private readonly Func<Point,IntPtr> hitTest;
        private AutomationElement control;
        private string label;
        private int[] identity;

        private ScreenGuideTarget(IntPtr window, Rectangle selection, Func<Point,IntPtr> hitTest)
        {
            this.window = window;
            this.selection = selection;
            this.hitTest = hitTest;
            thread = GetWindowThreadProcessId(window, out process);
            if (!WindowBounds(out initial)) throw new InvalidOperationException();
        }

        private static Point Centre(Rectangle r) { return new Point(r.Left + r.Width / 2, r.Top + r.Height / 2); }

        internal static ScreenGuideTarget FromArea(Rectangle area, Func<Point,IntPtr> hitTest = null)
        {
            if (hitTest == null) hitTest = WindowFromPoint;
            var window = GetAncestor(hitTest(Centre(area)), 2);
            if (window == IntPtr.Zero) return null;
            try { return new ScreenGuideTarget(window,area,hitTest); }
            catch (InvalidOperationException) { return null; }
        }

        private bool WindowBounds(out Rectangle bounds)
        {
            uint pid;
            Rect b;
            bounds = Rectangle.Empty;
            if ((requireActive && GetForegroundWindow()!=window) || thread == 0 || process == 0 || GetWindowThreadProcessId(window, out pid) != thread || pid != process ||
                !IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out b)) return false;
            bounds = Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom);
            return true;
        }

        private bool VisibleAt(Rectangle bounds)
        {
            return GetAncestor(hitTest(Centre(bounds)), 2) == window;
        }

        private static string Normalise(string text)
        {
            return Regex.Replace((text ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        }

        internal static bool Matches(string question, string caption, bool point)
        {
            var q = Normalise(question);
            var name = Normalise(caption);
            if (name.Length == 0 || q.Length == 0) return false;
            if (point && Regex.IsMatch(q, @"^(?:what(?: is| s) this(?: (?:button|control|option|setting))?|what does this(?: (?:button|control|option|setting))? do|identify this)$"))
                return true;
            // Only exact, explicit playback labels qualify. "Play", "Resume"
            // or a nearby button is insufficient evidence of a preference.
            if (Regex.IsMatch(q, @"\b(?:resumes?|remember|continue|picks? up|left off)\b") &&
                Regex.IsMatch(q, @"\b(?:film|movie|video|playback|vlc)\b"))
                return name == "continue playback" || name == "resume playback" || name == "remember playback position";
            q = Regex.Replace(q, @"^(?:please )?(?:show me |find |locate |highlight |point (?:out |to )|where(?: s| is| can i find| do i find) )(?:the )?", "");
            return q == name || q == "the " + name || Regex.Replace(q, @" (?:button|setting|control|option|tab)$","") == name;
        }

        // Pull just the control metadata in one cross-process call. The cache
        // lives for one walk or one verification, never across steps.
        private static CacheRequest Metadata()
        {
            var cache=new CacheRequest { TreeScope=TreeScope.Element };
            foreach(var property in new[] { AutomationElement.NameProperty,AutomationElement.ControlTypeProperty,
                AutomationElement.IsPasswordProperty,AutomationElement.IsEnabledProperty,AutomationElement.IsOffscreenProperty,
                AutomationElement.ProcessIdProperty,AutomationElement.NativeWindowHandleProperty,AutomationElement.BoundingRectangleProperty,AutomationElement.LocalizedControlTypeProperty })
                cache.Add(property);
            return cache;
        }

        private static bool Supported(ControlType t)
        {
            return t == ControlType.Button || t == ControlType.CheckBox || t == ControlType.RadioButton ||
                t == ControlType.ComboBox || t == ControlType.TabItem || t == ControlType.MenuItem ||
                t == ControlType.Slider || t == ControlType.Text || t == ControlType.Hyperlink;
        }

        private static Rectangle Bounds(AutomationElement.AutomationElementInformation info)
        {
            var b = info.BoundingRectangle;
            if (b.IsEmpty || b.Width < 3 || b.Height < 3 || b.Width > 10000 || b.Height > 8000) return Rectangle.Empty;
            return Rectangle.FromLTRB((int)Math.Floor(b.Left),(int)Math.Floor(b.Top),(int)Math.Ceiling(b.Right),(int)Math.Ceiling(b.Bottom));
        }

        // Some legacy Win32 accessibility peers mark controls with negative
        // screen coordinates offscreen. Accept only independently verified
        // native controls of the same window with identical physical bounds.
        private bool OnScreen(AutomationElement.AutomationElementInformation info)
        {
            if (!info.IsOffscreen) return true;
            var box=Bounds(info);
            var handle=new IntPtr(info.NativeWindowHandle);
            Rect native;
            uint pid;
            return !box.IsEmpty && (box.Top<0 || box.Left<0) && handle!=IntPtr.Zero &&
                GetWindowThreadProcessId(handle,out pid)!=0 && pid==process && GetAncestor(handle,2)==window &&
                IsWindowVisible(handle) && GetWindowRect(handle,out native) &&
                Rectangle.FromLTRB(native.Left,native.Top,native.Right,native.Bottom)==box &&
                System.Windows.Forms.Screen.FromRectangle(box).Bounds.IntersectsWith(box) && VisibleAt(box);
        }

        private bool Eligible(AutomationElement.AutomationElementInformation info)
        {
            return info.ProcessId == process && OnScreen(info) && !info.IsPassword;
        }

        private static bool Sensitive(ControlType t)
        {
            return t == ControlType.Edit || t == ControlType.Document || t == ControlType.DataGrid || t == ControlType.DataItem;
        }

        private bool Consider(AutomationElement element, string question, bool point)
        {
            var info = element.Cached;
            if (!Eligible(info) || !Supported(info.ControlType)) return true;
            var text = info.Name;
            if (String.IsNullOrWhiteSpace(text) || text.Length > (intent==GuideMode.Error ? 150 : 80) ||
                text.Any(Char.IsControl) || !Accepts(info,question,text,point)) return true;
            if (control != null)
            {
                if (intent==GuideMode.Explain || intent==GuideMode.Active) return true;
                Ambiguous=true;
                return false;
            }
            control = element;
            identity = element.GetRuntimeId();
            label = text;
            return true;
        }

        // All methods touching AutomationElement run on one bounded MTA worker.
        internal bool Find(string question, CancellationToken cancel)
        {
            intent=Mode(question);
            Rectangle host;
            if (!WindowBounds(out host) || host != initial || !VisibleAt(selection)) return false;
            if (intent == GuideMode.Next && NativeChildren()==null) return false;
            var root=AutomationElement.FromHandle(window);
            if (root==null || root.Current.IsPassword || Private(root.Current.Name)) return false;
            if (selection.Width == 1 && selection.Height == 1)
            {
                AutomationElement element;
                using(Metadata().Activate()) element=AutomationElement.FromPoint(new System.Windows.Point(selection.X,selection.Y));
                if (element == null || !Bounds(element.Cached).Contains(selection.Location) ||
                    !Consider(element,question,true)) return false;
            }
            else
            {
                var pending = new Queue<AutomationElement>();
                pending.Enqueue(root);
                var walker = TreeWalker.ControlViewWalker;
                var metadata=Metadata();
                int budget = 320;
                while (pending.Count > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    for (var child = walker.GetFirstChild(pending.Dequeue(),metadata); child != null; child = walker.GetNextSibling(child,metadata))
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (--budget < 0) return false; // cannot prove uniqueness
                        var info = child.Cached;
                        if (!OnScreen(info)) continue;
                        var box = Bounds(info);
                        if (!box.IntersectsWith(selection)) continue;
                        if (info.IsPassword || (intent==GuideMode.Next && info.ControlType==ControlType.Edit))
                        {
                            Ambiguous=true;
                            return false;
                        }
                        if (!Eligible(info) || Sensitive(info.ControlType)) continue;
                        if (intent==GuideMode.Next && info.ControlType==ControlType.Text &&
                            (Private(info.Name) || Instruction.IsMatch(info.Name))) { Ambiguous=true; return false; }
                        if (selection.Contains(box) && !Consider(child,question,false)) return false;
                        if (!Supported(info.ControlType)) pending.Enqueue(child);
                    }
                }
            }
            if (control==null && !Ambiguous && selection.Width>1 && !FindNativeLabel(question,cancel)) return false;
            return control != null && identity != null && WindowBounds(out host) && host == initial;
        }

        internal bool Verify(out Rectangle bounds, out string hint)
        {
            bounds = Rectangle.Empty;
            hint = null;
            Rectangle host;
            if (control == null || !WindowBounds(out host)) return false;
            var info = control.GetUpdatedCache(Metadata()).Cached;
            if (!Eligible(info) || !Supported(info.ControlType) || info.Name != label ||
                !identity.SequenceEqual(control.GetRuntimeId())) return false;
            bounds = Bounds(info);
            if (bounds.IsEmpty || !host.Contains(bounds) || !VisibleAt(bounds)) return false;
            if (intent==GuideMode.Next && (!info.IsEnabled || !NextLabel(info.Name))) return false;
            if (intent==GuideMode.Error) hint="Message  ·  "+label;
            else if (intent==GuideMode.Next) hint="Next visible step  ·  "+label+"  ·  Check before you click";
            else if (intent==GuideMode.Explain || intent==GuideMode.Active)
                hint=(info.IsEnabled ? "Visible" : "Unavailable")+" "+info.LocalizedControlType+"  ·  "+label;
            else hint = (info.IsEnabled ? "" : "Unavailable · ") + label +
                (Normalise(label) == "continue playback" ? "  ·  Choose Always to resume films." :
                "  ·  " + info.LocalizedControlType);
            return true;
        }
    }
}
