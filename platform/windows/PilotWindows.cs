using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace Hermes.Platform
{
    // No cursor synthesis. The pointer shows the reviewed UIA target. Only
    // physical mouse displacement since handover is accumulated by the guard.
    internal sealed class PilotGuard : IDisposable
    {
        private delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, Hook callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string module);
        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);
        private Hook mouse, keyboard;
        private IntPtr mouseToken, keyToken;
        private Point last;
        private long dx, dy;
        private volatile bool paused;
        internal bool Paused { get { return paused; } }
        internal PilotGuard(Point anchor) { last = anchor; }

        internal static PilotGuard Arm()
        {
            Point anchor;
            if (!GetPhysicalCursorPos(out anchor)) throw new InvalidOperationException();
            var guard = new PilotGuard(anchor);
            guard.mouse = guard.Mouse;
            guard.keyboard = guard.Key;
            var module = GetModuleHandle(null);
            guard.mouseToken = SetWindowsHookEx(14, guard.mouse, module, 0);
            guard.keyToken = SetWindowsHookEx(13, guard.keyboard, module, 0);
            if (guard.mouseToken == IntPtr.Zero || guard.keyToken == IntPtr.Zero)
            {
                guard.Dispose();
                throw new InvalidOperationException();
            }
            return guard;
        }

        internal void Move(Point physical, bool injected)
        {
            if (!injected && !paused)
            {
                dx += (long)physical.X - last.X;
                dy += (long)physical.Y - last.Y;
                if (Math.Abs(dx) > 15 || Math.Abs(dy) > 15 || dx * dx + dy * dy > 225) paused = true;
            }
            last = physical;
        }

        internal void TakeOver(bool injected) { if (!injected) paused = true; }

        private IntPtr Mouse(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                bool injected = (Marshal.ReadInt32(data, 12) & 3) != 0;
                if ((int)message == 0x200) Move(new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4)), injected);
                else TakeOver(injected);
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private IntPtr Key(int code, IntPtr message, IntPtr data)
        {
            // Read only the injected flag, never the actual key.
            if (code >= 0 && ((int)message == 0x100 || (int)message == 0x104))
                TakeOver((Marshal.ReadInt32(data, 8) & 0x12) != 0);
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        public void Dispose()
        {
            paused = true;
            if (mouseToken != IntPtr.Zero) UnhookWindowsHookEx(mouseToken);
            if (keyToken != IntPtr.Zero) UnhookWindowsHookEx(keyToken);
            mouseToken = keyToken = IntPtr.Zero;
        }
    }

    internal sealed class PilotWindow
    {
        private delegate bool Visitor(IntPtr handle, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint pid);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect box);
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int X, Y, Right, Bottom; }
        internal IntPtr Handle;
        internal uint Pid, Thread;
        internal string App, Display, Monitor, Side;
        internal Rectangle Bounds;
        public override string ToString() { return Display; }

        internal bool Matches(string app, string monitor, string side)
        {
            return (String.IsNullOrEmpty(app) || App == app || (app == "file explorer" && App == "explorer") ||
                (app == "edge" && App == "msedge") || (app == "calculator" && App == "calculatorapp")) &&
                (String.IsNullOrEmpty(monitor) || Monitor == monitor) && (String.IsNullOrEmpty(side) || Side == side);
        }

        internal static List<PilotWindow> Available()
        {
            var list = new List<PilotWindow>();
            int mine;
            using (var self = Process.GetCurrentProcess()) mine = self.Id;
            EnumWindows((handle, unused) => {
                uint pid;
                var thread = GetWindowThreadProcessId(handle, out pid);
                NativeRect rect;
                if (thread == 0 || pid == mine || !IsWindowVisible(handle) || IsIconic(handle) ||
                    !GetWindowRect(handle, out rect) || rect.Right - rect.X < 160 || rect.Bottom - rect.Y < 90) return true;
                try
                {
                    using (var app = Process.GetProcessById((int)pid))
                    {
                        var name = app.ProcessName.ToLowerInvariant();
                        if (name != "notepad" && name != "calculatorapp" && name != "calculator" &&
                            name != "brave" && name != "msedge" && name != "explorer") return true;
                        var screen = Screen.FromHandle(handle);
                        var display = screen.DeviceName.Replace(@"\\.\DISPLAY", "");
                        var bounds = Rectangle.FromLTRB(rect.X, rect.Y, rect.Right, rect.Bottom);
                        string side = bounds.Width >= screen.WorkingArea.Width * .9 ? "wide" :
                            rect.X + bounds.Width / 2 < screen.WorkingArea.X + screen.WorkingArea.Width / 2 ? "left" : "right";
                        list.Add(new PilotWindow { Handle = handle, Pid = pid, Thread = thread, App = name, Bounds = bounds,
                            Monitor = display, Side = side,
                            Display = name + "   ·   display " + display + "   ·   " + side + "   (" + rect.X + ", " + rect.Y + ")" });
                    }
                }
                catch (Exception ex)
                {
                    if (!(ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)) throw;
                }
                return list.Count < 32;
            }, IntPtr.Zero);
            return list;
        }

        internal bool Focus() { return Valid(false) && SetForegroundWindow(Handle); }
        internal bool Valid(bool foreground)
        {
            uint pid;
            NativeRect rect;
            return Handle != IntPtr.Zero && IsWindowVisible(Handle) && !IsIconic(Handle) &&
                (!foreground || GetForegroundWindow() == Handle) &&
                GetWindowThreadProcessId(Handle, out pid) == Thread && Pid == pid &&
                GetWindowRect(Handle, out rect) && Bounds == Rectangle.FromLTRB(rect.X, rect.Y, rect.Right, rect.Bottom);
        }
    }

    internal enum PilotOperation { Inspect, Calculate, EnterText, Search, Tab, Fill }
    internal sealed class PilotControl
    {
        internal string Name, Id, Kind;
        internal PilotOperation Operation;
        internal Rectangle Bounds;
        internal int[] Identity;
        internal AutomationElement Element;
        internal int Number;
        public override string ToString() { return Number + "   " + Name + "   ·   " + Kind + "   ·   " +
            (Operation == PilotOperation.Inspect ? "inspect only" : Operation.ToString()); }

        internal bool Same(PilotControl other)
        {
            return other != null && Identity != null && Identity.Length > 0 && other.Identity != null &&
                Identity.SequenceEqual(other.Identity) && Id == other.Id && Operation == other.Operation &&
                Name == other.Name && Bounds == other.Bounds && Kind == other.Kind;
        }
    }

    internal static class PilotRegistry
    {
        private static readonly string[] CalculatorIds = {
            "num0Button","num1Button","num2Button","num3Button","num4Button","num5Button","num6Button","num7Button",
            "num8Button","num9Button","decimalSeparatorButton","plusButton","minusButton","multiplyButton","divideButton","equalButton"
        };
        internal static PilotOperation Allow(string app, string kind, string id, string name)
        {
            if ((app == "calculatorapp" || app == "calculator") && kind == "Button" && CalculatorIds.Contains(id))
                return PilotOperation.Calculate;
            if (app == "notepad" && (kind == "Document" || kind == "Edit") &&
                (id == "15" || id == "TextEditor" || id == "Text Area" || name == "Text editor"))
                return PilotOperation.EnterText;
            if (app == "explorer" && kind == "Edit" && (id == "SearchEditBox" || id == "SearchTextBox"))
                return PilotOperation.Search;
            // Drafts only. Never invoke Find, Replace, submit or any generic browser form.
            if (app == "notepad" && kind == "Edit")
            {
                if (id == "FindTextBox" || id == "SearchBox") return PilotOperation.Search;
                if (id == "ReplaceTextBox") return PilotOperation.Fill;
            }
            if ((app == "msedge" || app == "brave") && kind == "TabItem")
                return PilotOperation.Tab;
            return PilotOperation.Inspect;
        }

        internal static List<PilotControl> Read(PilotWindow window, CancellationToken token)
        {
            if (!window.Valid(true)) throw new InvalidOperationException();
            var root = AutomationElement.FromHandle(window.Handle);
            return Describe(root, window, token, () => window.Valid(true));
        }

        private static List<PilotControl> Describe(AutomationElement root, PilotWindow window, CancellationToken token, Func<bool> current)
        {
            var found = new List<PilotControl>();
            var walker = TreeWalker.ControlViewWalker;
            var pending = new Queue<AutomationElement>();
            pending.Enqueue(root);
            int budget = 400;
            while (pending.Count > 0 && budget > 0 && found.Count < 70)
            {
                token.ThrowIfCancellationRequested();
                if (!current()) throw new InvalidOperationException();
                var parent = pending.Dequeue();
                for (var el = walker.GetFirstChild(parent); el != null && --budget > 0 && found.Count < 70; el = walker.GetNextSibling(el))
                {
                    token.ThrowIfCancellationRequested();
                    var info = el.Current;
                    if (info.IsOffscreen || info.IsPassword || !info.IsEnabled || info.ProcessId != window.Pid) continue;
                    var type = info.ControlType;
                    // Never traverse a browser document, edit field or password.
                    if (type != ControlType.Edit && type != ControlType.Document) pending.Enqueue(el);
                    if (type != ControlType.Edit && type != ControlType.Document && type != ControlType.Button &&
                        type != ControlType.TabItem && type != ControlType.MenuItem && type != ControlType.CheckBox &&
                        type != ControlType.Text && type != ControlType.Hyperlink) continue;
                    if (type == ControlType.Document && window.App != "notepad") continue;
                    var rect = info.BoundingRectangle;
                    if (rect.IsEmpty || rect.Width < 2 || rect.Height < 2 || rect.Width > 16000 || rect.Height > 16000) continue;
                    var bounds = new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
                    if (!window.Bounds.Contains(bounds)) continue;
                    string name = info.Name ?? "", kind = type.ProgrammaticName.Replace("ControlType.", "");
                    if (name.Length > 95) name = name.Substring(0, 95) + "…";
                    var operation = Allow(window.App, kind, info.AutomationId, name);
                    if (type == ControlType.Edit || type == ControlType.Document)
                        name = operation == PilotOperation.Inspect ? "Text field" : operation == PilotOperation.Fill ?
                            "Replace with" : operation == PilotOperation.Search ? "Search" : "Text editor";
                    if (name.Length == 0) continue;
                    found.Add(new PilotControl { Number = found.Count + 1, Element = el, Name = name, Kind = kind, Id = info.AutomationId,
                        Identity = el.GetRuntimeId(), Bounds = bounds, Operation = operation });
                }
            }
            return found;
        }

        internal static string Apply(PilotWindow target, PilotControl request, string value, PilotGuard guard, CancellationToken token)
        {
            if (guard.Paused || request.Operation == PilotOperation.Inspect || !target.Valid(true)) throw new InvalidOperationException();
            var item = Read(target, token).SingleOrDefault(request.Same);
            if (item == null) throw new InvalidOperationException();
            return ApplyControl(item, value, guard, token, () => target.Valid(true));
        }

        private static string ApplyControl(PilotControl item, string value, PilotGuard guard, CancellationToken token, Func<bool> current)
        {
            if (guard.Paused || token.IsCancellationRequested || !current()) throw new InvalidOperationException();
            object pattern;
            Action action;
            switch (item.Operation)
            {
                case PilotOperation.Calculate:
                    if (!item.Element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) throw new InvalidOperationException();
                    action = ((InvokePattern)pattern).Invoke;
                    break;
                case PilotOperation.Tab:
                    if (!item.Element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern)) throw new InvalidOperationException();
                    action = ((SelectionItemPattern)pattern).Select;
                    break;
                case PilotOperation.EnterText:
                case PilotOperation.Search:
                case PilotOperation.Fill:
                    if (string.IsNullOrWhiteSpace(value) || value.Length > 240 || value.Any(char.IsControl) ||
                        !item.Element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) throw new InvalidOperationException();
                    var field = (ValuePattern)pattern;
                    if (field.Current.IsReadOnly || field.Current.Value != "") throw new InvalidOperationException();
                    action = () => field.SetValue(value);
                    break;
                default: throw new InvalidOperationException();
            }
            // Looking up the pattern crosses process boundaries. A control can be
            // recycled or moved even when the outer window hasn't changed.
            var info = item.Element.Current;
            var rect = info.BoundingRectangle;
            if (info.IsPassword || !info.IsEnabled || info.IsOffscreen || rect.IsEmpty ||
                item.Identity == null || !item.Identity.SequenceEqual(item.Element.GetRuntimeId()) ||
                item.Id != info.AutomationId || info.ControlType.ProgrammaticName != "ControlType." + item.Kind ||
                item.Bounds != new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height))
                throw new InvalidOperationException();
            if (pattern is InvokePattern || pattern is SelectionItemPattern)
            {
                var name = info.Name ?? "";
                if (item.Name != (name.Length > 95 ? name.Substring(0, 95) + "…" : name))
                    throw new InvalidOperationException();
            }
            else if (((ValuePattern)pattern).Current.Value != "") throw new InvalidOperationException();
            if (!current() || guard.Paused || token.IsCancellationRequested) throw new InvalidOperationException();
            action();
            if (!current() || guard.Paused || token.IsCancellationRequested) return "Check the result before continuing.";
            if (item.Operation == PilotOperation.Calculate) return "Calculator accepted the button request. Check its display.";
            if (item.Operation == PilotOperation.Tab)
                return ((SelectionItemPattern)pattern).Current.IsSelected ? "Tab selected." : "Tab selection unconfirmed.";
            return ((ValuePattern)pattern).Current.Value == value ? "Text verified in the selected field." : "Check the text before continuing.";
        }
    }
}
