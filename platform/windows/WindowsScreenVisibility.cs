using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Core
{
    internal interface IScreenWindows
    {
        TurnResult ChangeScreen(CommandRequest request, Capability action, CancellationToken token);
    }
}

namespace Hermes.Platform
{
    internal sealed partial class WindowsLocalTools : IScreenWindows
    {
        private readonly object screenVisibilityLock = new object();
        private readonly List<ScreenWindow> clearedWindows = new List<ScreenWindow>();

        private sealed class ScreenWindow
        {
            internal IntPtr Handle;
            internal uint Process, Thread;
            internal string ClassName;
            internal LayoutPlacement Placement;
        }

        TurnResult IScreenWindows.ChangeScreen(CommandRequest request, Capability action, CancellationToken token)
        {
            lock (screenVisibilityLock)
            {
                token.ThrowIfCancellationRequested();
                return action == Capability.ClearScreen ? ClearScreen(request, token) : RestoreScreen(request, token);
            }
        }

        private TurnResult ClearScreen(CommandRequest request, CancellationToken token)
        {
            // A manual restore or close ends our responsibility for that window.
            // Preserve undo for any remaining windows that are still minimised.
            clearedWindows.RemoveAll(item => !StillScreenWindow(item) || !IsIconic(item.Handle));
            if (clearedWindows.Count != 0)
                return ScreenResult(request, "A clear-screen session is already open. Say “Restore my screen” before clearing again.");

            const int limit = 80;
            var targets = new List<ScreenWindow>();
            uint ownProcess = GetCurrentProcessId();
            bool finished = EnumWindows((handle, ignored) =>
            {
                if (token.IsCancellationRequested || targets.Count >= limit) return false;
                var candidate = EligibleScreenWindow(handle, ownProcess);
                if (candidate != null) targets.Add(candidate);
                return true;
            }, IntPtr.Zero);
            token.ThrowIfCancellationRequested();
            if (!finished)
                return new TurnResult(request.Id, TurnState.Unavailable, "Windows did not provide a complete list of eligible windows. No windows were changed.");
            if (targets.Count == 0)
                return ScreenResult(request, "There are no eligible windows to minimise.");

            foreach (var target in targets)
            {
                token.ThrowIfCancellationRequested();
                var current = EligibleScreenWindow(target.Handle, ownProcess);
                if (!SameScreenWindow(target, current)) continue;
                if (ShowWindowAsync(current.Handle, 7)) // SW_SHOWMINNOACTIVE
                    clearedWindows.Add(current);
            }
            WaitForScreenState(clearedWindows, true, token);
            int observed = clearedWindows.Count(item => StillScreenWindow(item) && IsIconic(item.Handle));
            if (observed == 0 && clearedWindows.Count == 0)
                return new TurnResult(request.Id, TurnState.Unavailable, "Windows did not accept any minimise requests.");
            string message = CountWindows(observed, "minimised") + " Say “Restore my screen” to restore them during this session.";
            if (observed < targets.Count) message += " Some windows did not confirm the change.";
            return ScreenResult(request, message, Capability.ClearScreen);
        }

        private TurnResult RestoreScreen(CommandRequest request, CancellationToken token)
        {
            var attempted = new List<ScreenWindow>();
            clearedWindows.RemoveAll(item => !StillScreenWindow(item) || !IsIconic(item.Handle));
            if (clearedWindows.Count == 0)
                return ScreenResult(request, "There are no windows from this session to restore.");
            foreach (var item in clearedWindows)
            {
                token.ThrowIfCancellationRequested();
                if (!StillScreenWindow(item) || !IsIconic(item.Handle)) continue;
                var placement = item.Placement;
                placement.Flags = 4; // WPF_ASYNCWINDOWPLACEMENT
                placement.Show = placement.Show == 3 ? 3 : 4; // SW_SHOWMAXIMIZED or SW_SHOWNOACTIVATE
                if (SetWindowPlacement(item.Handle, ref placement)) attempted.Add(item);
            }
            WaitForScreenState(attempted, false, token);
            int observed = attempted.Count(item => StillScreenWindow(item) && !IsIconic(item.Handle));
            clearedWindows.RemoveAll(item => !StillScreenWindow(item) || !IsIconic(item.Handle));
            string message = CountWindows(observed, "restored");
            if (clearedWindows.Count != 0) message += " Some windows are still minimised. You can retry or open them from the taskbar.";
            return ScreenResult(request, message, observed == 0 ? (Capability?)null : Capability.RestoreScreen);
        }

        private static string CountWindows(int count, string verb)
        {
            return count.ToString(CultureInfo.CurrentCulture) + (count == 1 ? " window " : " windows ") + verb + ".";
        }

        private static TurnResult ScreenResult(CommandRequest request, string message, Capability? action = null)
        {
            return new TurnResult(request.Id, TurnState.Complete, message, completedAction: action);
        }

        private static void WaitForScreenState(List<ScreenWindow> windows, bool iconic, CancellationToken token)
        {
            var timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 550 &&
                windows.Any(item => StillScreenWindow(item) && IsIconic(item.Handle) != iconic))
            {
                if (token.WaitHandle.WaitOne(30)) token.ThrowIfCancellationRequested();
            }
            token.ThrowIfCancellationRequested();
        }

        private static ScreenWindow EligibleScreenWindow(IntPtr handle, uint ownProcess)
        {
            const int owner = 4, extendedStyle = -20, windowStyle = -16, tool = 0x80, noActivate = 0x08000000;
            const int minimiseBox = 0x00020000, caption = 0x00C00000;
            if (handle == GetShellWindow() || !IsWindowVisible(handle) || IsIconic(handle) ||
                GetWindow(handle, owner) != IntPtr.Zero || GetLastActivePopup(handle) != handle)
                return null;
            if ((GetWindowLongW(handle, extendedStyle) & (tool | noActivate)) != 0) return null;
            int style = GetWindowLongW(handle, windowStyle);
            if ((style & minimiseBox) == 0) return null;
            uint process;
            uint thread = GetWindowThreadProcessId(handle, out process);
            if (thread == 0 || process == ownProcess) return null;
            string name = ScreenClass(handle);
            if (name == null || name == "#32770" || name == "Progman" || name == "WorkerW" || name == "Shell_TrayWnd" ||
                name == "Shell_SecondaryTrayWnd") return null;
            int cloaked;
            if (DwmGetWindowAttribute(handle, 14, out cloaked, sizeof(int)) != 0 || cloaked != 0) return null;
            var placement = new LayoutPlacement { Size = Marshal.SizeOf(typeof(LayoutPlacement)) };
            if (!GetWindowPlacement(handle, ref placement) || (placement.Show != 1 && placement.Show != 3)) return null;
            NativeRectangle rect;
            if (!GetWindowRect(handle, out rect)) return null;
            Rectangle bounds = Screen.FromHandle(handle).Bounds;
            if (((style & caption) == 0 || placement.Show != 3) && rect.Left <= bounds.Left && rect.Top <= bounds.Top &&
                rect.Right >= bounds.Right && rect.Bottom >= bounds.Bottom) return null;
            return new ScreenWindow { Handle = handle, Process = process, Thread = thread, ClassName = name, Placement = placement };
        }

        private static bool SameScreenWindow(ScreenWindow earlier, ScreenWindow current)
        {
            return current != null && earlier.Handle == current.Handle && earlier.Thread == current.Thread &&
                earlier.Process == current.Process && earlier.ClassName == current.ClassName;
        }

        private static bool StillScreenWindow(ScreenWindow item)
        {
            uint process;
            return GetWindowThreadProcessId(item.Handle, out process) == item.Thread && process == item.Process &&
                ScreenClass(item.Handle) == item.ClassName;
        }

        private static string ScreenClass(IntPtr handle)
        {
            var name = new StringBuilder(256);
            return GetClassNameW(handle, name, name.Capacity) == 0 ? null : name.ToString();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectangle { internal int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRectangle rect);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr handle, int show);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out int value, int size);
    }
}
