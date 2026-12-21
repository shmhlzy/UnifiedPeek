using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("UnifiedPeek")]
[assembly: AssemblyProduct("UnifiedPeek")]
[assembly: AssemblyDescription("键盘、妙控板与手写笔文件预览")]
[assembly: AssemblyVersion("0.6.0.0")]
[assembly: AssemblyFileVersion("0.6.0.0")]
[assembly: AssemblyInformationalVersion("0.6.0")]

namespace TrackpadForceClick
{
    internal static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        internal const string ProductName = "UnifiedPeek · 文件预览";
        private const string TrayMutexName = @"Local\UnifiedPeek.Tray.v1";
        internal static readonly uint Reveal = RegisterWindowMessage("UnifiedPeek.ShowSettings.V1");
        internal static readonly uint RevealLegacy = RegisterWindowMessage("TrackpadPeek.ShowSettings.V1");

        [STAThread]
        private static void Main(string[] args)
        {
            ElevationGuard.RememberImage();
            if (!ElevationGuard.CheckLaunch(ref args)) { Environment.ExitCode = 3; return; }
            // No elevated path may reach recovery, the tray, a preview worker or
            // a file parser, including launches inherited from an elevated parent.
            if (!AllowsPreview(LoginStartup.IsAdministrator,SurfacePenPeek.PreviewToolPolicy.CanLaunchThirdParty,WarmPeek.DesktopIntegrity()))
            {
                if (LoginStartup.IsAdministrator && DispatchMaintenance(args)) return;
                if (args.Length==0)
                    MessageBox.Show("文件预览只允许普通权限运行。请从普通资源管理器打开，并取消程序属性中的“以管理员身份运行”。妙控板可在设置里单独授权。",
                        ProductName,MessageBoxButtons.OK,MessageBoxIcon.Information);
                Environment.ExitCode=5;
                return;
            }
            if (args.Length>0 && (args[0]=="--scheduled-manual" || args[0]=="--elevated-launch" ||
                args[0]=="--preview-desktop" || args[0]==PadWire.Switch)) { Environment.ExitCode=5; return; }
            string recovery = null;
            if (args.Length == 0 || args[0] == "--tray" || args[0] == "--cleanup" ||
                args[0] == UpdateRunner.FinishArg || args[0] == UpdateRunner.WindowArg)
            {
                try { recovery = UpdatePackage.Recover(PortableData.Root); }
                catch (Exception ex)
                {
                    if (args.Length == 0 || args[0] != "--tray")
                        MessageBox.Show("更新仍在进行或未能恢复。请等待更新结束后重试，仍失败时请保留备份并完整解压到新文件夹。\n" +
                            PortableData.Root + "\n" + ex.Message, ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Environment.ExitCode = 3;
                    return;
                }
            }
            if (UpdateRunner.Handle(args)) return;
            if (MetafilePreviewWorker.RunIfRequested(args)) return;
            if (LocalPreviewPdf.RunWorkerIfRequested(args)) return;
            if (LocalPreviewDwg.RunWorkerIfRequested(args)) return;
            if (Haptics.RunHelperIfRequested(args)) return;
            if (DriverSettingsApply.RunHelperIfRequested(args)) return;
            string executable = Application.ExecutablePath;
            try { PortableData.Initialize(executable, args); }
            catch (Exception e)
            {
                if (Array.IndexOf(args, "--tray") < 0)
                    MessageBox.Show("无法确认原便携目录。请从便携包重新启动。\n" + e.Message, ProductName,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Environment.ExitCode = 3;
                return;
            }
            if (LoginStartup.HandleMigration(args)) return;
            if (LoginStartup.RunHelperIfRequested(args, executable)) return;
            // Open the cleaner from the portable EXE, before any automatic elevation or tray initialization.
            if ((args.Length == 1 && args[0] == "--cleanup") ||
                (args.Length == 0 && (Control.ModifierKeys & Keys.Shift) != 0))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var font = new Font("Microsoft YaHei UI", 10F))
                using (var dialog = new StartupCleanupWindow(font, Screen.PrimaryScreen.WorkingArea, LoginStartup.Inspect))
                {
                    dialog.StartPosition = FormStartPosition.CenterScreen;
                    dialog.ShowInTaskbar = true;
                    SettingsTheme.Apply(dialog, SettingsTheme.Resolve(Preferences.Read().Theme, SettingsTheme.SystemDark()), null);
                    Application.Run(dialog);
                }
                return;
            }
            bool trayOnly = Array.IndexOf(args, "--tray") >= 0;
            if (TrayAlreadyRunning())
            {
                if (!trayOnly && args.Length==0 && LoginStartup.ReviewMigration().Found)
                    MessageBox.Show("有一份 UnifiedPeek 正在运行。请先从托盘退出，再打开当前版本处理旧登记。也可按住 Shift 双击新版程序，选择“处理旧版启动项”。",
                        ProductName,MessageBoxButtons.OK,MessageBoxIcon.Information);
                else if (args.Length == 0 || args[0] != UpdateRunner.FinishArg) RevealRunningTray(trayOnly);
                return;
            }
            RunTray(trayOnly,recovery);
        }

        internal static bool AllowsPreview(bool administrator,bool normalToken,bool desktopIntegrity)
        {
            return !administrator && normalToken && desktopIntegrity;
        }

        internal static bool DispatchMaintenance(string[] args)
        {
            if (args.Length==0) return false;
            if (args[0]==UpdateRunner.RenewArg) return UpdateRunner.Handle(args);
            return Haptics.RunHelperIfRequested(args) || DriverSettingsApply.RunHelperIfRequested(args) ||
                LoginStartup.HandleMigration(args) || LoginStartup.RunHelperIfRequested(args,Application.ExecutablePath);
        }

        private static bool TrayAlreadyRunning()
        {
            try { using (Mutex.OpenExisting(TrayMutexName, MutexRights.Synchronize)) return true; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return true; }
        }

        private static void RevealRunningTray(bool trayOnly)
        {
            if (!trayOnly) PostMessage(new IntPtr(0xffff), Reveal, IntPtr.Zero, IntPtr.Zero);
        }

        private static void RunTray(bool trayOnly, string startupStatus)
        {
            bool primary;
            Mutex instance;
            try { instance = new Mutex(true, TrayMutexName, out primary); }
            catch (UnauthorizedAccessException) { RevealRunningTray(trayOnly); return; }
            using (var mutex = instance)
            {
                if (!primary)
                {
                    RevealRunningTray(trayOnly);
                    return;
                }
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    CustomSearchPrograms.Load();
                    using (var window = new SettingsWindow(trayOnly))
                    {
                        if (startupStatus != null) window.Report(startupStatus);
                        Application.Run(window);
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }

    public sealed class Preferences
    {
        public int Threshold = 160;
        public int Rise = 18;
        public int Strength = 60;
        public int ReleaseStrength = 25;
        public int QuietProfileMask;
        public ThemeMode Theme = ThemeMode.Light;
        public bool Enabled = true;
        public bool KeyboardEnabled = true;
        public bool PenEnabled = true;
        public bool GlobalHaptics = true;
        public bool PreviewEnabled = true;
        public bool KeepPreviewOpen;
        public bool ClosePreviewOnFocusLoss;
        public bool RecordRecentDeepPresses;
        public CustomClickSettings CustomDraft = new CustomClickSettings();
        public CustomClickSettings UsbCustom, BluetoothCustom;
        internal static string Folder { get { return PortableData.Config; } }
        internal static string SettingsFile { get { return PortableData.General; } }

        internal bool ReceivesDeepPresses { get { return Enabled && (GlobalHaptics || PreviewEnabled); } }

        internal bool PlaysSecondStage(bool previewOpening)
        {
            return Enabled && (previewOpening ? PreviewEnabled && !GlobalHaptics : GlobalHaptics);
        }

        internal static Preferences Read()
        {
            return ReadFile(SettingsFile) ?? new Preferences();
        }

        internal static Preferences ImportCalibration(Preferences legacy)
        {
            var initial = new Preferences();
            if (legacy != null)
            {
                initial.Threshold = legacy.Threshold;
                initial.Rise = legacy.Rise;
                initial.Strength = legacy.Strength;
                initial.ReleaseStrength = legacy.ReleaseStrength;
            }
            return initial;
        }

        internal static Preferences ReadFile(string path)
        {
            const int maxBytes = 256 * 1024;
            try
            {
                VerifySettingsPath(path);
                using (var input = SurfacePenPeek.SettingsFile.ReadBounded(path,maxBytes))
                {
                    if (input == null || input.Length == 0) return null;
                    Preferences p;
                    using (var reader = XmlReader.Create(input, new XmlReaderSettings {
                        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = maxBytes
                    }))
                    {
                        p = (Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(reader);
                        if (p == null || reader.MoveToContent() != XmlNodeType.None) return null;
                    }
                    p.Threshold = Math.Min(255, Math.Max(1, p.Threshold));
                    p.Rise = Math.Min(100, Math.Max(1, p.Rise));
                    p.Strength = Math.Min(100, Math.Max(1, p.Strength));
                    p.ReleaseStrength = Math.Min(100, Math.Max(0, p.ReleaseStrength));
                    p.QuietProfileMask &= 0x07;
                    p.CustomDraft = (p.CustomDraft ?? new CustomClickSettings()).Sanitize();
                    if (p.UsbCustom != null) p.UsbCustom = p.UsbCustom.Sanitize();
                    if (p.BluetoothCustom != null) p.BluetoothCustom = p.BluetoothCustom.Sanitize();
                    return p;
                }
            }
            catch (IOException) { }
            catch (XmlException) { }
            catch (InvalidOperationException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
        internal void Save()
        {
            SurfacePenPeek.SettingsFile.Write(SettingsFile, output =>
                new XmlSerializer(typeof(Preferences)).Serialize(output, this));
        }

        private static void VerifySettingsPath(string path)
        {
            SurfacePenPeek.SettingsFile.VerifyPath(path);
        }
    }

    internal sealed partial class SettingsWindow : Form
    {
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        private readonly Preferences prefs;
        private readonly ClickProfile fallbackProfile;
        private readonly ClickProfile[] driverProfiles = new ClickProfile[2];
        private readonly DriverSettings[] appliedDriverSettings = new DriverSettings[2];
        private readonly bool[] profilePendingReconnect = new bool[2];
        private readonly Gesture gesture = new Gesture();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer saveTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer activationRetry = new System.Windows.Forms.Timer { Interval = 32 };
        private readonly System.Windows.Forms.Timer contactWatch = new System.Windows.Forms.Timer { Interval = 120 };
        private readonly Label live = new Label(), access = new Label(), status = new Label();
        private readonly PressureMeter pressureBar = new PressureMeter();
        private readonly CheckBox enabled = new PreferenceSwitch();
        private readonly PreferenceSwitch startup = new PreferenceSwitch { Name = "LoginAtStartup", Text = "登录 Windows 后在托盘启动", AutoSize = true };
        private readonly PreferenceSwitch startAsAdministrator = new PreferenceSwitch {
            Name = "LaunchAsAdministrator", Text = "仅提升妙控板按压识别与振动权限", AutoSize = true
        };
        private readonly CheckBox globalHaptics = new PreferenceSwitch(), previewEnabled = new PreferenceSwitch();
        private readonly CheckBox keepPreviewOpen = new PreferenceSwitch();
        private readonly Button authorize = new SoftButton();
        private readonly Haptics haptics;
        private PreviewSession session, retainedPreview, pendingRetainedPreview;
        private PreviewPreparation prepared;
        private IntPtr lastDevice;
        private IntPtr pickerForegroundHook;
        private Native.WinEvent pickerForegroundHandler;
        private ExplorerActivation origin;
        private PadFrame pendingDeep;
        private ClickProfile pressProfile;
        private int deepAt;
        private int pressBaseline;
        private int previousPressTick;
        private bool crossedDeep, firstAfterPause;
        private readonly RecentDeepPressHistory pressHistory;
        private bool lastBluetooth, hasFrame, exit, startHidden, ready, registered, previewSurfacePrepared;
        private readonly bool layoutOnly;
        private int pressure, maxPressure, contacts, cycle, lastProbeTick, lastAttached;
        private int lastInputTick;
        private string permission = "";
        private bool button;
        private StartupOptions appliedStartup;

        internal SettingsWindow(bool hidden, bool layoutOnly = false, Preferences settings = null)
        {
            startHidden = hidden;
            this.layoutOnly = layoutOnly;
            prefs = settings ?? Preferences.Read();
            pressHistory = new RecentDeepPressHistory(prefs.RecordRecentDeepPresses,
                layoutOnly ? null : PortableData.RecentLog, Report);
            fallbackProfile = ClickProfile.Fallback(prefs);
            driverProfiles[0] = driverProfiles[1] = fallbackProfile;
            Text = Program.ProductName;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Left + area.Width / 2 - Width / 2, area.Top + area.Height / 2 - Height / 2);
            FormBorderStyle = FormBorderStyle.Sizable;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            haptics = new Haptics(Report);

            enabled.Text = "启用妙控板两段压感"; enabled.Checked = prefs.Enabled;
            globalHaptics.Text = "在所有应用中启用两段反馈"; globalHaptics.Checked = prefs.GlobalHaptics;
            previewEnabled.Text = "启用文件深按预览"; previewEnabled.Checked = prefs.PreviewEnabled;
            foreach (var option in new[] { enabled, globalHaptics, previewEnabled })
            {
                option.AutoSize = true;
                option.CheckedChanged += UpdateFeatures;
            }
            keepPreviewOpen.Name = "KeepPreviewOpen";
            keepPreviewOpen.Text = "松手后保留预览";
            keepPreviewOpen.AutoSize = true;
            keepPreviewOpen.Checked = prefs.KeepPreviewOpen;
            closePreviewOnFocusLoss.Checked = prefs.ClosePreviewOnFocusLoss;
            UpdatePreviewRetentionOptions();
            keepPreviewOpen.CheckedChanged += delegate {
                prefs.KeepPreviewOpen = keepPreviewOpen.Checked;
                UpdatePreviewRetentionOptions();
                if (!prefs.KeepPreviewOpen)
                {
                    CancelPendingRetainedPreview();
                    CloseRetainedPreview();
                }
                QueueSave();
            };
            closePreviewOnFocusLoss.CheckedChanged += delegate {
                prefs.ClosePreviewOnFocusLoss = closePreviewOnFocusLoss.Checked;
                if (retainedPreview != null) retainedPreview.SetCloseOnFocusLoss(prefs.ClosePreviewOnFocusLoss);
                if (pendingRetainedPreview != null) pendingRetainedPreview.SetCloseOnFocusLoss(prefs.ClosePreviewOnFocusLoss);
                QueueSave();
            };
            authorize.Text = "授权本次振动…"; authorize.AutoSize = true;
            authorize.Click += delegate { haptics.EnableSessionAccess(); };
            recordRecentDeepPresses.Checked = pressHistory.Enabled;
            recentPresses.Enabled = pressHistory.Enabled;
            recordRecentDeepPresses.CheckedChanged += delegate {
                prefs.RecordRecentDeepPresses = pressHistory.Enabled = recordRecentDeepPresses.Checked;
                recentPresses.Enabled = pressHistory.Enabled;
                QueueSave();
            };
            recentPresses.Click += delegate { ShowRecentPresses(); };
            testPulse.Click += delegate {
                if (!hasFrame) { Report("请先用妙控板移动一下指针，再试振。"); return; }
                if (padSession!=null) { SendPad(PadWire.Test); return; }
                var profile = DriverProfile(lastBluetooth);
                if (profile.CustomSettings != null) haptics.Fire(profile.CustomSettings.SecondStrength, lastBluetooth, lastDevice);
                else if (profile.Index < 0) haptics.Fire(prefs.Strength, lastBluetooth, lastDevice);
                else haptics.FireWave(profile.DeepPress, lastBluetooth, lastDevice);
            };
            if (!layoutOnly) ReadStartup();
            startup.Click += delegate { SettingsTheme.OnUi(SetStartup); };
            startAsAdministrator.Click += delegate { SettingsTheme.OnUi(SetStartup); };
            BuildSettingsLayout();
            BuildUnifiedPages();
            RefreshTheme(true);
            if (layoutOnly)
            {
                driverProfiles[1] = ClickProfile.Preset(1, false);
                UpdateProfileLabel(true);
                lastAttached=1;
                padLine.Text="Magic Trackpad";
                padLine.Description="蓝牙连接   ·   已收到压力数据";
                padLine.Tone=SettingsTheme.Good;padLine.State="已连接";
                installPad.Visible=false;
                pen.ShowExample();
                RefreshOverview();
                authorize.Enabled=false;
                live.Text = "当前压力  178      峰值  192      触点  1      第二段";
                pressureBar.Value=178;
                access.Text = "蓝牙振动可用";
                status.Text = "可以在此按压观察数值。关闭设置窗口后，程序会继续在托盘运行。";
                ApplyLayoutDpi((int)GetDpiForWindow(Handle), true);
                return;
            }

            var menu = new ContextMenuStrip { ShowImageMargin=false, ShowCheckMargin=true, BackColor=SettingsTheme.Surface,
                ForeColor=SettingsTheme.Ink, Renderer=new SettingsMenuRenderer() };
            menu.Items.Add("设置…", null, delegate { ShowSettings(); });
            menu.Items.Add("收起预览", null, delegate { DismissAll(); });
            menu.Items.Add(new ToolStripSeparator());
            AddToggle(menu, keyboardSwitch);
            AddToggle(menu, padSwitch);
            AddToggle(menu, penSwitch);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { exit = true; Close(); });
            tray.Icon = Icon; tray.Text = Text; tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowSettings(); };
            tray.Visible = true;
            refresh.Interval = 180; refresh.Tick += delegate { pressHistory.Flush(); RefreshDisplay(); };
            activationRetry.Tick += delegate { DispatchHeldDeep(); };
            contactWatch.Tick += delegate {
                if (!gesture.WaitingForHeldContact) { contactWatch.Stop(); return; }
                if (gesture.ExpireHeldContact(Environment.TickCount))
                {
                    EndPress("物理键仍按下，原手指触点持续缺失");
                }
            };
            saveTimer.Interval = 350; saveTimer.Tick += delegate { SaveNow(); };
            SystemEvents.PowerModeChanged += OnPowerChange;
            SystemEvents.SessionSwitch += OnSwitch;
            VisibleChanged+=delegate { if(Visible && !exit) SettingsTheme.OnUi(DetectOldStartup); };
            ready = true;
            var hwnd = Handle;
            pickerForegroundHandler = delegate(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time) {
                if (!exit && registered && prefs.PreviewEnabled) Preview.WarmPickerDialog(window);
            };
            pickerForegroundHook = Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, pickerForegroundHandler, 0, 0, 0x0002);
            UpdateDriverProfiles(DriverSettingsStore.Read(), null);
            ApplyInputs();
            lastProbeTick = unchecked(Environment.TickCount - 7000);
            refresh.Start(); RefreshDisplay();
            if (registered) RefreshFeatureStatus();
            ApplyLayoutDpi((int)GetDpiForWindow(hwnd), true);
        }
        protected override bool ShowWithoutActivation { get { return layoutOnly || base.ShowWithoutActivation; } }
        protected override void SetVisibleCore(bool value)
        {
            if (startHidden && value) { startHidden = false; value = false; }
            base.SetVisibleCore(value);
        }
        private void QueueSave() { if (ready) { saveTimer.Stop(); saveTimer.Start(); } }

        private void UpdatePreviewRetentionOptions()
        {
            enabled.Enabled = !driverMissing;
            globalHaptics.Enabled = previewEnabled.Enabled = !driverMissing && prefs.Enabled;
            keepPreviewOpen.Enabled = !driverMissing && prefs.Enabled && prefs.PreviewEnabled;
            closePreviewOnFocusLoss.Enabled = keepPreviewOpen.Enabled && prefs.KeepPreviewOpen;
        }

        private void UpdateFeatures(object sender, EventArgs e)
        {
            gesture.Reset(button ? lastDevice : IntPtr.Zero);
            EndPress();
            CancelPendingRetainedPreview();
            prefs.Enabled = enabled.Checked;
            prefs.GlobalHaptics = globalHaptics.Checked;
            prefs.PreviewEnabled = previewEnabled.Checked;
            UpdatePreviewRetentionOptions();
            if (!prefs.Enabled || !prefs.PreviewEnabled) CloseRetainedPreview();
            padSwitch.Checked = prefs.Enabled;
            if (ready && sender == enabled) { padFailed=false; ApplyInputs(); }
            if (padSession!=null)
            {
                ++padEpoch; padDeep=padGap=false;
                padSession.Send(CurrentPadSettings());
            }
            UpdatePadPermission();
            if (registered) RefreshFeatureStatus();
            else if(!prefs.Enabled)status.Text="";
            QueueSave();
        }

        private void RefreshFeatureStatus()
        {
            if (!prefs.ReceivesDeepPresses) { Report("两段压感与深按预览已暂停。"); return; }
            if (prefs.PreviewEnabled)
            {
                if (!previewSurfacePrepared)
                {
                    Application.Idle -= PreparePreviewSurface;
                    Application.Idle += PreparePreviewSurface;
                }
                string peekPath = Preview.PeekPath();
                if (peekPath == null) { Report("可使用内置文件预览。需要更多格式时可安装并启用 PowerToys Peek。"); return; }
                if (SurfacePenPeek.PreviewToolPolicy.CanLaunchThirdParty) WarmPeek.Prepare(peekPath);
            }
            Report("可以在此按压观察数值。关闭设置窗口后，程序会继续在托盘运行。");
        }

        private void PreparePreviewSurface(object sender, EventArgs e)
        {
            Application.Idle -= PreparePreviewSurface;
            if (exit || (!keyboard.Listening && !pen.Listening && (!registered || !prefs.PreviewEnabled))) return;
            previewSurfacePrepared = true;
            PeekImageWindow.Prepare();
        }

        private void SaveNow()
        {
            saveTimer.Stop();
            try { prefs.Save(); } catch (Exception e) { Report("设置保存失败：" + e.Message); }
        }
        private void ReadStartup()
        {
            bool prior=PadRequested;
            try
            {
                appliedStartup = LoginStartup.Read();
                var saved = PortableData.LoadStartup(PortableData.Startup);
                if (saved == null && File.Exists(PortableData.Startup))
                    generalStatus.Text = "启动偏好文件 config\\startup.txt 格式无效。已忽略，重新设置启动选项后可修复。";
                else if (saved != null && saved.Logon && !appliedStartup.Logon)
                    generalStatus.Text = "登录启动未指向当前便携包，请检查旧版启动项。";
            }
            catch (Exception e) { appliedStartup = null; generalStatus.Text = status.Text = "无法读取启动设置：" + e.Message; }
            SyncStartupOptions();
            UpdatePadPermission();
            if (ready && (prior!=PadRequested || removingPad)) { removingPad=false; RestartPad(); }
        }

        private void SyncStartupOptions()
        {
            startup.Enabled = startAsAdministrator.Enabled = !updatingStartup && appliedStartup != null;
            if (appliedStartup == null) return;
            startup.Checked = appliedStartup.Logon;
            startAsAdministrator.Checked = appliedStartup.Administrator;
        }

        private async void SetStartup()
        {
            if (appliedStartup==null || updatingStartup) return;
            var desired=new StartupOptions(startup.Checked,startAsAdministrator.Checked);
            if (!BeginStartupChange()) return;
            try
            {
                var previous = await Task.Run(()=>LoginStartup.ReviewMigration());
                if (IsDisposed || Disposing || exit) return;
                if(previous.Found)
                {
                    var result=StartupMigrationWindow.Review(this,previous,desired);
                    ReadStartup();
                    if(result!=null) Report(result);
                    return;
                }
                bool revokeManual = !desired.Administrator && !appliedStartup.Administrator &&
                    StartupMigration.Active(previous.Manual) && previous.Manual.IsCurrent;
                bool enable = (!appliedStartup.Logon && desired.Logon) || (!appliedStartup.Administrator && desired.Administrator);
                if (previous.Blocked != null || revokeManual || enable)
                {
                    string detail = desired.Administrator ?
                        "仅妙控板按压识别与振动助手会使用管理员权限。Windows 将保存一次授权，并在 Program Files 下存放助手。托盘与文件预览始终使用普通权限。" :
                        "登录启动会在当前账户的注册表 Run 项中记录程序路径。";
                    string prompt = enable ? detail + "\n\n直接移动、覆盖或删除便携包可能留下这些项目。请先使用“移除启动项与管理员授权”，再从托盘退出。\n\n" : "";
                    if (revokeManual) prompt += "本包仍有妙控板助手授权。保存本次启动设置会同时撤销该授权。\n\n";
                    if (previous.Blocked != null || MessageBox.Show(this, prompt + "继续保存吗？",
                        "启动与权限", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    {
                        if (previous.Blocked != null) Report(previous.Blocked);
                        return;
                    }
                }
                var change = LoginStartup.ApplyAsync(appliedStartup, desired, Application.ExecutablePath);
                using (var notice = new CancellationTokenSource())
                {
                    bool stillWorking = await Task.WhenAny(change, Task.Delay(20000, notice.Token)) != change;
                    notice.Cancel();
                    if (stillWorking && !IsDisposed && !Disposing) Report("Windows 仍在更新启动设置，预览功能可以继续使用。");
                }
                await change;
                if (exit || IsDisposed || Disposing) return;
                bool changed=PadRequested!=desired.Administrator;
                appliedStartup = desired;
                if (changed) RestartPad();
                Report("启动设置已更新。文件预览始终使用普通权限。");
            }
            catch (Win32Exception e)
            {
                Report(e.NativeErrorCode == LoginStartup.CancelledByUser ? "已取消授权，启动设置仍使用原值。" :
                    "启动设置更新失败：" + e.Message);
            }
            catch (Exception e) { Report("启动设置更新失败：" + e.Message); }
            finally { EndStartupChange(); }
        }
        private void ShowSettings()
        {
            Show();
            WindowState = FormWindowState.Normal;
            RefreshDisplay();
            RefreshOverview();
            Activate();
        }
        internal void Report(string message)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(Report), message); } catch (InvalidOperationException) { }
                return;
            }
            status.Text = message;
            if (message.Contains("启动") || message.Contains("设置保存失败") || message.Contains("日志") || message.Contains("授权") || message.Contains("更新"))
                generalStatus.Text = message;
        }
        private bool driverMissing, driverReadError;
        private void ProbePad()
        {
            int previousCount=lastAttached;
            lastProbeTick=Environment.TickCount;
            bool wasMissing=driverMissing;
            bool hadError=driverReadError;
            var snapshot=DriverSettingsStore.Read();
            bool empty=snapshot.Usb==null && snapshot.Bluetooth==null;
            if(wasMissing!= (empty && string.IsNullOrEmpty(snapshot.Error)) || hadError!=(empty && !string.IsNullOrEmpty(snapshot.Error)))
            {
                UpdateDriverProfiles(snapshot,null);
            }
            if(registered)
            {
                permission=padSession==null ? Haptics.Probe() : "";
                lastAttached=RawPadInput.AttachedCount();
            }
            else lastAttached=0;
            if (settingsTabs.SelectedTab==driverTab && (wasMissing!=driverMissing ||
                hadError!=driverReadError || previousCount!=lastAttached))
                driverPage.Open();
            UpdatePadControls();
        }

        private void UpdatePadControls()
        {
            bool connecting=padSession!=null && !PadElevated;
            bool attached=registered && !connecting && !driverMissing && (lastAttached>0 || hasFrame);
            bool active=attached && hasFrame;
            installPad.Visible=driverMissing;
            recordRecentDeepPresses.Enabled=!driverMissing || recordRecentDeepPresses.Checked;
            testPulse.Enabled=active;
            authorize.Enabled=padSession==null && attached && (!hasFrame || lastBluetooth) && permission=="蓝牙振动需要授权" && !haptics.SessionAccessActive;
            padLine.Text="Magic Trackpad";
            padLine.Tone=driverMissing || driverReadError ? SettingsTheme.Warning : active ? SettingsTheme.Good : SettingsTheme.Muted;
            padLine.State=driverMissing ? "缺少驱动" : driverReadError ? "读取受限" : !prefs.Enabled ? "已关闭" :
                !registered ? "未启动" : connecting ? "连接中" : !attached ? "未连接" : !active ? "等待输入" : lastBluetooth ? "蓝牙" : "USB";
            padLine.Description=driverMissing ? "需要 MagicTrackpad2ForWindows v2.3。安装后请重新连接妙控板。" :
                driverReadError ? "无法读取驱动配置，请检查权限后重新检测。" :
                !prefs.Enabled ? "开启两段压感后即可接收输入。" :
                !registered ? (padLock.Acquired ? "压力监听未启动，请重新检测。" : "等待独立版退出，随后自动启用。") :
                connecting ? "正在连接妙控板助手，预览仍使用普通权限。" :
                !attached ? "驱动已安装。请使用 USB 或蓝牙连接，当前设置会保留。" :
                !active ? "请在妙控板上移动手指，收到压力数据后即可试振。" :
                "已收到压力数据   ·   单指按下后继续加力，进入第二段。";
            if (driverMissing || !prefs.Enabled || !registered || !attached)
            {
                clickProfileStatus.Text=driverMissing ? "安装驱动后可设置手感和压力门槛。" :
                    !prefs.Enabled ? "两段压感已关闭。" : "连接后显示当前档位和压力门槛。";
                live.Text="当前压力  —      峰值  —      触点  —";
                pressureBar.Threshold=0;
                pressureBar.Value=0;
                access.Text=driverMissing ? "安装驱动后可使用第二段反馈。" : "收到设备输入后可试振。";
                return;
            }
            string stage=IsDeep ? "第二段" : button ? "第一段" : "未按下";
            live.Text=string.Format("当前压力  {0}      峰值  {1}      触点  {2}      {3}",pressure,maxPressure,contacts,stage);
            UpdateProfileLabel(lastBluetooth || !hasFrame);
            pressureBar.Value=Math.Max(0, Math.Min(255,pressure));
            access.Text=PadElevated ? "按压与振动助手已授权" : active && !lastBluetooth ? "USB 连接，无需蓝牙授权" :
                haptics.SessionAccessActive ? "本次会话已授权振动" : permission;
        }

        private void RefreshDisplay()
        {
            if(exit || !ready)return;
            if(prefs.Theme==ThemeMode.FollowSystem && unchecked((uint)(Environment.TickCount-lastThemeCheck))>=2500)
                RefreshTheme(false);
            if((Visible || (driverMissing && prefs.Enabled)) && unchecked((uint)(Environment.TickCount-lastProbeTick))>=5000)
                ProbePad();
            if (Visible)UpdatePadControls();
            RefreshOverview();
        }

        internal ClickProfile DriverProfile(bool bluetooth) { return driverProfiles[bluetooth ? 1 : 0]; }

        private CustomClickSettings SavedCustom(bool bluetooth) { return bluetooth ? prefs.BluetoothCustom : prefs.UsbCustom; }

        private void UpdateProfileLabel(bool bluetooth)
        {
            var profile = pressProfile ?? DriverProfile(bluetooth);
            pressureBar.Threshold=profile.Threshold;
            clickProfileStatus.Text = string.Format("{0}{1} · 二段门槛 {2}，加力 {3}", profile.DisplayName,
                profile.Quiet ? " · 静音" : "", profile.Threshold, profile.Rise);
            if (profilePendingReconnect[bluetooth ? 1 : 0]) clickProfileStatus.Text += " · 重连后换档";
        }

        internal void UpdateDriverProfiles(DriverSettingsSnapshot snapshot, DriverApplyResult result)
        {
            bool missing=driverMissing;
            bool empty=snapshot.Usb==null && snapshot.Bluetooth==null;
            driverReadError=empty && !string.IsNullOrEmpty(snapshot.Error);
            driverMissing=empty && !driverReadError;
            if (missing!=driverMissing)
            {
                UpdatePreviewRetentionOptions();
                if(ready)ApplyInputs();
                if(driverMissing)status.Text="";
                else if(registered)RefreshFeatureStatus();
            }
            UpdateTransportProfile(0, snapshot.Usb, result, result != null && result.UsbReloaded);
            UpdateTransportProfile(1, snapshot.Bluetooth, result, result != null && result.BluetoothReloaded);
            if (padSession!=null) padSession.Send(CurrentPadSettings());
            UpdateProfileLabel(lastBluetooth || !hasFrame);
        }

        internal void ApplyDriverProfile(DriverSettingsSnapshot snapshot, DriverApplyResult result, CustomClickSettings custom, bool changed)
        {
            if (changed)
            {
                var settings = custom == null ? null : custom.Sanitize();
                bool usb = snapshot.Usb != null && (result.Saved || result.UsbWritten) && (settings == null || settings.Matches(snapshot.Usb));
                bool bluetooth = snapshot.Bluetooth != null && (result.Saved || result.BluetoothWritten) && (settings == null || settings.Matches(snapshot.Bluetooth));
                if (usb || bluetooth)
                {
                    if (usb) prefs.UsbCustom = settings;
                    if (bluetooth) prefs.BluetoothCustom = settings;
                    if (settings != null) prefs.CustomDraft = settings;
                    QueueSave();
                }
            }
            UpdateDriverProfiles(snapshot, result);
        }

        internal void ReconnectDriverProfile(bool bluetooth, DriverSettingsSnapshot snapshot)
        {
            profilePendingReconnect[bluetooth ? 1 : 0] = false;
            UpdateDriverProfiles(snapshot, null);
        }

        private void UpdateTransportProfile(int index, DriverSettings saved, DriverApplyResult result, bool reloaded)
        {
            if (saved == null) return;
            var custom = SavedCustom(index == 1);
            var selected = custom != null && custom.Matches(saved) ? ClickProfile.Custom(custom) :
                ClickProfile.Match(unchecked((uint)saved.Get(DriverSetting.FeedbackClick)),
                    unchecked((uint)saved.Get(DriverSetting.FeedbackRelease))) ?? fallbackProfile;
            var applied = appliedDriverSettings[index];
            bool waveformUnchanged = applied != null && applied.Get(DriverSetting.FeedbackClick) == saved.Get(DriverSetting.FeedbackClick)
                && applied.Get(DriverSetting.FeedbackRelease) == saved.Get(DriverSetting.FeedbackRelease);
            if (reloaded || waveformUnchanged) profilePendingReconnect[index] = false;
            else if (result != null) profilePendingReconnect[index] = true;
            if (!profilePendingReconnect[index])
            {
                driverProfiles[index] = selected;
                appliedDriverSettings[index] = saved;
            }
        }

        private void FireDeepPress(ClickProfile profile, PadFrame frame)
        {
            if (profile.CustomSettings != null) haptics.FirePress(profile.CustomSettings.SecondStrength, frame.Bluetooth, frame.Device);
            else if (profile.Index < 0) haptics.FirePress(prefs.Strength, frame.Bluetooth, frame.Device);
            else haptics.FirePressWave(profile.DeepPress, frame.Bluetooth, frame.Device);
        }
        private void RegisterPad()
        {
            if (driverMissing || !prefs.Enabled || !padLock.Acquired) return;
            if (padSession!=null) return;
            if (PadRequested && !padFailed)
            {
                haptics.Cancel();
                haptics.EndSessionAccess();
                ++padEpoch;
                RawPadInput.ForgetAll();
                padSession=new PadSession(this,CurrentPadSettings(),lastPadStop);
                registered=true;
                UpdatePadPermission();
                padSession.Start();
                return;
            }
            try { RawPadInput.Register(Handle); registered = true; }
            catch (Exception e) { registered = false; Report("压力监听启动失败：" + e.Message); }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (ready) RegisterPad();
        }
        private void OnPowerChange(object sender, PowerModeChangedEventArgs e)
        {
            DispatchReset(e.Mode == PowerModes.Resume);
        }
        private void OnSwitch(object sender, SessionSwitchEventArgs e) { DispatchReset(false); }
        private void DispatchReset(bool register)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate {
                    DismissAll();
                    if (!register) return;
                    // Keep the same scheduler instance. Starting another during shutdown
                    // can be ignored by the task's single-instance policy.
                    if (PadElevated) SendPad(PadWire.Resume);
                    else if (padSession==null) RestartPad();
                }));
            }
            catch (InvalidOperationException) { }
        }
        private void CloseRetainedPreview()
        {
            var old = retainedPreview;
            retainedPreview = null;
            if (old != null) old.Close();
        }

        private void CancelPendingRetainedPreview()
        {
            var old = pendingRetainedPreview;
            pendingRetainedPreview = null;
            if (old != null) old.Close();
        }

        private void PromoteRetainedPreview(PreviewSession next)
        {
            CloseRetainedPreview();
            retainedPreview = next;
        }

        private void EndPress(string endReason = "开始下一次按压或输入状态已重置", bool preservePreview = false)
        {
            int endedAt = pressHistory.HasPending ? Environment.TickCount : 0;
            contactWatch.Stop();
            StopActivationWait();
            cycle++; haptics.Cancel();
            if (prepared != null) { prepared.Cancel(); prepared = null; }
            var old = session; session = null;
            bool retained = preservePreview && old != null && old.KeepAfterRelease(prefs.ClosePreviewOnFocusLoss);
            if (retained)
            {
                if (old.AwaitingRetainedPresentation) pendingRetainedPreview = old;
                else PromoteRetainedPreview(old);
            }
            else if (old != null) old.Close();
            if (pressHistory.HasPending)
            {
                string result = old != null ? old.DescribeAtEnd() : origin == null ? "无预览请求" : "尚未提交给 Peek";
                if (retained) result += " 已保留此预览。";
                string where = !prefs.PreviewEnabled ? "两段反馈" : origin == null ? "其他窗口" :
                    origin.IsDesktopSurface ? "桌面" : origin.IsPickerSurface ? "系统文件对话框" :
                    origin.Search != SearchSource.None ? origin.Search.ToString() : "资源管理器";
                pressHistory.Complete(endedAt, where, maxPressure, endReason, result);
            }
            else pressHistory.CancelPending();
            origin = null;
            pressProfile = null;
        }
        private void ResetCycle()
        {
            ResetAgent(); gesture.Reset(); EndPress(); CancelPendingRetainedPreview();
        }
        private PreviewCoordinator.Request waitingPress;
        private void StopActivationWait()
        {
            activationRetry.Stop();
            pendingDeep = null;
            if (waitingPress != null) waitingPress.Cancel();
            waitingPress = null;
        }

        private void DispatchHeldDeep()
        {
            PadFrame frame = pendingDeep;
            int elapsed = unchecked(Environment.TickCount - deepAt);
            if (waitingPress == null || !waitingPress.Pending || frame == null || origin == null || !prefs.Enabled || !prefs.PreviewEnabled || !IsDeep || (padSession==null ? gesture.Device : lastDevice) != frame.Device ||
                Control.ModifierKeys != Keys.None || (GetAsyncKeyState(2) & 0x8000) != 0)
            {
                StopActivationWait(); return;
            }
            if ((uint)elapsed >= origin.WaitLimitMs)
            {
                StopActivationWait(); Report("已识别重按，未能及时确认按下位置所在的文件列表。"); return;
            }
            if (WaitingContact) return;
            var target = origin.CaptureTarget();
            if (target != null)
            {
                var request = waitingPress;
                waitingPress = null;
                StopActivationWait();
                int ticket = ++cycle;
                var profile = pressProfile ?? DriverProfile(frame.Bluetooth);
                PreviewSession opening = null;
                opening = request.Open(present => Preview.TryOpen(target, prepared, Report, delegate {
                    if (!request.Active) return;
                    if (opening != null && pendingRetainedPreview == opening && !opening.AwaitingRetainedPresentation)
                    {
                        pendingRetainedPreview = null;
                        PromoteRetainedPreview(opening);
                    }
                    if (cycle == ticket && prefs.Enabled && prefs.PreviewEnabled)
                    {
                        if (padSession==null) gesture.HoldThroughContactGap();
                        if (IsDeep && !WaitingContact && prefs.PlaysSecondStage(true))
                        {
                            if (padSession!=null) SendPad(PadWire.Presented);
                            else FireDeepPress(profile,frame);
                        }
                    }
                }, present));
                if (opening != null) opening.Closed += delegate {
                    if (opening == pendingRetainedPreview) pendingRetainedPreview = null;
                    if (opening == retainedPreview) retainedPreview = null;
                };
                session = opening;
                if (session != null) prepared = null;
            }
            else if (origin.StillWaitingForActivation(elapsed))
            {
                if (!activationRetry.Enabled) activationRetry.Start();
            }
            else
            {
                StopActivationWait();
                Report("已识别重按，指针或活动视图已离开开始按压的位置。");
            }
        }
        private void OnFrame(PadFrame f)
        {
            HandlePadFrame(f,null);
        }
        private void HandlePadFrame(PadFrame f,int[] remote)
        {
            if (remote==null && prefs.ReceivesDeepPresses && gesture.Device != IntPtr.Zero && gesture.Device != f.Device) return;
            bool before = button;
            hasFrame = true; lastDevice = f.Device; lastBluetooth = f.Bluetooth;
            lastInputTick = remote==null ? Environment.TickCount : remote[3];
            pressure = f.Pressure; contacts = f.Count; button = f.Button;
            if (remote!=null && (button || before)) maxPressure=remote[15];
            else if (button) maxPressure = before ? Math.Max(maxPressure, pressure) : pressure;
            if (!prefs.ReceivesDeepPresses) return;
            Point pt = Cursor.Position;
            var profile = pressProfile ?? DriverProfile(f.Bluetooth);
            var a = remote!=null ? (GestureAction)remote[0] : gesture.Update(f, profile.Threshold, profile.Rise, pt.X, pt.Y, profile.PressureCeiling, profile.CustomSettings != null);
            if (gesture.WaitingForHeldContact) { if (!contactWatch.Enabled) contactWatch.Start(); }
            else if (contactWatch.Enabled) contactWatch.Stop();
            if (a == GestureAction.Down)
            {
                EndPress();
                CancelPendingRetainedPreview();
                pressProfile = profile;
                int now = lastInputTick;
                firstAfterPause = previousPressTick == 0 || unchecked((uint)(now-previousPressTick)) >= 15000;
                previousPressTick = now;
                pressHistory.Begin(now);
                pressBaseline = f.Pressure; crossedDeep = false;
                if (prefs.PreviewEnabled)
                {
                    origin = remote==null ? ExplorerActivation.CaptureDown(previews.CoveringWindow) :
                        ExplorerActivation.CaptureAgentDown(previews.CoveringWindow,new Point(remote[4],remote[5]),
                            HandleAt(remote,11),HandleAt(remote,13),remote[3]);
                    if (origin != null) prepared = Preview.Prepare(origin.CaptureTarget());
                }
            }
            else if (a == GestureAction.DeepRelease)
            {
                StopActivationWait();
                if (remote!=null) return;
                // Keep Peek open at stage 1. FireRelease pairs only with an accepted
                // deep press on this device; the physical button-up has its own haptic.
                if (profile.CustomSettings != null) haptics.FireRelease(profile.CustomSettings.DeepReleaseStrength, f.Bluetooth, f.Device);
                else if (profile.Index < 0) haptics.FireRelease(prefs.ReleaseStrength, f.Bluetooth, f.Device);
                else haptics.FireReleaseWave(profile.DeepRelease, f.Bluetooth, f.Device);
            }
            else if (a == GestureAction.Up || a == GestureAction.Cancelled)
            {
                if (a == GestureAction.Up && origin != null && !crossedDeep && (firstAfterPause || maxPressure >= profile.Threshold))
                    Report(string.Format("本次为普通点按。起始压力 {0}，峰值 {1}，重按阈值 {2}，要求增量 {3}。", pressBaseline,maxPressure,profile.Threshold,profile.Rise));
                EndPress(a == GestureAction.Up ? "收到物理松键" : "触点失效或操作已取消",
                    a == GestureAction.Up && prefs.KeepPreviewOpen);
            }
            else if (a == GestureAction.Deep)
            {
                crossedDeep = true;
                if (prefs.PlaysSecondStage(false))
                {
                    if (remote==null) { gesture.HoldThroughContactGap(); FireDeepPress(profile, f); }
                }
                else if (origin == null)
                {
                    if (Visible) Report("已识别重按。两段反馈仅随文件预览启用。");
                    return;
                }
                deepAt = lastInputTick;
                pressHistory.Recognize(deepAt);
                if (origin != null)
                {
                    waitingPress = previews.Begin(PreviewInput.Trackpad);
                    pendingDeep = f;
                    DispatchHeldDeep();
                }
            }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0 && layoutDpi != 0)
            {
                var position = (Native.Rect)Marshal.PtrToStructure(m.LParam, typeof(Native.Rect));
                ApplyLayoutDpi((int)(m.WParam.ToInt64() & 0xffff), false);
                Rectangle recommended = Rectangle.FromLTRB(position.Left, position.Top, position.Right, position.Bottom);
                if (WindowState == FormWindowState.Normal)
                {
                    var area = Screen.FromRectangle(recommended).WorkingArea;
                    recommended.Width = Math.Min(recommended.Width, area.Width);
                    recommended.Height = Math.Min(recommended.Height, area.Height);
                    recommended.X = Math.Max(area.Left, Math.Min(area.Right - recommended.Width, recommended.X));
                    recommended.Y = Math.Max(area.Top, Math.Min(area.Bottom - recommended.Height, recommended.Y));
                }
                Bounds = recommended;
                m.Result = IntPtr.Zero;
                return;
            }
            if (ready && !exit)
            {
                try
                {
                    if ((m.Msg==0x001A || m.Msg==0x031A) && prefs.Theme==ThemeMode.FollowSystem)
                        RefreshTheme(false);
                    if ((uint)m.Msg == Program.Reveal) ShowSettings();
                    else if ((uint)m.Msg == Program.RevealLegacy)
                    {
                        ShowSettings();
                        Report("当前由妙控板两段压感处理输入。退出后可启动妙控板深按预览。");
                    }
                    else if (registered && padSession==null && m.Msg == 0xFF)
                    {
                        for (var f = RawPadInput.Read(m.LParam); f != null; f = f.Next) OnFrame(f);
                    }
                    else if (registered && padSession==null && m.Msg == 0xFE)
                    {
                        if (gesture.Device != IntPtr.Zero) ResetCycle();
                        if (m.WParam.ToInt64() == 2 && lastDevice == m.LParam)
                        {
                            hasFrame = button = false; contacts = pressure = 0; lastDevice = IntPtr.Zero;
                        }
                        RawPadInput.Forget(m.LParam);
                        if (m.WParam.ToInt64() == 1)
                        {
                            bool? bluetooth = RawPadInput.TransportOf(m.LParam);
                            if (bluetooth.HasValue) ReconnectDriverProfile(bluetooth.Value, DriverSettingsStore.Read());
                        }
                        lastProbeTick = unchecked(Environment.TickCount - 7000);
                    }
                }
                catch (Exception e) { ResetCycle(); Report("设备或预览暂不可用：" + e.Message); }
            }
            base.WndProc(ref m);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (compatibility != null) compatibility.Close();
                Hide(); return;
            }
            exit = true;
#if CHECKS
            if (updateSignal!=null) updateSignal.Dispose();
#endif
            if (saveTimer.Enabled) SaveNow();
            Application.Idle -= PreparePreviewSurface;
            if (pickerForegroundHook != IntPtr.Zero)
            {
                Native.UnhookWinEvent(pickerForegroundHook);
                pickerForegroundHook = IntPtr.Zero;
            }
            pickerForegroundHandler = null;
            SystemEvents.PowerModeChanged -= OnPowerChange;
            SystemEvents.SessionSwitch -= OnSwitch;
            ShutdownInputs(); pressHistory.Flush(true); PeekImageWindow.Shutdown(); refresh.Stop(); tray.Visible = false;
            haptics.Dispose(); tray.Dispose(); saveTimer.Dispose(); refresh.Dispose(); activationRetry.Dispose(); contactWatch.Dispose();
            base.OnFormClosing(e);
        }
    }
}
