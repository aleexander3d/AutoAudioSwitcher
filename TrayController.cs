using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;

namespace AutoAudioSwitcher
{
    public sealed class TrayController : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 0x4141;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private sealed class HotkeyWindow : NativeWindow, IDisposable
        {
            private readonly Action _onHotkey;
            private bool _registered;

            public HotkeyWindow(Action onHotkey)
            {
                _onHotkey = onHotkey;
                CreateParams cp = new CreateParams();
                cp.Caption = "AutoAudioSwitcher_HotkeySink";
                CreateHandle(cp);
            }

            public bool SetPreset(string preset, out string errorMsg)
            {
                errorMsg = null;
                UnregisterCurrent();

                if (string.IsNullOrEmpty(preset) ||
                    string.Equals(preset, "None", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                uint mods = 0;
                uint vk = 0;
                if (string.Equals(preset, "Ctrl+Alt+A", StringComparison.OrdinalIgnoreCase))
                {
                    mods = MOD_CONTROL | MOD_ALT | MOD_NOREPEAT;
                    vk = 0x41;
                }
                else if (string.Equals(preset, "Ctrl+Shift+A", StringComparison.OrdinalIgnoreCase))
                {
                    mods = MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT;
                    vk = 0x41;
                }
                else if (string.Equals(preset, "Ctrl+Alt+S", StringComparison.OrdinalIgnoreCase))
                {
                    mods = MOD_CONTROL | MOD_ALT | MOD_NOREPEAT;
                    vk = 0x53;
                }
                else
                {
                    return true;
                }

                if (Handle != IntPtr.Zero)
                {
                    bool ok = RegisterHotKey(Handle, HOTKEY_ID, mods, vk);
                    _registered = ok;
                    if (!ok)
                    {
                        errorMsg = Loc.F("hotkey.register_fail", preset);
                        return false;
                    }
                }
                return true;
            }

            private void UnregisterCurrent()
            {
                if (_registered && Handle != IntPtr.Zero)
                {
                    try
                    {
                        UnregisterHotKey(Handle, HOTKEY_ID);
                    }
                    catch
                    {
                        // Ignore
                    }
                    _registered = false;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
                {
                    if (_onHotkey != null)
                    {
                        _onHotkey();
                    }
                    return;
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                UnregisterCurrent();
                if (Handle != IntPtr.Zero)
                {
                    DestroyHandle();
                }
            }
        }

        private enum TrayIconKind
        {
            Unknown = 0,
            PrimaryOn = 1,
            Fallback = 2,
            Paused = 3
        }

        private readonly System.Windows.Application _wpfApp;
        private readonly Dispatcher _dispatcher;
        private readonly HidDetector _hidDetector;
        private readonly object _cfgLock = new object();
        private AppConfig _config;

        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _miStatus;
        private readonly ToolStripMenuItem _miOpenSettings;
        private readonly ToolStripMenuItem _miAutoSwitch;
        private readonly ToolStripMenuItem _miMicMenu;
        private readonly ToolStripMenuItem _miResetApps;
        private readonly ToolStripMenuItem _miStartup;
        private readonly ToolStripMenuItem _miExit;

        private readonly HotkeyWindow _hotkeyWindow;
        private string _activeHotkeyPreset = "";

        private readonly ManualResetEvent _wakeEvent = new ManualResetEvent(false);
        private readonly Thread _pollThread;
        private volatile bool _stopRequested;
        private volatile bool _disposed;

        private string _lastWinnerKey = null;
        private string _lastMicWinnerKey = null;
        private TrayIconKind _currentIconKind = (TrayIconKind)(-1);
        private Icon _currentIcon;
        private IntPtr _currentHIcon = IntPtr.Zero;

        private MainWindow _mainWindow;
        private EvaluationResult _lastEval;
        private EvaluationResult _lastMicEval;
        private AudioDeviceInfo _lastDefaultOut;
        private AudioDeviceInfo _lastDefaultMic;

        private static string L(string es, string en)
        {
            return Loc.IsEnglish ? en : es;
        }

        public TrayController(System.Windows.Application wpfApp, AppConfig initialConfig)
        {
            _wpfApp = wpfApp;
            _dispatcher = wpfApp.Dispatcher;
            _config = CloneConfig(initialConfig);
            _hidDetector = new HidDetector();

            _menu = new ContextMenuStrip();
            _menu.ShowImageMargin = false;
            _menu.ShowCheckMargin = true;
            _menu.Opening += OnMenuOpening;

            _miStatus = new ToolStripMenuItem(L("Iniciando...", "Starting..."));
            _miStatus.Enabled = false;

            _miOpenSettings = new ToolStripMenuItem(L("Abrir configuraci\u00F3n...", "Open settings..."));
            _miOpenSettings.Font = new Font(_miOpenSettings.Font, FontStyle.Bold);
            _miOpenSettings.Click += OnOpenSettingsClick;

            _miAutoSwitch = new ToolStripMenuItem(FormatAutoSwitchMenuText(_config.AutoSwitchEnabled));
            _miAutoSwitch.Checked = _config.AutoSwitchEnabled;
            _miAutoSwitch.Click += OnToggleAutoSwitchClick;

            _miMicMenu = new ToolStripMenuItem(L("Micr\u00F3fono", "Microphone"));

            _miResetApps = new ToolStripMenuItem(L("Restablecer apps fijadas", "Reset pinned apps"));
            _miResetApps.Click += OnResetAppsClick;

            bool startup = SafeIsStartupEnabled();
            _miStartup = new ToolStripMenuItem(L("Iniciar con Windows", "Start with Windows"));
            _miStartup.Checked = startup;
            _miStartup.Click += OnToggleStartupClick;

            _miExit = new ToolStripMenuItem(L("Salir", "Exit"));
            _miExit.Click += OnExitClick;

            RebuildMenuItems();

            _notifyIcon = new NotifyIcon();
            _notifyIcon.ContextMenuStrip = _menu;
            _notifyIcon.Text = ClampTooltip(L("AutoAudioSwitcher - Iniciando...", "AutoAudioSwitcher - Starting..."));
            _notifyIcon.MouseUp += OnNotifyIconMouseUp;
            _notifyIcon.DoubleClick += OnNotifyIconDoubleClick;
            ApplyTrayIcon(TrayIconKind.Unknown);
            _notifyIcon.Visible = true;

            _hotkeyWindow = new HotkeyWindow(OnHotkeyTriggered);
            ApplyHotkeyPreset(_config.HotkeyPreset, false);

            _pollThread = new Thread(PollLoop);
            _pollThread.IsBackground = true;
            _pollThread.Name = "AutoAudioSwitcher_PollThread";
            _pollThread.Start();
        }

        public void ShowSettingsWindow()
        {
            ShowSettingsWindow(null);
        }

        public void ShowSettingsWindow(string tabName)
        {
            if (_disposed)
            {
                return;
            }
            if (!_dispatcher.CheckAccess())
            {
                string capturedTab = tabName;
                _dispatcher.BeginInvoke(new Action(delegate
                {
                    ShowSettingsWindow(capturedTab);
                }));
                return;
            }

            AppConfig snapshot;
            lock (_cfgLock)
            {
                snapshot = CloneConfig(_config);
            }

            if (_mainWindow == null)
            {
                _mainWindow = new MainWindow(
                    snapshot,
                    _hidDetector,
                    OnConfigChangedFromUi,
                    OnResetAppsFromUi,
                    OnManualSwitchOutputFromUi,
                    OnManualSwitchMicFromUi,
                    OnLanguageChangedFromUi);
            }
            else
            {
                _mainWindow.ReloadFromConfig(snapshot);
            }

            if (!string.IsNullOrEmpty(tabName))
            {
                _mainWindow.SelectTab(tabName);
            }

            _mainWindow.UpdateLiveStatus(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !snapshot.AutoSwitchEnabled);

            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }
            if (_mainWindow.WindowState == System.Windows.WindowState.Minimized)
            {
                _mainWindow.WindowState = System.Windows.WindowState.Normal;
            }
            _mainWindow.Activate();
        }

        public void ForceReevaluate()
        {
            lock (_cfgLock)
            {
                _lastWinnerKey = null;
                _lastMicWinnerKey = null;
            }
            _wakeEvent.Set();
        }

        public void RefreshLanguage()
        {
            if (_disposed)
            {
                return;
            }
            if (!_dispatcher.CheckAccess())
            {
                _dispatcher.BeginInvoke(new Action(RefreshLanguage));
                return;
            }

            bool paused = !IsAutoSwitchEnabled();
            RebuildMenuItems();
            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, paused, null, false);
            _wakeEvent.Set();
        }

        private void ApplyHotkeyPreset(string preset, bool reportErrorToUi)
        {
            string normalized = string.IsNullOrEmpty(preset) ? "None" : preset.Trim();
            if (string.Equals(normalized, _activeHotkeyPreset, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string errMsg;
            bool ok = _hotkeyWindow.SetPreset(normalized, out errMsg);
            _activeHotkeyPreset = ok ? normalized : "None";
            if (!ok && reportErrorToUi && _mainWindow != null && !string.IsNullOrEmpty(errMsg))
            {
                _mainWindow.SetFooterMessage(errMsg, true);
            }
        }

        private void OnHotkeyTriggered()
        {
            if (_disposed)
            {
                return;
            }

            AppConfig snapshot;
            lock (_cfgLock)
            {
                snapshot = CloneConfig(_config);
            }

            if (HasLock(snapshot.LockedOutputDeviceId, snapshot.LockedOutputNameFallback))
            {
                string lockName = ShortenDeviceName(!string.IsNullOrEmpty(snapshot.LockedOutputNameFallback)
                    ? snapshot.LockedOutputNameFallback : snapshot.LockedOutputDeviceId);
                ShowBalloon(Loc.T("notify.title"), Loc.F("lock.output_banner", lockName));
                return;
            }

            List<PriorityDeviceRule> enabled = new List<PriorityDeviceRule>();
            if (snapshot.PriorityDevices != null)
            {
                for (int i = 0; i < snapshot.PriorityDevices.Count; i++)
                {
                    PriorityDeviceRule r = snapshot.PriorityDevices[i];
                    if (r != null && r.Enabled)
                    {
                        enabled.Add(r);
                    }
                    if (enabled.Count >= 2)
                    {
                        break;
                    }
                }
            }

            if (enabled.Count < 2)
            {
                return;
            }

            AudioDeviceInfo defOut = SafeGetDefaultConsole();
            PriorityDeviceRule target = enabled[0];
            if (defOut != null && MatchesDevice(defOut, enabled[0].DeviceId, enabled[0].NameFallback))
            {
                target = enabled[1];
            }

            string msg;
            bool ok = AudioEngine.SetDefaultEndpoint(target.DeviceId, target.NameFallback, snapshot.SwitchCommunications, out msg);
            if (ok)
            {
                lock (_cfgLock)
                {
                    _lastWinnerKey = BuildDeviceKey(target.DeviceId, target.NameFallback);
                }
                if (snapshot.AutoResetPinnedApps)
                {
                    try
                    {
                        string resetMsg;
                        AudioEngine.ClearAllPersistedAppEndpoints(out resetMsg);
                    }
                    catch
                    {
                        // Ignore
                    }
                }
                ShowOutputSwitchBalloon(snapshot, target, null);
            }

            _lastDefaultOut = SafeGetDefaultConsole();
            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !snapshot.AutoSwitchEnabled, msg, !ok);
        }

        private void OnLanguageChangedFromUi(string newLang)
        {
            string normalized = string.IsNullOrEmpty(newLang) ? "auto" : newLang;
            AppConfig toSave;
            lock (_cfgLock)
            {
                _config.Language = normalized;
                toSave = CloneConfig(_config);
            }
            Loc.SetLanguage(normalized);
            SafeSaveConfig(toSave);
            RefreshLanguage();
        }

        private void OnMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            RebuildMenuItems();
        }

        private void RebuildMenuItems()
        {
            AppConfig snapshot;
            lock (_cfgLock)
            {
                snapshot = CloneConfig(_config);
            }

            _menu.Items.Clear();

            _miOpenSettings.Text = L("Abrir configuraci\u00F3n...", "Open settings...");
            _miResetApps.Text = L("Restablecer apps fijadas", "Reset pinned apps");
            _miStartup.Text = L("Iniciar con Windows", "Start with Windows");
            _miExit.Text = L("Salir", "Exit");
            _miMicMenu.Text = L("Micr\u00F3fono", "Microphone");

            _menu.Items.Add(_miStatus);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miOpenSettings);
            _menu.Items.Add(_miAutoSwitch);

            bool hasOutLock = HasLock(snapshot.LockedOutputDeviceId, snapshot.LockedOutputNameFallback);
            bool hasMicLock = HasLock(snapshot.LockedMicDeviceId, snapshot.LockedMicNameFallback);
            if (hasOutLock)
            {
                string outLockName = ShortenDeviceName(!string.IsNullOrEmpty(snapshot.LockedOutputNameFallback)
                    ? snapshot.LockedOutputNameFallback : snapshot.LockedOutputDeviceId);
                ToolStripMenuItem miUnlockOut = new ToolStripMenuItem(
                    string.Format(L("Salida fija: {0} (Desbloquear)", "Locked output: {0} (Unlock)"), outLockName));
                miUnlockOut.Checked = true;
                miUnlockOut.Click += delegate { UnlockOutputFromTray(); };
                _menu.Items.Add(miUnlockOut);
            }
            if (hasMicLock)
            {
                string micLockName = ShortenDeviceName(!string.IsNullOrEmpty(snapshot.LockedMicNameFallback)
                    ? snapshot.LockedMicNameFallback : snapshot.LockedMicDeviceId);
                ToolStripMenuItem miUnlockMic = new ToolStripMenuItem(
                    string.Format(L("Micro fijo: {0} (Desbloquear)", "Locked mic: {0} (Unlock)"), micLockName));
                miUnlockMic.Checked = true;
                miUnlockMic.Click += delegate { UnlockMicFromTray(); };
                _menu.Items.Add(miUnlockMic);
            }

            _menu.Items.Add(new ToolStripSeparator());

            // Output priority quick-switch items
            List<PriorityDeviceRule> outRules = snapshot.PriorityDevices;
            if (outRules != null && outRules.Count > 0)
            {
                for (int i = 0; i < outRules.Count; i++)
                {
                    PriorityDeviceRule r = outRules[i];
                    if (r == null) continue;
                    string shortName = ShortenDeviceName(!string.IsNullOrEmpty(r.NameFallback) ? r.NameFallback : r.DeviceId);
                    ToolStripMenuItem mi = new ToolStripMenuItem(
                        string.Format(L("Salida #{0} {1}", "Output #{0} {1}"), i + 1, shortName));
                    mi.Tag = r;
                    if (!r.Enabled)
                    {
                        mi.Text += L(" (deshab.)", " (disabled)");
                    }
                    if (_lastDefaultOut != null && MatchesDevice(_lastDefaultOut, r.DeviceId, r.NameFallback))
                    {
                        mi.Checked = true;
                    }
                    mi.Click += OnForceOutputClick;
                    _menu.Items.Add(mi);
                }
                _menu.Items.Add(new ToolStripSeparator());
            }

            // Clean Microphone submenu
            _miMicMenu.DropDownItems.Clear();
            ToolStripMenuItem miAutoMic = new ToolStripMenuItem(
                snapshot.AutoSwitchMic
                    ? L("Auto micr\u00F3fono (ON)", "Auto microphone (ON)")
                    : L("Auto micr\u00F3fono (OFF)", "Auto microphone (OFF)"));
            miAutoMic.Checked = snapshot.AutoSwitchMic;
            miAutoMic.Click += OnToggleAutoMicClick;
            _miMicMenu.DropDownItems.Add(miAutoMic);

            List<PriorityDeviceRule> micRules = snapshot.MicPriorityDevices;
            if (micRules != null && micRules.Count > 0)
            {
                _miMicMenu.DropDownItems.Add(new ToolStripSeparator());
                for (int i = 0; i < micRules.Count; i++)
                {
                    PriorityDeviceRule mr = micRules[i];
                    if (mr == null) continue;
                    string shortName = ShortenDeviceName(!string.IsNullOrEmpty(mr.NameFallback) ? mr.NameFallback : mr.DeviceId);
                    ToolStripMenuItem mi = new ToolStripMenuItem(
                        string.Format(L("Cambiar a #{0} {1}", "Switch to #{0} {1}"), i + 1, shortName));
                    mi.Tag = mr;
                    if (!mr.Enabled)
                    {
                        mi.Text += L(" (deshab.)", " (disabled)");
                    }
                    if (_lastDefaultMic != null && MatchesDevice(_lastDefaultMic, mr.DeviceId, mr.NameFallback))
                    {
                        mi.Checked = true;
                    }
                    mi.Click += OnForceMicClick;
                    _miMicMenu.DropDownItems.Add(mi);
                }
            }
            _menu.Items.Add(_miMicMenu);
            _menu.Items.Add(new ToolStripSeparator());

            _miAutoSwitch.Checked = snapshot.AutoSwitchEnabled;
            _miAutoSwitch.Text = FormatAutoSwitchMenuText(snapshot.AutoSwitchEnabled);
            _miStartup.Checked = SafeIsStartupEnabled();

            _menu.Items.Add(_miResetApps);
            _menu.Items.Add(_miStartup);
            _menu.Items.Add(_miExit);
        }

        private void OnNotifyIconMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowTrayContextMenu();
            }
        }

        private void OnNotifyIconDoubleClick(object sender, EventArgs e)
        {
            ShowSettingsWindow();
        }

        private void ShowTrayContextMenu()
        {
            try
            {
                MethodInfo mi = typeof(NotifyIcon).GetMethod(
                    "ShowContextMenu",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (mi != null)
                {
                    mi.Invoke(_notifyIcon, null);
                }
            }
            catch
            {
                try
                {
                    _menu.Show(Cursor.Position);
                }
                catch
                {
                    // Ignore
                }
            }
        }

        private void OnOpenSettingsClick(object sender, EventArgs e)
        {
            ShowSettingsWindow();
        }

        private void OnToggleAutoSwitchClick(object sender, EventArgs e)
        {
            bool newEnabled;
            AppConfig toSave;
            lock (_cfgLock)
            {
                _config.AutoSwitchEnabled = !_config.AutoSwitchEnabled;
                newEnabled = _config.AutoSwitchEnabled;
                if (newEnabled)
                {
                    _lastWinnerKey = null;
                    _lastMicWinnerKey = null;
                }
                toSave = CloneConfig(_config);
            }

            SafeSaveConfig(toSave);
            _miAutoSwitch.Checked = newEnabled;
            _miAutoSwitch.Text = FormatAutoSwitchMenuText(newEnabled);

            if (_mainWindow != null && _mainWindow.IsVisible)
            {
                _mainWindow.ReloadFromConfig(toSave);
                _mainWindow.FlashSaved();
            }

            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !newEnabled, null, false);
            _wakeEvent.Set();
        }

        private void OnToggleAutoMicClick(object sender, EventArgs e)
        {
            bool newEnabled;
            AppConfig toSave;
            lock (_cfgLock)
            {
                _config.AutoSwitchMic = !_config.AutoSwitchMic;
                newEnabled = _config.AutoSwitchMic;
                if (newEnabled)
                {
                    _lastMicWinnerKey = null;
                }
                toSave = CloneConfig(_config);
            }

            SafeSaveConfig(toSave);
            if (_mainWindow != null && _mainWindow.IsVisible)
            {
                _mainWindow.ReloadFromConfig(toSave);
                _mainWindow.FlashSaved();
            }
            _wakeEvent.Set();
        }

        private void UnlockOutputFromTray()
        {
            AppConfig toSave;
            lock (_cfgLock)
            {
                _config.LockedOutputDeviceId = "";
                _config.LockedOutputNameFallback = "";
                _lastWinnerKey = null;
                toSave = CloneConfig(_config);
            }
            SafeSaveConfig(toSave);
            if (_mainWindow != null && _mainWindow.IsVisible)
            {
                _mainWindow.ReloadFromConfig(toSave);
                _mainWindow.FlashSaved();
            }
            _wakeEvent.Set();
        }

        private void UnlockMicFromTray()
        {
            AppConfig toSave;
            lock (_cfgLock)
            {
                _config.LockedMicDeviceId = "";
                _config.LockedMicNameFallback = "";
                _lastMicWinnerKey = null;
                toSave = CloneConfig(_config);
            }
            SafeSaveConfig(toSave);
            if (_mainWindow != null && _mainWindow.IsVisible)
            {
                _mainWindow.ReloadFromConfig(toSave);
                _mainWindow.FlashSaved();
            }
            _wakeEvent.Set();
        }

        private void OnForceOutputClick(object sender, EventArgs e)
        {
            ToolStripMenuItem mi = sender as ToolStripMenuItem;
            PriorityDeviceRule rule = mi != null ? (mi.Tag as PriorityDeviceRule) : null;
            if (rule == null) return;
            OnManualSwitchOutputFromUi(rule.DeviceId, rule.NameFallback, _config.SwitchCommunications);
        }

        private void OnForceMicClick(object sender, EventArgs e)
        {
            ToolStripMenuItem mi = sender as ToolStripMenuItem;
            PriorityDeviceRule rule = mi != null ? (mi.Tag as PriorityDeviceRule) : null;
            if (rule == null) return;
            OnManualSwitchMicFromUi(rule.DeviceId, rule.NameFallback, _config.SwitchCommunications);
        }

        private void OnResetAppsClick(object sender, EventArgs e)
        {
            ResetPinnedAppsAndReport();
        }

        private void OnToggleStartupClick(object sender, EventArgs e)
        {
            bool target = !_miStartup.Checked;
            try
            {
                ConfigStore.SetStartupEnabled(target);
                _miStartup.Checked = target;
                if (_mainWindow != null && _mainWindow.IsVisible)
                {
                    AppConfig snapshot;
                    lock (_cfgLock)
                    {
                        snapshot = CloneConfig(_config);
                    }
                    _mainWindow.ReloadFromConfig(snapshot);
                    _mainWindow.FlashSaved();
                }
            }
            catch (Exception ex)
            {
                if (_mainWindow != null)
                {
                    _mainWindow.SetFooterMessage(L("No se pudo actualizar inicio: ", "Failed to update startup: ") + ex.Message, true);
                }
            }
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            Dispose();
            if (_wpfApp != null && !_dispatcher.HasShutdownStarted)
            {
                _wpfApp.Shutdown();
            }
        }

        private void OnConfigChangedFromUi(AppConfig updatedCfg, bool startupEnabled)
        {
            AppConfig toSave = CloneConfig(updatedCfg);
            toSave.HasCompletedSetup = true;

            bool prevAuto;
            bool prevAutoMic;
            bool outChanged;
            bool micChanged;
            lock (_cfgLock)
            {
                prevAuto = _config.AutoSwitchEnabled;
                prevAutoMic = _config.AutoSwitchMic;
                outChanged = !string.Equals(BuildOutputSignature(_config), BuildOutputSignature(toSave), StringComparison.OrdinalIgnoreCase);
                micChanged = !string.Equals(BuildMicSignature(_config), BuildMicSignature(toSave), StringComparison.OrdinalIgnoreCase);
                _config = CloneConfig(toSave);
                if ((!prevAuto && toSave.AutoSwitchEnabled) || outChanged)
                {
                    _lastWinnerKey = null;
                }
                if ((!prevAutoMic && toSave.AutoSwitchMic) || (!prevAuto && toSave.AutoSwitchEnabled) || micChanged)
                {
                    _lastMicWinnerKey = null;
                }
            }

            Loc.SetLanguage(toSave.Language);
            SafeSaveConfig(toSave);
            try
            {
                if (SafeIsStartupEnabled() != startupEnabled)
                {
                    ConfigStore.SetStartupEnabled(startupEnabled);
                }
            }
            catch
            {
                // Ignore registry error
            }

            ApplyHotkeyPreset(toSave.HotkeyPreset, true);
            _wakeEvent.Set();
            RebuildMenuItems();
            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !toSave.AutoSwitchEnabled, null, false);
        }

        private void OnManualSwitchOutputFromUi(string deviceId, string nameFallback, bool switchComm)
        {
            string msg;
            bool ok = AudioEngine.SetDefaultEndpoint(deviceId, nameFallback, switchComm, out msg);
            if (ok)
            {
                lock (_cfgLock)
                {
                    _lastWinnerKey = BuildDeviceKey(deviceId, nameFallback);
                }
            }
            _lastDefaultOut = SafeGetDefaultConsole();
            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !IsAutoSwitchEnabled(), msg, !ok);
        }

        private void OnManualSwitchMicFromUi(string deviceId, string nameFallback, bool switchComm)
        {
            string msg;
            bool ok = AudioEngine.SetDefaultCaptureEndpoint(deviceId, nameFallback, switchComm, out msg);
            if (ok)
            {
                lock (_cfgLock)
                {
                    _lastMicWinnerKey = BuildDeviceKey(deviceId, nameFallback);
                }
            }
            _lastDefaultMic = SafeGetDefaultCapture();
            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !IsAutoSwitchEnabled(), msg, !ok);
        }

        private void OnResetAppsFromUi()
        {
            ResetPinnedAppsAndReport();
        }

        private void ResetPinnedAppsAndReport()
        {
            string msg;
            bool ok = false;
            try
            {
                ok = AudioEngine.ClearAllPersistedAppEndpoints(out msg);
            }
            catch (Exception ex)
            {
                msg = L("Error al restablecer apps: ", "Failed to reset apps: ") + ex.Message;
            }

            UpdateVisuals(_lastEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !IsAutoSwitchEnabled(), msg, !ok);
        }

        private void ShowOutputSwitchBalloon(AppConfig cfg, PriorityDeviceRule winner, DetectionStatus status)
        {
            if (cfg == null || !cfg.ShowSwitchNotifications || winner == null || _disposed) return;
            string shortName = ShortenDeviceName(!string.IsNullOrEmpty(winner.NameFallback) ? winner.NameFallback : winner.DeviceId);
            string body = (status != null && status.BatteryPercent.HasValue)
                ? Loc.F("notify.switched_battery", shortName, status.BatteryPercent.Value)
                : Loc.F("notify.switched", shortName);
            ShowBalloon(Loc.T("notify.title"), body);
        }

        private void ShowMicSwitchBalloon(AppConfig cfg, PriorityDeviceRule winner, DetectionStatus status)
        {
            if (cfg == null || !cfg.ShowSwitchNotifications || winner == null || _disposed) return;
            string shortName = ShortenDeviceName(!string.IsNullOrEmpty(winner.NameFallback) ? winner.NameFallback : winner.DeviceId);
            string body = (status != null && status.BatteryPercent.HasValue)
                ? Loc.F("notify.mic_switched_battery", shortName, status.BatteryPercent.Value)
                : Loc.F("notify.mic_switched", shortName);
            ShowBalloon(Loc.T("notify.title"), body);
        }

        private void ShowBalloon(string title, string body)
        {
            if (_dispatcher.CheckAccess())
            {
                try
                {
                    _notifyIcon.ShowBalloonTip(2500, title, body, ToolTipIcon.Info);
                }
                catch
                {
                    // Ignore
                }
            }
            else
            {
                _dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!_disposed)
                    {
                        try
                        {
                            _notifyIcon.ShowBalloonTip(2500, title, body, ToolTipIcon.Info);
                        }
                        catch
                        {
                            // Ignore
                        }
                    }
                }));
            }
        }

        private void PollLoop()
        {
            while (!_stopRequested)
            {
                AppConfig cfg;
                lock (_cfgLock)
                {
                    cfg = CloneConfig(_config);
                }

                // Single shared HID scan/query cache per poll tick!
                try
                {
                    _hidDetector.BeginPollCycle();
                }
                catch
                {
                    // Ignore
                }

                AudioDeviceInfo defOut = SafeGetDefaultConsole();
                AudioDeviceInfo defMic = SafeGetDefaultCapture();
                string curRenderId = defOut != null ? (defOut.Id ?? "") : "";
                string curCaptureId = defMic != null ? (defMic.Id ?? "") : "";

                EvaluationResult outEval = null;
                try
                {
                    outEval = _hidDetector.EvaluatePriority(cfg, curRenderId);
                }
                catch (Exception ex)
                {
                    outEval = new EvaluationResult();
                    outEval.Reason = "Error: " + ex.Message;
                    outEval.WinnerStatus = new DetectionStatus { State = HeadsetConnectionState.Unknown, MethodUsed = "Error", Detail = ex.Message };
                }

                EvaluationResult micEval = null;
                try
                {
                    micEval = _hidDetector.EvaluateMicPriority(cfg, curCaptureId);
                }
                catch (Exception ex)
                {
                    micEval = new EvaluationResult();
                    micEval.Reason = "Error: " + ex.Message;
                    micEval.WinnerStatus = new DetectionStatus { State = HeadsetConnectionState.Unknown, MethodUsed = "Error", Detail = ex.Message };
                }

                string actionMessage = null;
                bool actionError = false;

                // Output auto-switch (strict lock: re-enforce if endpoint active; NEVER fall back to any other device)
                bool outLocked = HasLock(cfg.LockedOutputDeviceId, cfg.LockedOutputNameFallback);
                if (outLocked && outEval != null && outEval.Winner != null)
                {
                    bool? lockEpActive = AudioEngine.IsEndpointActive(outEval.Winner.DeviceId, outEval.Winner.NameFallback);
                    bool matchesLock = MatchesDevice(defOut, outEval.Winner.DeviceId, outEval.Winner.NameFallback);
                    if (!matchesLock && lockEpActive.HasValue && lockEpActive.Value &&
                        (!string.IsNullOrEmpty(outEval.Winner.DeviceId) || !string.IsNullOrEmpty(outEval.Winner.NameFallback)))
                    {
                        string lockMsg;
                        if (AudioEngine.SetDefaultEndpoint(outEval.Winner.DeviceId, outEval.Winner.NameFallback, cfg.SwitchCommunications, out lockMsg))
                        {
                            lock (_cfgLock) { _lastWinnerKey = BuildDeviceKey(outEval.Winner.DeviceId, outEval.Winner.NameFallback); }
                            defOut = SafeGetDefaultConsole();
                            actionMessage = lockMsg;
                            actionError = false;
                        }
                    }
                }
                else if (cfg.AutoSwitchEnabled && outEval != null && outEval.Winner != null)
                {
                    string winnerKey = BuildDeviceKey(outEval.Winner.DeviceId, outEval.Winner.NameFallback);
                    string lastWinnerKey;
                    lock (_cfgLock)
                    {
                        lastWinnerKey = _lastWinnerKey;
                    }

                    if (!string.Equals(winnerKey, lastWinnerKey, StringComparison.OrdinalIgnoreCase))
                    {
                        bool alreadyDefault = defOut != null && MatchesDevice(defOut, outEval.Winner.DeviceId, outEval.Winner.NameFallback);
                        if (alreadyDefault)
                        {
                            lock (_cfgLock)
                            {
                                _lastWinnerKey = winnerKey;
                            }
                        }
                        else if (!string.IsNullOrEmpty(outEval.Winner.DeviceId) || !string.IsNullOrEmpty(outEval.Winner.NameFallback))
                        {
                            string switchMsg;
                            bool switched = false;
                            try
                            {
                                switched = AudioEngine.SetDefaultEndpoint(
                                    outEval.Winner.DeviceId,
                                    outEval.Winner.NameFallback,
                                    cfg.SwitchCommunications,
                                    out switchMsg);
                            }
                            catch (Exception ex)
                            {
                                switchMsg = L("Error al cambiar salida: ", "Failed to switch output: ") + ex.Message;
                            }

                            if (switched)
                            {
                                lock (_cfgLock)
                                {
                                    _lastWinnerKey = winnerKey;
                                }
                                defOut = SafeGetDefaultConsole();
                                actionMessage = switchMsg;
                                actionError = false;
                                ShowOutputSwitchBalloon(cfg, outEval.Winner, outEval.WinnerStatus);

                                if (cfg.AutoResetPinnedApps)
                                {
                                    try
                                    {
                                        string resetMsg;
                                        bool resetOk = AudioEngine.ClearAllPersistedAppEndpoints(out resetMsg);
                                        if (!resetOk && !string.IsNullOrEmpty(resetMsg))
                                        {
                                            actionMessage = switchMsg + " | " + resetMsg;
                                        }
                                    }
                                    catch
                                    {
                                        // Keep switch success intact
                                    }
                                }
                            }
                            else
                            {
                                actionMessage = switchMsg;
                                actionError = true;
                            }
                        }
                    }
                }

                // Microphone auto-switch (strict lock: re-enforce if capture endpoint active; NEVER fall back to any other mic)
                bool micLocked = HasLock(cfg.LockedMicDeviceId, cfg.LockedMicNameFallback);
                if (micLocked && micEval != null && micEval.Winner != null)
                {
                    bool? lockMicEpActive = AudioEngine.IsCaptureEndpointActive(micEval.Winner.DeviceId, micEval.Winner.NameFallback);
                    bool matchesMicLock = MatchesDevice(defMic, micEval.Winner.DeviceId, micEval.Winner.NameFallback);
                    if (!matchesMicLock && lockMicEpActive.HasValue && lockMicEpActive.Value &&
                        (!string.IsNullOrEmpty(micEval.Winner.DeviceId) || !string.IsNullOrEmpty(micEval.Winner.NameFallback)))
                    {
                        string micLockMsg;
                        if (AudioEngine.SetDefaultCaptureEndpoint(micEval.Winner.DeviceId, micEval.Winner.NameFallback, cfg.SwitchCommunications, out micLockMsg))
                        {
                            lock (_cfgLock) { _lastMicWinnerKey = BuildDeviceKey(micEval.Winner.DeviceId, micEval.Winner.NameFallback); }
                            defMic = SafeGetDefaultCapture();
                            if (string.IsNullOrEmpty(actionMessage)) actionMessage = micLockMsg;
                        }
                    }
                }
                else if (cfg.AutoSwitchEnabled && cfg.AutoSwitchMic && micEval != null && micEval.Winner != null)
                {
                    string micWinnerKey = BuildDeviceKey(micEval.Winner.DeviceId, micEval.Winner.NameFallback);
                    string lastMicWinnerKey;
                    lock (_cfgLock)
                    {
                        lastMicWinnerKey = _lastMicWinnerKey;
                    }

                    if (!string.Equals(micWinnerKey, lastMicWinnerKey, StringComparison.OrdinalIgnoreCase))
                    {
                        bool alreadyMicDefault = defMic != null && MatchesDevice(defMic, micEval.Winner.DeviceId, micEval.Winner.NameFallback);
                        if (alreadyMicDefault)
                        {
                            lock (_cfgLock)
                            {
                                _lastMicWinnerKey = micWinnerKey;
                            }
                        }
                        else if (!string.IsNullOrEmpty(micEval.Winner.DeviceId) || !string.IsNullOrEmpty(micEval.Winner.NameFallback))
                        {
                            string micMsg;
                            bool switchedMic = false;
                            try
                            {
                                switchedMic = AudioEngine.SetDefaultCaptureEndpoint(
                                    micEval.Winner.DeviceId,
                                    micEval.Winner.NameFallback,
                                    cfg.SwitchCommunications,
                                    out micMsg);
                            }
                            catch (Exception ex)
                            {
                                micMsg = L("Error al cambiar micr\u00F3fono: ", "Failed to switch microphone: ") + ex.Message;
                            }

                            if (switchedMic)
                            {
                                lock (_cfgLock)
                                {
                                    _lastMicWinnerKey = micWinnerKey;
                                }
                                defMic = SafeGetDefaultCapture();
                                if (string.IsNullOrEmpty(actionMessage))
                                {
                                    actionMessage = micMsg;
                                }
                                ShowMicSwitchBalloon(cfg, micEval.Winner, micEval.WinnerStatus);
                            }
                            else if (string.IsNullOrEmpty(actionMessage))
                            {
                                actionMessage = micMsg;
                                actionError = true;
                            }
                        }
                    }
                }

                _lastEval = outEval;
                _lastMicEval = micEval;
                _lastDefaultOut = defOut;
                _lastDefaultMic = defMic;

                if (!_stopRequested && !_disposed && !_dispatcher.HasShutdownStarted)
                {
                    EvaluationResult capOutEval = outEval;
                    EvaluationResult capMicEval = micEval;
                    AudioDeviceInfo capDefOut = defOut;
                    AudioDeviceInfo capDefMic = defMic;
                    bool capPaused = !cfg.AutoSwitchEnabled;
                    string capMsg = actionMessage;
                    bool capErr = actionError;

                    _dispatcher.BeginInvoke(new Action(delegate
                    {
                        UpdateVisuals(capOutEval, capDefOut, capMicEval, capDefMic, capPaused, capMsg, capErr);
                    }));
                }

                int waitMs = cfg.PollIntervalMs;
                if (waitMs < 500) waitMs = 500;
                else if (waitMs > 10000) waitMs = 10000;

                _wakeEvent.Reset();
                if (!_stopRequested)
                {
                    _wakeEvent.WaitOne(waitMs);
                }
            }
        }

        private void UpdateVisuals(
            EvaluationResult eval,
            AudioDeviceInfo defaultOut,
            EvaluationResult micEval,
            AudioDeviceInfo defaultMic,
            bool paused,
            string footerMsg,
            bool footerIsError)
        {
            if (_disposed)
            {
                return;
            }

            TrayIconKind kind = TrayIconKind.Unknown;
            string statusText = L("Estado: Desconocido", "Status: Unknown");
            string tooltip = L("AutoAudioSwitcher - Buscando dispositivo", "AutoAudioSwitcher - Detecting device");

            PriorityDeviceRule winner = eval != null ? eval.Winner : null;
            DetectionStatus wStatus = eval != null ? eval.WinnerStatus : null;

            if (paused)
            {
                kind = TrayIconKind.Paused;
                statusText = L("Estado: Pausado", "Status: Paused");
                tooltip = L("AutoAudioSwitcher - Pausado", "AutoAudioSwitcher - Paused");
            }
            else if (winner != null)
            {
                int rank = FindPriorityRank(eval, winner);
                int totalEnabled = CountEnabledRules(eval);
                bool isWirelessOrPrimary = (rank == 1) ||
                    (winner.DetectionMode == DetectionMode.HidDongle) ||
                    (wStatus != null && wStatus.MethodUsed != null && wStatus.MethodUsed.IndexOf("HID", StringComparison.OrdinalIgnoreCase) >= 0);
                bool isLastFallback = (totalEnabled > 1 && rank == totalEnabled && !isWirelessOrPrimary);

                if (wStatus != null && wStatus.State == HeadsetConnectionState.Disconnected)
                {
                    kind = TrayIconKind.Paused;
                }
                else
                {
                    kind = isLastFallback ? TrayIconKind.Fallback : (isWirelessOrPrimary ? TrayIconKind.PrimaryOn : TrayIconKind.Fallback);
                }

                string shortName = ShortenDeviceName(!string.IsNullOrEmpty(winner.NameFallback) ? winner.NameFallback : winner.DeviceId);
                string batSuffix = (wStatus != null && wStatus.BatteryPercent.HasValue)
                    ? string.Format(" ({0}%)", wStatus.BatteryPercent.Value)
                    : "";

                if (rank > 0)
                {
                    statusText = string.Format("#{0} {1}{2}", rank, shortName, batSuffix);
                    tooltip = string.Format("AAS #{0}: {1}{2}", rank, shortName, batSuffix);
                }
                else
                {
                    statusText = string.Format("{0}{1}", shortName, batSuffix);
                    tooltip = string.Format("AutoAudioSwitcher: {0}{1}", shortName, batSuffix);
                }
            }
            else if (eval != null && !string.IsNullOrEmpty(eval.Reason) && eval.Reason.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                kind = TrayIconKind.Unknown;
                statusText = L("Estado: Error", "Status: Error");
                tooltip = L("AutoAudioSwitcher - Error de detecci\u00F3n", "AutoAudioSwitcher - Detection error");
            }

            if (defaultOut != null && !string.IsNullOrEmpty(defaultOut.FriendlyName) && tooltip.Length < 40 && winner == null && !paused)
            {
                tooltip = ClampTooltip(tooltip + " - " + ShortenDeviceName(defaultOut.FriendlyName));
            }
            else
            {
                tooltip = ClampTooltip(tooltip);
            }

            ApplyTrayIcon(kind);
            _notifyIcon.Text = tooltip;
            _miStatus.Text = statusText;
            _miAutoSwitch.Checked = !paused;
            _miAutoSwitch.Text = FormatAutoSwitchMenuText(!paused);
            _miStartup.Checked = SafeIsStartupEnabled();

            if (_mainWindow != null)
            {
                _mainWindow.UpdateLiveStatus(eval, defaultOut, micEval, defaultMic, paused);
                if (!string.IsNullOrEmpty(footerMsg))
                {
                    _mainWindow.SetFooterMessage(footerMsg, footerIsError);
                }
            }
        }

        private static int FindPriorityRank(EvaluationResult eval, PriorityDeviceRule winner)
        {
            if (eval == null || eval.Devices == null || winner == null) return 0;
            for (int i = 0; i < eval.Devices.Count; i++)
            {
                DeviceLiveState ds = eval.Devices[i];
                if (ds != null && ds.Rule != null &&
                    (object.ReferenceEquals(ds.Rule, winner) ||
                     string.Equals(BuildDeviceKey(ds.Rule.DeviceId, ds.Rule.NameFallback),
                         BuildDeviceKey(winner.DeviceId, winner.NameFallback), StringComparison.OrdinalIgnoreCase)))
                {
                    return i + 1;
                }
            }
            return 0;
        }

        private static int CountEnabledRules(EvaluationResult eval)
        {
            if (eval == null || eval.Devices == null) return 0;
            int count = 0;
            for (int i = 0; i < eval.Devices.Count; i++)
            {
                DeviceLiveState ds = eval.Devices[i];
                if (ds != null && ds.Rule != null && ds.Rule.Enabled) count++;
            }
            return count;
        }

        private void ApplyTrayIcon(TrayIconKind kind)
        {
            if (_currentIconKind == kind && _currentIcon != null) return;

            Color fillColor;
            Color ringColor;
            if (kind == TrayIconKind.PrimaryOn)
            {
                fillColor = Color.FromArgb(255, 34, 197, 94);
                ringColor = Color.FromArgb(255, 21, 128, 61);
            }
            else if (kind == TrayIconKind.Fallback)
            {
                fillColor = Color.FromArgb(255, 59, 130, 246);
                ringColor = Color.FromArgb(255, 29, 78, 216);
            }
            else
            {
                fillColor = Color.FromArgb(255, 148, 163, 184);
                ringColor = Color.FromArgb(255, 71, 85, 105);
            }

            Icon oldIcon = _currentIcon;
            IntPtr oldHIcon = _currentHIcon;

            using (Bitmap bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using (SolidBrush ringBrush = new SolidBrush(ringColor)) g.FillEllipse(ringBrush, 2, 2, 28, 28);
                    using (SolidBrush coreBrush = new SolidBrush(fillColor)) g.FillEllipse(coreBrush, 4, 4, 24, 24);
                    using (Pen hiPen = new Pen(Color.FromArgb(140, 255, 255, 255), 1.8f)) g.DrawArc(hiPen, 6, 6, 20, 20, 200, 140);
                    using (SolidBrush dotBrush = new SolidBrush(Color.FromArgb(245, 255, 255, 255))) g.FillEllipse(dotBrush, 12.5f, 12.5f, 7f, 7f);
                }

                IntPtr hIcon = bmp.GetHicon();
                _currentIcon = Icon.FromHandle(hIcon);
                _currentHIcon = hIcon;
                _currentIconKind = kind;
                _notifyIcon.Icon = _currentIcon;
            }

            if (oldIcon != null) oldIcon.Dispose();
            if (oldHIcon != IntPtr.Zero) DestroyIcon(oldHIcon);
        }

        private bool IsAutoSwitchEnabled()
        {
            lock (_cfgLock)
            {
                return _config.AutoSwitchEnabled;
            }
        }

        private static string FormatAutoSwitchMenuText(bool enabled)
        {
            return enabled
                ? L("Cambio autom\u00E1tico (ON)", "Auto-switch (ON)")
                : L("Cambio autom\u00E1tico (OFF)", "Auto-switch (OFF)");
        }

        private static string ShortenDeviceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return L("(Sin nombre)", "(Unnamed)");
            string s = name.Trim();
            int openParen = s.IndexOf('(');
            int closeParen = s.LastIndexOf(')');
            if (openParen > 0 && closeParen > openParen + 2)
            {
                string inner = s.Substring(openParen + 1, closeParen - openParen - 1).Trim();
                if (inner.Length >= 4 && inner.Length <= 28) s = inner;
            }
            return s.Length > 28 ? (s.Substring(0, 25) + "...") : s;
        }

        private static bool HasLock(string id, string name)
        {
            return !string.IsNullOrEmpty(id) || !string.IsNullOrEmpty(name);
        }

        private static string BuildOutputSignature(AppConfig cfg)
        {
            return "LOCK:" + (cfg.LockedOutputDeviceId ?? "") + "|" + (cfg.LockedOutputNameFallback ?? "") + "|" +
                   BuildListSignature(cfg.PriorityDevices, cfg.ConditionalRules);
        }

        private static string BuildMicSignature(AppConfig cfg)
        {
            return "LOCK:" + (cfg.LockedMicDeviceId ?? "") + "|" + (cfg.LockedMicNameFallback ?? "") + "|" +
                   BuildListSignature(cfg.MicPriorityDevices, cfg.MicConditionalRules);
        }

        private static string BuildListSignature(List<PriorityDeviceRule> devs, List<ConditionalRule> rules)
        {
            StringBuilder sb = new StringBuilder();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                {
                    PriorityDeviceRule r = devs[i];
                    if (r == null) continue;
                    sb.Append("P:").Append(r.DeviceId ?? "").Append('|').Append(r.NameFallback ?? "").Append('|')
                      .Append((int)r.DetectionMode).Append('|').Append(r.HidProfileId ?? "").Append('|')
                      .Append(r.Enabled ? '1' : '0').Append(';');
                }
            }
            if (rules != null)
            {
                for (int i = 0; i < rules.Count; i++)
                {
                    ConditionalRule c = rules[i];
                    if (c == null) continue;
                    sb.Append("C:").Append(c.TargetDeviceId ?? "").Append('|').Append((int)c.Condition).Append('|')
                      .Append(c.ReferenceDeviceId ?? "").Append('|').Append(c.Enabled ? '1' : '0').Append(';');
                }
            }
            return sb.ToString();
        }

        private static string BuildDeviceKey(string deviceId, string nameFallback)
        {
            if (!string.IsNullOrEmpty(deviceId)) return "ID:" + deviceId.Trim();
            return "NAME:" + (nameFallback ?? "").Trim();
        }

        private static bool MatchesDevice(AudioDeviceInfo dev, string id, string nameFallback)
        {
            if (dev == null) return false;
            if (!string.IsNullOrEmpty(id) && string.Equals(dev.Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(nameFallback) && !string.IsNullOrEmpty(dev.FriendlyName) &&
                dev.FriendlyName.IndexOf(nameFallback, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string ClampTooltip(string text)
        {
            if (string.IsNullOrEmpty(text)) return "AutoAudioSwitcher";
            return text.Length <= 63 ? text : (text.Substring(0, 60) + "...");
        }

        private static AudioDeviceInfo SafeGetDefaultConsole()
        {
            try { return AudioEngine.GetDefaultEndpoint(0); } catch { return null; }
        }

        private static AudioDeviceInfo SafeGetDefaultCapture()
        {
            try { return AudioEngine.GetDefaultCaptureEndpoint(0); } catch { return null; }
        }

        private static bool SafeIsStartupEnabled()
        {
            try { return ConfigStore.IsStartupEnabled(); } catch { return false; }
        }

        private static void SafeSaveConfig(AppConfig cfg)
        {
            try { ConfigStore.Save(cfg); } catch { }
        }

        private static List<PriorityDeviceRule> CloneRuleList(List<PriorityDeviceRule> src)
        {
            List<PriorityDeviceRule> list = new List<PriorityDeviceRule>();
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                PriorityDeviceRule r = src[i];
                if (r == null) continue;
                list.Add(new PriorityDeviceRule
                {
                    DeviceId = r.DeviceId ?? "",
                    NameFallback = r.NameFallback ?? "",
                    DetectionMode = r.DetectionMode,
                    HidProfileId = r.HidProfileId ?? "",
                    Enabled = r.Enabled
                });
            }
            return list;
        }

        private static List<ConditionalRule> CloneCondList(List<ConditionalRule> src)
        {
            List<ConditionalRule> list = new List<ConditionalRule>();
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                ConditionalRule cr = src[i];
                if (cr == null) continue;
                list.Add(new ConditionalRule
                {
                    TargetDeviceId = cr.TargetDeviceId ?? "",
                    TargetNameFallback = cr.TargetNameFallback ?? "",
                    Condition = cr.Condition,
                    ReferenceDeviceId = cr.ReferenceDeviceId ?? "",
                    ReferenceNameFallback = cr.ReferenceNameFallback ?? "",
                    Enabled = cr.Enabled
                });
            }
            return list;
        }

        private static AppConfig CloneConfig(AppConfig src)
        {
            AppConfig copy = new AppConfig();
            if (src == null) return copy;

            copy.HeadsetDeviceId = src.HeadsetDeviceId ?? "";
            copy.HeadsetNameFallback = src.HeadsetNameFallback ?? "";
            copy.SpeakersDeviceId = src.SpeakersDeviceId ?? "";
            copy.SpeakersNameFallback = src.SpeakersNameFallback ?? "";
            copy.DetectionMode = src.DetectionMode;
            copy.HidProfileId = src.HidProfileId ?? "";
            copy.SwitchCommunications = src.SwitchCommunications;
            copy.AutoResetPinnedApps = src.AutoResetPinnedApps;
            copy.PollIntervalMs = src.PollIntervalMs > 0 ? src.PollIntervalMs : 1500;
            copy.AutoSwitchEnabled = src.AutoSwitchEnabled;
            copy.HasCompletedSetup = src.HasCompletedSetup;
            copy.Language = string.IsNullOrEmpty(src.Language) ? "auto" : src.Language;
            copy.AutoSwitchMic = src.AutoSwitchMic;
            copy.PrimaryMicDeviceId = src.PrimaryMicDeviceId ?? "";
            copy.PrimaryMicNameFallback = src.PrimaryMicNameFallback ?? "";
            copy.FallbackMicDeviceId = src.FallbackMicDeviceId ?? "";
            copy.FallbackMicNameFallback = src.FallbackMicNameFallback ?? "";
            copy.HotkeyPreset = string.IsNullOrEmpty(src.HotkeyPreset) ? "Ctrl+Alt+A" : src.HotkeyPreset;
            copy.ShowSwitchNotifications = src.ShowSwitchNotifications;
            copy.LockedOutputDeviceId = src.LockedOutputDeviceId ?? "";
            copy.LockedOutputNameFallback = src.LockedOutputNameFallback ?? "";
            copy.LockedMicDeviceId = src.LockedMicDeviceId ?? "";
            copy.LockedMicNameFallback = src.LockedMicNameFallback ?? "";
            copy.PriorityDevices = CloneRuleList(src.PriorityDevices);
            copy.ConditionalRules = CloneCondList(src.ConditionalRules);
            copy.MicPriorityDevices = CloneRuleList(src.MicPriorityDevices);
            copy.MicConditionalRules = CloneCondList(src.MicConditionalRules);
            return copy;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;
            _wakeEvent.Set();

            try { if (_pollThread != null && _pollThread.IsAlive) _pollThread.Join(1200); } catch { }
            if (_hotkeyWindow != null) { try { _hotkeyWindow.Dispose(); } catch { } }
            try { if (_notifyIcon != null) { _notifyIcon.Visible = false; _notifyIcon.Dispose(); } } catch { }
            if (_currentIcon != null) { _currentIcon.Dispose(); _currentIcon = null; }
            if (_currentHIcon != IntPtr.Zero) { DestroyIcon(_currentHIcon); _currentHIcon = IntPtr.Zero; }
            if (_menu != null) _menu.Dispose();
            if (_mainWindow != null) { try { _mainWindow.ForceClose(); } catch { } _mainWindow = null; }
            if (_hidDetector != null) { try { _hidDetector.Dispose(); } catch { } }
            _wakeEvent.Dispose();
        }
    }
}
