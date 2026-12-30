using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Platform
{
    internal sealed class WorkspaceMove
    {
        internal LaunchCandidate App;
        internal IntPtr Handle;
        internal uint Pid, Thread;
        internal WorkspaceSlot Previous;
        internal bool Minimized;
        internal bool SameAs(WorkspaceMove other)
        {
            return other != null && other.Handle == Handle && other.Pid == Pid && other.Thread == Thread;
        }
    }

    internal sealed partial class WindowsLocalTools
    {
        // Only use built-in targets and app grants. Never read titles, tab URLs or documents.
        internal static Dictionary<string, LaunchCandidate> WorkspaceTargets(SettingsStore store)
        {
            var targets = new Dictionary<string, LaunchCandidate>();
            foreach (var grant in store.ListGrants(Capability.App))
            {
                if (!LocalTools.ValidAlias(grant.Key) || (!grant.Value.StartsWith("file|", StringComparison.Ordinal) &&
                    !grant.Value.StartsWith("package|", StringComparison.Ordinal))) continue;
                string path = DisplayGrant(grant.Value);
                if (path != grant.Value && (InstalledApps.IsPackage(path) || File.Exists(path)))
                    targets[grant.Key] = new LaunchCandidate(Capability.App, grant.Key, path, grant.Value);
            }
            foreach (string alias in PackagedApps.Keys)
            {
                if (targets.ContainsKey(alias)) continue;
                var app = FindPackagedApp(alias);
                if (app != null) targets.Add(alias, app);
            }
            string steam = FindRegisteredApp("steam.exe") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steam.exe");
            var extras = new Dictionary<string,string> {
                {"brave", FindDesktopApp("brave.exe")}, {"steam", steam}, {"great launcher", FindGreatLauncher()},
                {"file explorer", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")},
                {"spotify", FindDesktopApp("spotify.exe")}
            };
            foreach (var pair in extras)
                if (!targets.ContainsKey(pair.Key) && File.Exists(pair.Value))
                    targets.Add(pair.Key, new LaunchCandidate(Capability.App, pair.Key, pair.Value, null));
            return targets;
        }

        private static bool WorkspaceMatch(LaunchCandidate app, IntPtr hwnd, out uint pid, out uint thread)
        {
            bool package = InstalledApps.IsPackage(app.Target);
            string cls = package ? null : string.Equals(Path.GetFileName(app.Target), "explorer.exe", StringComparison.OrdinalIgnoreCase)
                ? "CabinetWClass" : app.Alias == "brave" ? "Chrome_WidgetWin_1" : null;
            return MatchAppWindow(hwnd, package ? app.Target : null, package ? null : app.Target, cls, out pid, out thread);
        }

        internal static WorkspaceMove FindWorkspaceWindow(LaunchCandidate app, bool all, CancellationToken token)
        {
            WorkspaceMove found = null;
            bool complete = EnumWindows((hwnd,data) => {
                if (token.IsCancellationRequested) return false;
                uint pid,thread;
                if (!WorkspaceMatch(app, hwnd, out pid, out thread)) return true;
                if (found != null) return false;
                found = new WorkspaceMove { App=app, Handle=hwnd, Pid=pid, Thread=thread };
                return true;
            }, IntPtr.Zero);
            token.ThrowIfCancellationRequested();
            if (!complete) throw new InvalidOperationException("Multiple or unavailable windows");
            if (found == null) return null;
            var display = Screen.FromHandle(found.Handle);
            int number = WorkspaceSlot.ScreenNumber(display.DeviceName);
            if (!WorkspaceSlot.Allowed(number, all)) throw new InvalidOperationException("Protected display");
            var placement = new LayoutPlacement { Size = Marshal.SizeOf(typeof(LayoutPlacement)) };
            if (!GetWindowPlacement(found.Handle, ref placement)) throw new InvalidOperationException();
            found.Minimized = placement.Show == 2;
            var rect = Rectangle.FromLTRB(placement.Left,placement.Top,placement.Right,placement.Bottom);
            rect.Offset(display.WorkingArea.X - display.Bounds.X, display.WorkingArea.Y - display.Bounds.Y);
            found.Previous = WorkspaceSlot.Capture(app.Alias, number, display.WorkingArea, rect, placement.Show == 3);
            if (found.Previous == null) throw new InvalidOperationException("Window off screen");
            return found;
        }

        internal static List<WorkspaceSlot> CaptureWorkspace(IEnumerable<LaunchCandidate> apps, bool all, CancellationToken token)
        {
            var slots = new List<WorkspaceSlot>();
            var used = new HashSet<IntPtr>();
            foreach (var app in apps)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var move = FindWorkspaceWindow(app, all, token);
                    if (move != null && !move.Minimized && used.Add(move.Handle)) slots.Add(move.Previous);
                }
                catch (InvalidOperationException) { } // Never guess between two matching windows.
            }
            return slots;
        }

        internal static void OpenWorkspaceApp(SettingsStore store, LaunchCandidate app, CancellationToken token)
        {
            var owner = new WindowsLocalTools();
            var resolved = owner.ResolveLaunch(Capability.App, app.Alias, store.FindGrant(Capability.App, app.Alias), null, token);
            if (resolved == null || resolved.Identity == null || resolved.Address != null ||
                (app.Identity != null && app.Identity != resolved.Identity) ||
                !string.Equals(app.Target, resolved.Target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Launch target changed");
            // The user explicitly approved the previewed target once. Do not create permanent grants.
            if (owner.LaunchResolved(resolved, token) == null) throw new InvalidOperationException("Unavailable");
        }

        internal static bool PlaceWorkspaceWindow(WorkspaceMove move, WorkspaceSlot slot, bool minimise, bool all, CancellationToken token)
        {
            Screen display = Screen.AllScreens.FirstOrDefault(s => WorkspaceSlot.ScreenNumber(s.DeviceName) == slot.Monitor);
            if (display == null || !WorkspaceSlot.Allowed(slot.Monitor, all)) return false;
            var current = FindWorkspaceWindow(move.App, all, token);
            if (!move.SameAs(current)) return false;
            var target = slot.Target(display.WorkingArea);
            if (target.Width < 80 || target.Height < 60) return false;
            target.Offset(display.Bounds.X - display.WorkingArea.X, display.Bounds.Y - display.WorkingArea.Y);
            var placement = new LayoutPlacement {
                Size = Marshal.SizeOf(typeof(LayoutPlacement)), Flags = 4, // WPF_ASYNCWINDOWPLACEMENT
                Show = minimise ? 7 : slot.Maximised ? 3 : 4,
                Left = target.Left, Top = target.Top, Right = target.Right, Bottom = target.Bottom
            };
            token.ThrowIfCancellationRequested();
            if (!SetWindowPlacement(move.Handle, ref placement)) return false;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (token.WaitHandle.WaitOne(50)) token.ThrowIfCancellationRequested();
                var read = new LayoutPlacement { Size = placement.Size };
                uint pid, thread;
                if (!WorkspaceMatch(move.App,move.Handle,out pid,out thread) || pid != move.Pid || thread != move.Thread)
                    return false;
                if (!GetWindowPlacement(move.Handle,ref read)) return false;
                if (Screen.FromHandle(move.Handle).DeviceName == display.DeviceName &&
                    (minimise ? read.Show == 2 : slot.Maximised ? read.Show == 3 :
                     read.Show == 1 && Math.Abs(read.Left - target.Left) <= 12 && Math.Abs(read.Top - target.Top) <= 12 &&
                     Math.Abs(read.Right - target.Right) <= 12 && Math.Abs(read.Bottom - target.Bottom) <= 12)) return true;
            }
            return false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LayoutPlacement
        {
            public int Size, Flags, Show, MinX, MinY, MaxX, MaxY, Left, Top, Right, Bottom;
        }
        [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref LayoutPlacement placement);
        [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref LayoutPlacement placement);
    }
}
