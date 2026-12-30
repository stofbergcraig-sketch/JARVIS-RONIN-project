using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly WorkShortcut workShortcut;
        private readonly bool startInWorkPanel;
        private WorkPanel workPanel;
        private string workQuestion;
        private const int WorkPanelHotKey = 901, WorkTalkHotKey = 902;
        private const uint AltControlNoRepeat = 0x4003;
        private bool panelHotkeyRegistered, voiceHotkeyRegistered;
        private IntPtr workHotkeyWindow;

        private void RegisterWorkHotkeys(IntPtr window)
        {
            workHotkeyWindow = window;
            panelHotkeyRegistered = RegisterHotKey(window, WorkPanelHotKey, AltControlNoRepeat, (uint)Keys.K);
            voiceHotkeyRegistered = RegisterHotKey(window, WorkTalkHotKey, AltControlNoRepeat | 0x0004, (uint)Keys.K);
            if (workPanel != null) workPanel.SetHotkeys(panelHotkeyRegistered, voiceHotkeyRegistered);
        }

        private void UnregisterWorkHotkeys()
        {
            if (panelHotkeyRegistered) UnregisterHotKey(workHotkeyWindow, WorkPanelHotKey);
            if (voiceHotkeyRegistered) UnregisterHotKey(workHotkeyWindow, WorkTalkHotKey);
            panelHotkeyRegistered = voiceHotkeyRegistered = false;
            workHotkeyWindow = IntPtr.Zero;
        }

        protected override void WndProc(ref Message message)
        {
            if(message.Msg==0x007E)DisplayArrangementChanged(); // WM_DISPLAYCHANGE
            if (message.Msg==0x0218 && message.WParam.ToInt64()==4) // PBT_APMSUSPEND
            {
                DiscardDraft(false);
                StopPhoneLink();
                EndWindowConversation();
            }
            if (message.Msg == 0x007F && message.WParam.ToInt64() == 1 && !Disposing && !IsDisposed)
            {
                message.Result = LauncherMark.Handle;
                return;
            }
            if (message.Msg == 0x0006 && (message.WParam.ToInt64() & 0xffff) != 0) TrackPreviousApp(message.LParam);
            if (message.Msg == 0x0312 && Enabled && !closing && launchRequest == null)
            {
                long id = message.WParam.ToInt64();
                if (DispatchControlShortcut(id, message.LParam)) return;
                if (id == WorkPanelHotKey && panelHotkeyRegistered)
                {
                    if (workPanel != null && workPanel.Visible && workPanel.Expanded)
                        workPanel.Retract();
                    else
                        ShowWorkPanel(true);
                    return;
                }
                if (id == WorkTalkHotKey && voiceHotkeyRegistered)
                {
                    TalkLocally();
                    return;
                }
            }
            base.WndProc(ref message);
        }

        private void TalkLocally()
        {
            if (workPanel != null && workPanel.OwnedForms.Length != 0)
                return;
            RestoreWindow();
            SetCompact(true);
            BeginTalk();
        }

        [DllImport("user32.dll", EntryPoint="RegisterHotKey", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterWindowsKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", EntryPoint="UnregisterHotKey", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReleaseWindowsKey(IntPtr window, int id);

        internal static bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key)
        {
            if(!Platform.VoicePolicy.Isolated)return RegisterWindowsKey(window,id,modifiers,key);
#if RONIN_TESTS
            return ReviewShortcuts.Reserve(window,id,modifiers,key);
#else
            return false;
#endif
        }

        internal static bool UnregisterHotKey(IntPtr window, int id)
        {
            if(!Platform.VoicePolicy.Isolated)return ReleaseWindowsKey(window,id);
#if RONIN_TESTS
            return ReviewShortcuts.Release(window,id);
#else
            return false;
#endif
        }

        private bool OpenWork()
        {
            return WorkShortcut.Open(WorkAddress() ?? WorkShortcut.DefaultAddress);
        }

        private string WorkAddress()
        {
            try { return workShortcut == null ? null : workShortcut.Load(); }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                return null;
            }
        }

        private void EditWorkShortcut(Form owner)
        {
            if (workShortcut == null || closing)
                return;
            var current=owner as WorkChatWindow;
            using (var dialog = new WorkShortcutDialog(workShortcut, () =>
                {
                    if (workPanel != null) workPanel.SetLinked(WorkAddress() != null);
                    // Changing a link must not destroy a browser draft or an
                    // unfinished sign-in. The user chooses when to navigate.
                    if (workChat != null && !workChat.IsDisposed) workChat.SetSavedAddress(WorkAddress());
                }, current==null?null:current.ConversationAddress()))
                dialog.ShowDialog(owner);
        }

        private bool CopyWorkQuestion()
        {
            string text = string.IsNullOrWhiteSpace(command.Text) ? workQuestion : command.Text;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (ExternalException) { return false; }
        }

        private Point? WorkButtonPosition()
        {
            try { return workShortcut == null ? null : workShortcut.LoadPosition(); }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                return null;
            }
        }

        private void ShowWorkPanel() { ShowWorkPanel(false); }

        private void ShowWorkPanel(bool keyboard, bool inStartup = false)
        {
            if (closing || launchRequest != null)
                return;
            if (workPanel == null || workPanel.IsDisposed)
            {
                workPanel = new WorkPanel(Screen.FromControl(this).WorkingArea, WorkButtonPosition(),
                    () => assistant != null && assistant.Preferences.ReduceMotion,
                    OpenWork, () => EditWorkShortcut(workPanel), CopyWorkQuestion, RestoreWindow, TalkLocally, Close,
                    position => { if (workShortcut != null) workShortcut.SavePosition(position); });
                workPanel.SetLinked(WorkAddress() != null);
                workPanel.SetHotkeys(panelHotkeyRegistered, voiceHotkeyRegistered);
            }
            if (!workPanel.Visible)
                workPanel.Show();
            if (Visible)
            {
                if (!inStartup)
                {
                    wakeEnabled = false;
                    CancelVoice();
                    ApplyVoiceSettings();
                }
                Hide();
            }
            if (keyboard)
                workPanel.Expand(true);
        }
    }
}
