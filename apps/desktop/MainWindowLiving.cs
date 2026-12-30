
using System;
using System.Diagnostics;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private const int StyleMask = 3, NoAutoDream = 4, NoIntro = 8, ShowTitles = 16, HideSchedule = 32;
        private int livingFlags;
        private DreamWindow dream;
        private Timer idleCheck;
        private readonly Stopwatch lastActivity = Stopwatch.StartNew();

        private void AddLivingTools()
        {
            if (settings == null || assistant == null) return;
            try { livingFlags = settings.LivingFlags; }
            catch (Exception error) { if (!Program.IsStorageError(error)) throw; livingFlags = NoAutoDream; }
            var menu = new ToolStripMenuItem("Dream & startup") { DropDown = HermesTheme.Menu() };
            settingsMenu.Items.Add(menu);
            AddSettingsHeading("Everyday");
            var daily = SettingsGroup("Daily tools");
            daily.Add("Morning briefing…", null, delegate { ShowBriefingSettings(); });
            daily.Add("Brief me now", null, delegate { Submit("Brief me"); });
            daily.Add(new ToolStripSeparator());
            daily.Add("Workspaces…", null, delegate { ShowWorkspaces(); });
            daily.Add("Website watch…", null, delegate { ShowSiteWatch(""); });
            var media = SettingsGroup("Music and movies");
            media.Add("Personal soundtrack…", null, delegate { ShowSoundtrackSettings(); });
            AddCompanionMenu(media);
            menu.DropDownItems.Add("Dream now", null, delegate { BeginInvoke(new Action(EnterDream)); });
            var auto = menu.DropDownItems.Add("After 5 idle minutes on this PC", null, delegate { SaveLiving(livingFlags ^ NoAutoDream); }) as ToolStripMenuItem;
            var next = menu.DropDownItems.Add("Show next appointment time", null, delegate { SaveLiving(livingFlags ^ HideSchedule); }) as ToolStripMenuItem;
            var title = menu.DropDownItems.Add("Include private appointment titles", null, delegate { SaveLiving(livingFlags ^ ShowTitles); }) as ToolStripMenuItem;
            menu.DropDownItems.Add(new ToolStripSeparator());
            string[] labels = { "Celestial", "Deep space", "Minimalist" };
            var styles = new ToolStripMenuItem[labels.Length];
            for (int i=0;i<labels.Length;i++)
            {
                int index = i;
                styles[i] = menu.DropDownItems.Add(labels[i], null, delegate { SaveLiving((livingFlags & ~StyleMask) | index); }) as ToolStripMenuItem;
            }
            menu.DropDownItems.Add(new ToolStripSeparator());
            var intro = menu.DropDownItems.Add("Animate startup greeting", null, delegate {
                SaveLiving(livingFlags ^ NoIntro);
                if ((livingFlags & NoIntro) != 0) core.EndIntro();
            }) as ToolStripMenuItem;
            menu.DropDownItems.Add("Preview animation", null, delegate { BeginIntro(true); });
            menu.DropDownOpening += delegate {
                for (int i=0;i<styles.Length;i++) styles[i].Checked = (livingFlags & StyleMask) == i;
                auto.Checked = (livingFlags & NoAutoDream) == 0;
                next.Checked = (livingFlags & HideSchedule) == 0;
                title.Enabled = next.Checked;
                title.Checked = next.Checked && (livingFlags & ShowTitles) != 0;
                intro.Checked = (livingFlags & NoIntro) == 0;
            };
            core.MouseDown += delegate { core.EndIntro(); };
        }

        private void SaveLiving(int flags)
        {
            try { settings.LivingFlags = flags; livingFlags = flags; }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                ShowState("Couldn't save the display settings.");
            }
        }

        private bool CanBeginIntro(bool preview)
        {
            return !closing && assistant!=null && !hasTurn && !assistant.Preferences.ReduceMotion &&
                (preview || (livingFlags & NoIntro)==0) && WindowState!=FormWindowState.Minimized &&
                DesktopButton.SurfaceMotionEnabled;
        }

        private void BeginIntro(bool preview)
        {
            if(CanBeginIntro(preview) && (preview || !core.Booting))core.StartIntro(BootLines());
        }

        private void StartLiving()
        {
            if (settings == null || assistant == null || idleCheck != null) return;
            InspectServices();
            if(core.Booting)core.UpdateIntro(BootLines());
            else if(restoreOrb && !startInWorkPanel)BeginIntro(false);
            lastActivity.Restart();
            StartIdleCheck(DreamWindow.Idle);
        }

        private void StartIdleCheck(Func<bool> sessionIdle)
        {
            if (idleCheck != null) idleCheck.Dispose();
            idleCheck = new Timer { Interval = 1000 };
            idleCheck.Tick += delegate { CheckDreamIdle(lastActivity.Elapsed, sessionIdle()); };
            idleCheck.Start();
        }

        internal void CheckDreamIdle(TimeSpan elapsed, bool desktopIdle)
        {
            if (dream != null || closing || (livingFlags & NoAutoDream) != 0) return;
            // Focus may be on the second display. A foreground-only check resets
            // the timer forever in that case. Track input across the session.
            if (!Visible || !Enabled || WindowState == FormWindowState.Minimized || movieMode ||
                (ActiveForm != null && ActiveForm != this) || settingsMenu.Visible ||
                hasTurn || missions.Busy || (voice != null && voice.IsTurnActive) || RoutineActive || BriefingPending ||
                InboxActive || checkpoint.Pending || launchRequest != null || watch.Running ||
                multiWork != null || !string.IsNullOrWhiteSpace(command.Text))
            {
                lastActivity.Restart();
                return;
            }
            if (elapsed.TotalMinutes >= 5 && desktopIdle && DreamDisplay() != null) EnterDream();
        }

        internal static string DreamLine(string next, bool showTitle)
        {
            if (next == null || showTitle) return next;
            int first = next.IndexOf('·');
            int second = first < 0 ? -1 : next.IndexOf('·', first + 1);
            return second < 0 ? null : next.Substring(0, second).TrimEnd();
        }

        private bool TryDreamCommand(string text, CommandSource source)
        {
            if (!DreamIntent.Starts(text, source)) return false;
            EnterDream();
            return true;
        }

        private Screen DreamDisplay()
        {
            var displays = Screen.AllScreens;
            var screen = Array.Find(displays, s => s.DeviceName.EndsWith(@"\DISPLAY1", StringComparison.OrdinalIgnoreCase));
            if (screen == null && displays.Length == 1 && !displays[0].DeviceName.EndsWith(@"\DISPLAY2",StringComparison.OrdinalIgnoreCase))
                screen = displays[0];
            return screen != null && Screen.FromControl(this).DeviceName == screen.DeviceName ? screen : null;
        }

        private void EnterDream()
        {
            if (closing || IsDisposed || dream != null || !Visible || WindowState == FormWindowState.Minimized) return;
            lastActivity.Restart();
            var screen = DreamDisplay();
            if (screen == null)
            { ShowState("Move " + RoninIdentity.Display + " to screen 1 to start Dream Mode."); return; }
            core.EndIntro();
            var window = new DreamWindow(screen.Bounds, (DreamStyle)(livingFlags & StyleMask),
                assistant.Preferences.ReduceMotion || !SystemInformation.IsMenuAnimationEnabled || SystemInformation.HighContrast,
                () => (livingFlags & HideSchedule) != 0 ? null : DreamLine(NextDreamReminder(), (livingFlags & ShowTitles) != 0));
            dream = window;
            window.FormClosed += delegate {
                dream = null;
                lastActivity.Restart();
                if (!closing && !IsDisposed) UpdateCoreActivity();
            };
            UpdateCoreActivity();
            window.Show(this);
        }

        private void ExitDream()
        {
            lastActivity.Restart();
            if (dream != null) dream.Close();
        }

        private void DisposeLiving()
        {
            if (idleCheck != null) idleCheck.Dispose();
            if (dream != null) { dream.Dispose(); dream = null; }
            CancelBriefing();
        }
    }
}
