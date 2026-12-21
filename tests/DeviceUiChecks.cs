using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    internal sealed partial class DriverSettingsPage
    {
        internal void CheckState(DriverSettingsSnapshot snapshot, bool available, bool offerSetup)
        {
            ShowSnapshot(snapshot,null);
            RefreshEditors();
            if(editor.Enabled!=available || install.Visible!=offerSetup || !recheck.Enabled || applyButton.Enabled)
                throw new InvalidDataException("Driver controls do not match the snapshot.");
        }
    }

    internal sealed partial class SettingsWindow
    {
        private void SelectPage(string name)
        {
            ((Button)navigation.Controls["Nav"+name]).PerformClick();
            if(settingsTabs.SelectedTab.Name!=name)throw new InvalidDataException("Sidebar cannot activate "+name);
        }

        private async Task CheckDispatch()
        {
            // Exercise the plain-context path that previously updated WinForms
            // from a worker when a test host pumped messages without Application.Run.
            int initial=Thread.CurrentThread.ManagedThreadId;
            var posted = new TaskCompletionSource<int>();
            var saved=SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
                SettingsTheme.OnUi(async delegate {
                    await Task.Delay(40);
                    posted.TrySetResult(Thread.CurrentThread.ManagedThreadId);
                });
            }
            finally { SynchronizationContext.SetSynchronizationContext(saved); }
            if (await Task.WhenAny(posted.Task,Task.Delay(3000))!=posted.Task || await posted.Task!=initial)
                throw new InvalidDataException("Asynchronous UI work lost the original thread.");
        }

        private void ProbeControls()
        {
            foreach(TabPage page in settingsTabs.TabPages) SelectPage(page.Name);
            var missing = new DriverSettingsSnapshot(null,null,"");
            var denied = new DriverSettingsSnapshot(null,null,"read error");
            var usb = new DriverSettings(new Dictionary<DriverSetting,int>(),false);
            var installed = new DriverSettingsSnapshot(usb,null,"");
            SelectPage("ForceClickTab");
            UpdateDriverProfiles(missing,null);
            UpdatePadControls();
            if(!driverMissing || !installPad.Visible || enabled.Enabled || previewEnabled.Enabled ||
                globalHaptics.Enabled || authorize.Enabled || testPulse.Enabled || !prefs.PreviewEnabled || !prefs.Enabled)
                throw new InvalidDataException("Missing driver should pause controls without erasing choices.");
            UpdateDriverProfiles(denied,null);
            UpdatePadControls();
            if(driverMissing || !driverReadError || installPad.Visible)
                throw new InvalidDataException("Unreadable driver must not be treated as missing.");
            UpdateDriverProfiles(installed,null);
            registered=true;
            lastAttached=0;
            UpdatePadControls();
            if(!enabled.Enabled || !previewEnabled.Enabled || testPulse.Enabled || authorize.Enabled || padLine.State!="未连接")
                throw new InvalidDataException("Disconnected trackpad controls.");
            lastAttached=1;
            UpdatePadControls();
            if(testPulse.Enabled || padLine.State!="等待输入")
                throw new InvalidDataException("Do not pulse a trackpad without verified input.");
            hasFrame=true;
            lastBluetooth=true;
            permission="蓝牙振动需要授权";
            UpdatePadControls();
            if(!testPulse.Enabled || !authorize.Enabled || padLine.State!="蓝牙")
                throw new InvalidDataException("Bluetooth readiness.");
            lastBluetooth=false;
            UpdatePadControls();
            if(authorize.Enabled || !testPulse.Enabled || padLine.State!="USB")
                throw new InvalidDataException("USB does not require Bluetooth authorization.");
            var previous=appliedStartup;
            appliedStartup=new StartupOptions(true,true);
            updatingStartup=true;
            SyncStartupOptions();
            if (startup.Enabled || startAsAdministrator.Enabled)
                throw new InvalidDataException("A background refresh unlocked startup controls.");
            updatingStartup=false; appliedStartup=previous;
            CheckPadSession();
            registered=hasFrame=false;
            SelectPage("DriverSettingsTab");
            driverPage.CheckState(missing,false,true);
            driverPage.CheckState(denied,false,false);
            driverPage.CheckState(installed,true,false);
            SelectPage("PenTab");
            pen.CheckDeviceStates();
            SelectPage("KeyboardTab");
            keyboard.Page.CheckEditing();
            KeyboardPeek.SettingsForm.CheckImmediateChanges();
            SelectPage("GeneralTab");
        }

        private void CheckPadSession()
        {
            // UI replay only. No scheduled task, device lock or hardware output.
            bool original=prefs.PreviewEnabled;
            prefs.PreviewEnabled=false;
            var source=new PadSession(this,CurrentPadSettings());
            padSession=source;
            UpdatePadControls();
            if (padLine.State!="连接中" || testPulse.Enabled || authorize.Enabled)
                throw new InvalidDataException("Pending helper shown as ready");
            var m=new int[PadWire.Words];
            m[0]=PadWire.Ready;
            PadEvent(source,m);
            if (!PadElevated || authorize.Enabled) throw new InvalidDataException("Duplicate haptic ownership");
            m[0]=(int)GestureAction.Down; m[1]=padEpoch; m[2]=7; m[3]=Environment.TickCount;
            m[6]=91; m[8]=m[15]=60; m[9]=1; m[10]=PadWire.Button|PadWire.Bluetooth;
            PadEvent(source,m);
            m[0]=(int)GestureAction.Deep; m[8]=m[15]=210; m[10]|=PadWire.Deep;
            PadEvent(source,m);
            if (!IsDeep || !crossedDeep || maxPressure!=210 || gesture.IsDeep)
                throw new InvalidDataException("Trackpad agent and UI state diverged");
            ResetCycle();
            PadEvent(source,m);
            if (IsDeep || pressProfile!=null) throw new InvalidDataException("Stale event survived reset");
            PadOffline(source,"test");
            PadEvent(source,m);
            if (padSession!=null || !padFailed || IsDeep || hasFrame || !prefs.KeyboardEnabled || !prefs.PenEnabled)
                throw new InvalidDataException("Disconnected pad interferes with other inputs");
            padFailed=false; prefs.PreviewEnabled=original;
        }

        internal static void DeviceUiChecks()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Control.CheckForIllegalCrossThreadCalls=true;
            Exception error=null;
            using(var form=new SettingsWindow(false,true,new Preferences()))
            {
                form.ShowInTaskbar=false;
                form.Opacity=0;
                form.Shown+=async delegate {
                    try
                    {
                        await form.CheckDispatch();
                        form.ProbeControls();
                        await PreferenceSwitch.CheckMotion(form);
                    }
                    catch(Exception e) { error=e; }
                    finally { form.Hide(); Application.ExitThread(); }
                };
                Application.Run(form);
            }
            if(error!=null)throw new InvalidDataException("Device settings smoke failed",error);
            Console.WriteLine("Device UI passed: all sidebar pages, driver missing, denied, disconnected, USB/Bluetooth, pen, keyboard recording, UI dispatch.");
        }
    }
}

namespace SurfacePenPeek
{
    internal sealed partial class SettingsPanel
    {
        internal void CheckDeviceStates()
        {
            var before=settings.AutoClose;
            foreach(var state in new[]{PenDigitizerAvailability.Absent,PenDigitizerAvailability.ExternalOnly,
                PenDigitizerAvailability.Present,PenDigitizerAvailability.Unavailable,PenDigitizerAvailability.Absent})
            {
                ShowExample(state);
                bool configurable=state==PenDigitizerAvailability.Present || state==PenDigitizerAvailability.Unavailable;
                if(delay.Enabled!=configurable || !check.Enabled || !rescan.Enabled || feedback.Enabled ||
                    openingStrength.Enabled || closingStrength.Enabled || settings.AutoClose!=before)
                    throw new InvalidDataException("Unexpected pen state "+state);
                foreach(var option in dismiss)
                    if(option.Enabled!=configurable)throw new InvalidDataException("Dismissal controls "+state);
            }
        }
    }
}

namespace KeyboardPeek
{
    internal sealed partial class SettingsForm
    {
        internal void CheckEditing()
        {
            if(!caps.Visible || shortcut.Visible)throw new InvalidDataException("Shortcut display");
            editShortcut.PerformClick();
            if(!shortcut.Visible || !shortcut.Recording || !cancelShortcut.Visible)
                throw new InvalidDataException("Shortcut capture");
            cancelShortcut.PerformClick();
            if(!caps.Visible || shortcut.Recording || !resetButton.Destructive ||
                resetButton.Text!="恢复键盘触发预览的默认设置")
                throw new InvalidDataException("Shortcut cancel / reset");
        }

        internal static void CheckImmediateChanges()
        {
            string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".settings");
            int writes=0;
            bool fail=false;
            string notice;
            try
            {
                using(var form=new Form { ShowInTaskbar=false,Opacity=0 })
                using(var page=new SettingsForm(h=>null, s=>{
                    if(fail)return "test failure";
                    s.Save(path);
                    writes++;
                    return null;
                }))
                {
                    form.Controls.Add(page);
                    page.LoadOptions(Settings.Defaults,null);
                    form.Show();
                    if(writes!=0)throw new InvalidDataException("Loading settings performed a write");
                    page.keep.Checked=true;
                    if(!page.closeOnFocusLoss.Enabled || !Settings.Load(path,out notice).Keep || writes!=1)
                        throw new InvalidDataException("Keep mode did not apply exactly once");
                    page.closeOnFocusLoss.Checked=true;
                    if(!Settings.Load(path,out notice).CloseOnFocusLoss || writes!=2)throw new InvalidDataException("Focus change");
                    page.hold.Checked=true;
                    var latest=Settings.Load(path,out notice);
                    if(page.closeOnFocusLoss.Enabled || latest.Keep || !latest.CloseOnFocusLoss || writes!=3)
                        throw new InvalidDataException("Hold mode did not preserve focus preference");
                    var chord=new Hotkey(Modifiers.Ctrl | Modifiers.Shift,Keys.F8);
                    page.editShortcut.PerformClick();
                    page.shortcut.Shortcut=chord;
                    page.ShortcutChanged(null);
                    if(page.shortcut.Recording || !Settings.Load(path,out notice).Shortcut.Equals(chord) || writes!=4)
                        throw new InvalidDataException("Valid shortcut did not immediately apply");
                    fail=true;
                    page.keep.Checked=true;
                    if(page.keep.Checked || !page.hold.Checked || page.closeOnFocusLoss.Enabled || writes!=4)
                        throw new InvalidDataException("Rollback did not restore the UI");
                    page.editShortcut.PerformClick();
                    page.shortcut.Shortcut=Hotkey.Default;
                    page.ShortcutChanged(null);
                    if(!page.shortcut.Shortcut.Equals(chord) || writes!=4)
                        throw new InvalidDataException("Rejected shortcut replaced the previous binding");
                    fail=false;
                    page.resetButton.PerformClick();
                    latest=Settings.Load(path,out notice);
                    if(writes!=5 || latest.Keep || latest.CloseOnFocusLoss || !latest.Shortcut.Equals(Hotkey.Default) ||
                        page.keep.Checked || page.shortcut.Recording)
                        throw new InvalidDataException("Keyboard reset did not apply defaults exactly once");
                }
            }
            finally { if(File.Exists(path))File.Delete(path); }
        }
    }
}
