using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    // Use the standalone tools' instance names only while that input is enabled.
    // An existing instance keeps its device. Never terminate it or change its settings.
    internal sealed class InputLock : IDisposable
    {
        private readonly string[] names;
        private readonly Mutex[] handles;
        internal bool Acquired { get; private set; }

        internal InputLock(params string[] names)
        {
            this.names = names;
            handles = new Mutex[names.Length];
        }

        internal bool TryAcquire()
        {
            if (Acquired) return true;
            try
            {
                for (int i = 0; i < names.Length; i++)
                {
                    bool created;
                    handles[i] = new Mutex(false, names[i], out created);
                    if (!created) return false;
                }
                return Acquired = true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            finally { if (!Acquired) Dispose(); }
        }

        public void Dispose()
        {
            Acquired = false;
            for (int i = 0; i < handles.Length; i++)
            {
                if (handles[i] != null) handles[i].Dispose();
                handles[i] = null;
            }
        }
    }

    internal sealed partial class SettingsWindow
    {
        private readonly PreviewCoordinator previews = new PreviewCoordinator();
        private readonly InputLock padLock = new InputLock(@"Local\TrackpadForceClick.Tray.v1", @"Local\TrackpadPeek.Tray.v1");
        private readonly InputLock keyLock = new InputLock(@"Local\KeyboardPeek");
        private readonly InputLock penLock = new InputLock(@"Local\SurfacePenPeek.Tray.v1");
        private readonly PreferenceSwitch keyboardSwitch = Switch("键盘快捷键", "UseKeyboard", Symbol.Keyboard);
        private readonly PreferenceSwitch padSwitch = Switch("妙控板重按", "UseTrackpad", Symbol.Pad);
        private readonly PreferenceSwitch penSwitch = Switch("手写笔悬停", "UsePen", Symbol.Pen);
        private readonly SoftButton cleanupStartup = new SoftButton { Name = "CleanupStartup", Text = "移除启动项与管理员授权…" };
        private readonly Label previewSummary = SettingsTheme.Note(""), generalStatus = SettingsTheme.Note("");
        private readonly PreferenceList overview = new PreferenceList("常规设置与权限");
        private readonly PreferenceList about = new PreferenceList("关于 UnifiedPeek");
        private readonly SoftButton dismiss = new SoftButton { Text = "收起预览", Name = "DismissAll" };
        private Sidebar navigation;
        private ThemeSelector themeSelector;
        private int lastThemeCheck;
        private bool updatingTheme;
        private void ChangeTheme(ThemeMode mode)
        {
            prefs.Theme=mode;
            RefreshTheme(true);
            QueueSave();
        }

        private void RefreshTheme(bool force)
        {
            if(updatingTheme || exit || Disposing || IsDisposed)return;
            lastThemeCheck=Environment.TickCount;
            bool dark=SettingsTheme.Resolve(prefs.Theme,prefs.Theme==ThemeMode.FollowSystem && SettingsTheme.SystemDark());
            if(!force && dark==SettingsTheme.Dark)return;
            updatingTheme=true;
            try { SettingsTheme.Apply(this,dark,tray.ContextMenuStrip); }
            finally { updatingTheme=false; }
        }

        private CompatibilityWindow compatibility;
        private SurfacePenPeek.SettingsPanel pen;
        private KeyboardPeek.KeyboardModule keyboard;
        private bool inputsDisposed;
        private int lastRetry;

        private static PreferenceSwitch Switch(string text, string name, Symbol icon)
        {
            return new PreferenceSwitch { Name=name, Text=text, IconKind=icon, Detail="正在检查…" };
        }

        private static Label Note(string text) { return SettingsTheme.Note(text); }

        private static TabPage Page(string title, string name, Control control)
        {
            var page = new TabPage(title) { Name = name, BackColor = SettingsTheme.Canvas };
            if (control is TableLayoutPanel)
            {
                var panel = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
                page.Controls.Add(panel);
                panel.Controls.Add(control);
            }
            else page.Controls.Add(control);
            return page;
        }

        private void BuildUnifiedPages()
        {
            keyboard = new KeyboardPeek.KeyboardModule(previews, tray, PortableData.Keyboard);
            pen = new SurfacePenPeek.SettingsPanel(previews);
            pen.CompatibilityRequested += ShowCompatibility;
            BackColor = SettingsTheme.Canvas;
            ForeColor = SettingsTheme.Ink;
            settingsTabs.TabPages.Add(Page("常规设置与权限", "GeneralTab", overview));
            settingsTabs.TabPages.Add(Page("键盘触发预览", "KeyboardTab", keyboard.Page));
            settingsTabs.TabPages.Add(forceTab);
            settingsTabs.TabPages.Add(driverTab);
            settingsTabs.TabPages.Add(Page("手写笔悬停预览", "PenTab", pen));
            settingsTabs.TabPages.Add(Page("关于", "AboutTab", about));
            settingsTabs.SelectedIndex = 0;
            navigation = new Sidebar(settingsTabs);
            navigation.UpdateButton.Click += delegate { CheckUpdates(); };
            Controls.Add(navigation);
            pen.Show();

            keyboardSwitch.Checked = prefs.KeyboardEnabled;
            padSwitch.Checked = prefs.Enabled;
            penSwitch.Checked = prefs.PenEnabled;
            padSwitch.CheckedChanged += delegate { enabled.Checked = padSwitch.Checked; };
            keyboardSwitch.CheckedChanged += delegate {
                prefs.KeyboardEnabled = keyboardSwitch.Checked;
                ApplyInputs(); QueueSave();
            };
            penSwitch.CheckedChanged += delegate {
                prefs.PenEnabled = penSwitch.Checked;
                ApplyInputs(); QueueSave();
            };
            dismiss.Click += delegate { DismissAll(); };
            var permissionNote = Note("开启后，助手可在管理员应用中识别深按并提供第二段振动反馈。预览始终使用普通权限，可能读不到管理员应用的文件选择器和搜索结果。");
            permissionNote.Name = "PermissionNotice";
            permissionNote.ForeColor = SettingsTheme.Muted;
            startup.IconKind=Symbol.Power;
            startAsAdministrator.IconKind=Symbol.Shield;
            UpdatePadPermission();
            themeSelector=new ThemeSelector(prefs.Theme,ChangeTheme);
            overview.Section("外观");
            overview.Group(themeSelector);
            overview.Section("预览方式");
            overview.Group(keyboardSwitch);
            overview.Group(padSwitch);
            overview.Group(penSwitch);
            overview.Plain(previewSummary);
            overview.Section("启动与权限");
            var moving = Note("登录自启以普通权限运行。授权后，计划任务只启动 Program Files 下的妙控板助手。删除程序前请先移除登记，换目录可迁移旧登记。");
            moving.Name = "PortableStartupNotice";
            moving.ForeColor = SettingsTheme.Warning;
            cleanupStartup.Click += delegate {
                if (!BeginStartupChange()) return;
                try
                {
                    using (var dialog = new StartupCleanupWindow(Font, Screen.FromControl(this).WorkingArea, LoginStartup.Inspect))
                    {
                        dialog.BeforeRemoval=async delegate {
                            if (padSession!=null) { removingPad=true; RestartPad(); }
                            if (lastPadStop!=null) await System.Threading.Tasks.Task.WhenAny(lastPadStop,System.Threading.Tasks.Task.Delay(2000));
                        };
                        dialog.ShowDialog(this);
                    }
                    if (!IsDisposed && !Disposing) ReadStartup();
                }
                finally { EndStartupChange(); }
            };
            priorStartup.Click+=delegate { SettingsTheme.OnUi(OpenOldStartup); };
            transferNotice.Visible=false;
            transferNotice.Name="StartupConflict";
            transferNotice.ForeColor=SettingsTheme.Warning;
            overview.Group(startup,startAsAdministrator,permissionNote,moving,transferNotice,
                SettingsTheme.Actions(cleanupStartup,priorStartup));
            overview.Section("工具");
            var check = new SoftButton { Text="兼容性检查",Name="CheckCompatibilityAll", Primary=true };
            check.Click += delegate { ShowCompatibility(); };
            var actions=SettingsTheme.Actions(check,dismiss);
            var edit = new SoftButton { Name = "EditSearchPrograms", Text = SearchButtonText() };
            edit.Click += delegate {
                CustomSearchPrograms.Edit(this);
                edit.Text = SearchButtonText();
            };
            actions.Controls.Add(edit);
            overview.Group(actions);
            generalStatus.Visible=!string.IsNullOrEmpty(generalStatus.Text);
            generalStatus.TextChanged+=delegate { generalStatus.Visible=!string.IsNullOrEmpty(generalStatus.Text); };
            overview.Plain(generalStatus);
            about.Group(new DeviceLine(Symbol.Logo) { Text="UnifiedPeek", Description="Windows x64   ·   本地文件预览", State=typeof(SettingsWindow).Assembly.GetName().Version.ToString(3) });
            about.Section("使用预览");
            about.Group(Note("支持资源管理器、桌面、系统文件对话框和 Everything。其他兼容的搜索程序可在「常规设置与权限」中添加。"),
                Note("键盘预览选中项，妙控板预览按下的位置，手写笔预览悬停位置。"),
                Note("快捷键与深按可以互相接管。主动预览加载或显示时，悬停不会抢占窗口。"));
            about.Section("内置格式");
            about.Group(Note("支持图片、文本、PDF、Office、Visio、CAD、压缩包和文件夹等。"),
                Note("Word、Excel 和 PowerPoint 支持符号字体。复选框和下拉框可静态查看，提示“待核对”时请打开原文件确认。"),
                Note("图片上限为 2.56 亿像素、100 MB。超限 RAW 会尝试显示内嵌 JPEG。"));
            about.Section("便携数据");
            about.Group(Note("设置文件   "+Preferences.Folder),Note("深按日志   "+PortableData.Logs));
            about.Plain(Note("MIT License   ·   第三方许可见程序目录的 THIRD-PARTY-NOTICES.txt 和 CAD-DEPENDENCIES.txt。"));
            RefreshOverview();
        }

        private static string SearchButtonText()
        {
            int count=CustomSearchPrograms.Count;
            return count==0 ? "自定义搜索程序…" : "自定义搜索程序 ("+count+")…";
        }

        private void ShowCompatibility()
        {
            if (exit || IsDisposed || Disposing) return;
            if (compatibility!=null && !compatibility.IsDisposed)
            {
                if(compatibility.WindowState==FormWindowState.Minimized) compatibility.WindowState=FormWindowState.Normal;
                compatibility.Show();
                compatibility.Activate();
                return;
            }
            var window=new CompatibilityWindow(this) { Opacity=Opacity };
            compatibility=window;
            window.FormClosed+=delegate { if(compatibility==window) compatibility=null; };
            window.Show(this);
        }

        internal void ReadInputChecks(CompatibilityWindow dialog, bool refresh)
        {
            if (inputsDisposed) return;
            if (refresh && ready && !layoutOnly) ProbePad();
            dialog.UpdateKeyboard(prefs.KeyboardEnabled, keyboard, refresh);
            dialog.UpdateTrackpad(prefs.Enabled, driverMissing, driverReadError, registered, lastAttached,
                hasFrame, lastBluetooth, padLock.Acquired,padSession!=null && !PadElevated,PadElevated,padFailed);
            dialog.UpdatePen(pen.CurrentInput, prefs.PenEnabled, pen.Summary, refresh);
        }

        private void ScaleUnifiedPages()
        {
            navigation.ScaleFor(layoutDpi);
            themeSelector.ScaleFor(layoutDpi);
            pen.ApplyLayoutDpi(layoutDpi);
            keyboard.Page.ApplyLayoutDpi(layoutDpi);
            overview.ScaleFor(layoutDpi);
            about.ScaleFor(layoutDpi);
        }

        private static void AddToggle(ContextMenuStrip menu, CheckBox option)
        {
            var item = new ToolStripMenuItem(option.Text);
            item.Click += delegate { option.Checked = !option.Checked; };
            menu.Opening += delegate { item.Checked = option.Checked; item.Enabled=option.Enabled; };
            menu.Items.Add(item);
        }

        private void ApplyInputs()
        {
            if (!ready || exit) return;
            lastRetry = Environment.TickCount;
            if (!driverMissing && prefs.Enabled && padLock.TryAcquire())
            {
                if (!registered) RegisterPad();
            }
            else
            {
                if (registered)
                {
                    StopPadListener();
                    ResetCycle();
                    CloseRetainedPreview();
                    hasFrame = button = false;
                    pressure = contacts = 0;
                    lastDevice=IntPtr.Zero;
                    pressureBar.Value = 0;
                }
                padLock.Dispose();
            }
            try { keyboard.SetListening(prefs.KeyboardEnabled && keyLock.TryAcquire()); }
            catch (Win32Exception ex) { Report("启动快捷键失败。" + ex.Message); }
            if (!keyboard.Listening) keyLock.Dispose();
            pen.SetListening(prefs.PenEnabled && penLock.TryAcquire());
            if (!pen.Listening) penLock.Dispose();
            pen.SetRequested(prefs.PenEnabled, prefs.PenEnabled && !penLock.Acquired && !pen.InputStatus.Contains("失败"));
            UpdatePadControls();
            if (!previewSurfacePrepared && (keyboard.Listening || pen.Listening))
            {
                Application.Idle -= PreparePreviewSurface;
                Application.Idle += PreparePreviewSurface;
            }
            RefreshOverview();
        }

        private static string InputName(PreviewInput? input)
        {
            return input == PreviewInput.Keyboard ? "键盘" : input == PreviewInput.Trackpad ? "妙控板" : "手写笔";
        }

        private void RefreshOverview()
        {
            const string busy = "等待独立版退出，随后自动启用";
            if (ready && !exit && unchecked((uint)(Environment.TickCount - lastRetry)) > 4000 &&
                ((prefs.Enabled && !driverMissing && !registered) || (prefs.KeyboardEnabled && !keyboard.Listening) ||
                 (prefs.PenEnabled && !pen.Listening))) { ApplyInputs(); return; }
            if (ready && !Visible) return;
            keyboardSwitch.Detail = !prefs.KeyboardEnabled ? "已关闭" : !layoutOnly && !keyLock.Acquired ? busy : keyboard.Status + "   ·   预览选中项";
            padSwitch.Detail = !prefs.Enabled ? "已关闭" : driverReadError ? "驱动配置读取受限，请检查权限" : driverMissing ? "未检测到驱动，请查看「妙控板驱动设置」" :
                !layoutOnly && !padLock.Acquired ? busy : !layoutOnly && !registered ? "压力监听未启动" :
                padSession!=null && !PadElevated ? "正在连接妙控板助手…" :
                !prefs.ReceivesDeepPresses ? "深按预览与振动均已关闭" : layoutOnly ? "已连接   ·   蓝牙" :
                !hasFrame && lastAttached<=0 ? "驱动已安装，等待连接妙控板" :
                (hasFrame ? (lastBluetooth ? "蓝牙" : "USB") : "已检测到设备") + (prefs.PreviewEnabled ? "   ·   深按预览" : "   ·   仅振动");
            penSwitch.Detail = !prefs.PenEnabled ? "已关闭" : layoutOnly ? pen.Summary : !penLock.Acquired && !pen.InputStatus.Contains("失败") ? busy : pen.Summary;
            dismiss.Enabled=previews.LoadingInput.HasValue || previews.CurrentInput.HasValue;
            previewSummary.Text = previews.LoadingInput.HasValue ? "正在定位文件  ·  " + InputName(previews.LoadingInput) :
                previews.CurrentInput.HasValue ? "当前预览  ·  " + InputName(previews.CurrentInput) :
                "可同时启用多种输入。快捷键和重按优先于笔悬停。";
        }

        private void DismissAll()
        {
            ResetCycle();
            previews.Dismiss();
            CloseRetainedPreview();
        }

        private void StopPadListener()
        {
            if (!registered) return;
            registered = false;
            haptics.EndSessionAccess();
            if (padSession!=null)
            {
                var old=padSession;
                padSession=null;
                padDeep=padGap=false;
                lastPadStop=old.Stopped;
                old.Dispose();
                UpdatePadPermission();
                return;
            }
            try { RawPadInput.Register(IntPtr.Zero); }
            catch (Win32Exception ex) { Report("未能注销妙控板监听。" + ex.Message); }
        }

        private void ShutdownInputs()
        {
            if (inputsDisposed) return;
            inputsDisposed = true;
            DismissAll();
            StopPadListener();
            if (compatibility!=null) { compatibility.Dispose(); compatibility=null; }
            keyboard.Dispose();
            pen.Dispose();
            keyLock.Dispose();
            padLock.Dispose();
            penLock.Dispose();
        }
    }
}
