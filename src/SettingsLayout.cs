using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed partial class SettingsWindow
    {
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        private readonly TabControl settingsTabs = new FlatPages { Dock = DockStyle.Fill, Name = "SettingsTabs" };
        private readonly TabPage forceTab = new TabPage("妙控板重按反馈与预览") { Name = "ForceClickTab" };
        private readonly TabPage driverTab = new TabPage("妙控板驱动设置") { Name = "DriverSettingsTab" };
        private DriverSettingsPage driverPage;
        private readonly Panel viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly PreferenceList grid = new PreferenceList("妙控板重按反馈与预览");
        private readonly DeviceLine padLine = new DeviceLine(Symbol.Pad) { Name="PadDevice" };
        private readonly SoftButton installPad = new SoftButton { Text="查看驱动安装说明", Primary=true, Name="InstallPadDriver" };
        private readonly SoftButton checkPad = new SoftButton { Text="重新检测", Name="CheckPad" };
        private readonly Label clickProfileStatus = new Label { Name = "ActiveClickProfile" };
        private readonly FlowLayoutPanel commands = new FlowLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty
        };
        private readonly Button testPulse = new SoftButton { Text = "试振第二段", AutoSize = true };
        private readonly CheckBox closePreviewOnFocusLoss = new PreferenceSwitch {
            Name = "ClosePreviewOnFocusLoss", Text = "预览窗口失去焦点时关闭", AutoSize = true
        };
        private readonly CheckBox recordRecentDeepPresses = new PreferenceSwitch {
            Name = "RecordRecentDeepPresses", Text = "记录最近 8 次深按到便携目录（关闭后清除）", AutoSize = true
        };
        private readonly Button recentPresses = new SoftButton {
            Name = "RecentDeepPresses", Text = "最近深按记录", AutoSize = true
        };
        private int layoutDpi;
        private Font bodyFont;

        private void ShowRecentPresses()
        {
            if (!pressHistory.Enabled) return;
            var work = Screen.FromControl(this).WorkingArea;
            using (var dialog = new Form { Text="最近深按记录", StartPosition=FormStartPosition.CenterParent,
                BackColor=SettingsTheme.Canvas,Padding=new Padding(Dip(16)),ShowInTaskbar=false, MinimizeBox=false, AutoScaleMode=AutoScaleMode.None, Font=Font,
                ClientSize=new Size(Math.Min(Dip(580),work.Width*4/5),Math.Min(Dip(340),work.Height*3/4)) })
            {
                var details = new TextBox { Dock=DockStyle.Fill, ReadOnly=true, Multiline=true,
                    ScrollBars=ScrollBars.Vertical, BackColor=SettingsTheme.Surface, ForeColor=SettingsTheme.Ink,
                    Text=pressHistory.Count==0 ? "目前没有深按记录。" :
                        string.Join(Environment.NewLine + Environment.NewLine,pressHistory.ToArray()) };
                dialog.Controls.Add(details);
                details.SelectionStart=details.TextLength;
                dialog.Shown += delegate { details.SelectionLength=0; details.ScrollToCaret(); };
                SettingsTheme.ApplyDialog(dialog);
                dialog.ShowDialog(this);
            }
        }

        private void BuildSettingsLayout()
        {
            forceTab.BackColor=driverTab.BackColor=SettingsTheme.Canvas;
            Controls.Add(settingsTabs);
            forceTab.Controls.Add(viewport);
            viewport.Controls.Add(grid);
            driverPage = new DriverSettingsPage(delegate { return hasFrame ? (bool?)lastBluetooth : null; },
                DriverDevice.ReadBattery, DriverSettingsApply.ReadBattery, DriverSettingsApply.Apply, layoutOnly, UpdateDriverProfiles,
                prefs.QuietProfileMask, delegate(int mask) { prefs.QuietProfileMask = mask; QueueSave(); },
                delegate { return prefs.CustomDraft; }, SavedCustom, ApplyDriverProfile);
            driverTab.Controls.Add(driverPage);
            settingsTabs.SelectedIndexChanged += delegate {
                if (settingsTabs.SelectedTab == driverTab) driverPage.Open();
            };
            checkPad.Click+=delegate { ProbePad(); RefreshDisplay(); };
            installPad.Click+=delegate { SettingsTheme.OpenDriver(); };
            commands.Controls.AddRange(new Control[]{installPad,checkPad,authorize,testPulse});
            pressureBar.Maximum=255;
            live.ForeColor=access.ForeColor=clickProfileStatus.ForeColor=status.ForeColor=SettingsTheme.Muted;
            grid.Group(padLine,commands);
            grid.Section("重按行为");
            grid.Group(enabled,globalHaptics,previewEnabled,keepPreviewOpen,closePreviewOnFocusLoss);
            grid.Section("压力与反馈");
            grid.Group(clickProfileStatus,live,pressureBar,access);
            grid.Section("诊断");
            grid.Group(recordRecentDeepPresses,SettingsTheme.Actions(recentPresses));
            grid.Plain(status);
        }

        private int Dip(int n) { return Math.Max(0, (n * layoutDpi + 48) / 96); }

        // Use a single DIP baseline on startup and monitor changes. Fixed pixel row
        // heights truncate native edits and Chinese text at 150% or larger.
        internal void ApplyLayoutDpi(int dpi, bool fitWindow)
        {
            dpi = dpi > 0 ? dpi : 96;
            var oldBody = bodyFont;
            layoutDpi = dpi;
            SuspendLayout(); grid.SuspendLayout();
            bodyFont = new Font("Microsoft YaHei UI", 9.5f * dpi / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
            Font=bodyFont;
            ScaleUnifiedPages();
            driverPage.SetDpi(dpi);
            grid.ScaleFor(dpi);
            pressureBar.Height = Dip(11);
            if (fitWindow)
            {
                var work = Screen.FromHandle(Handle).WorkingArea;
                MinimumSize = new Size(Math.Min(Dip(688), work.Width), Math.Min(Dip(400), work.Height));
                ClientSize = new Size(Math.Min(Dip(856), Math.Max(1, work.Width - Dip(32))),
                    Math.Min(Dip(728), Math.Max(1, work.Height - Dip(70))));
            }
            else MinimumSize = new Size(Dip(688), Dip(400));
            grid.ResumeLayout(true); ResumeLayout(true);
            if (fitWindow)
            {
                var area = Screen.FromHandle(Handle).WorkingArea;
                int maxHeight = area.Height - (Height - ClientSize.Height) - Dip(16);
                ClientSize = new Size(ClientSize.Width, Math.Min(Math.Max(1,maxHeight),Dip(728)));
                Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            }
            if (oldBody != null) oldBody.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                if (bodyFont != null) bodyFont.Dispose();
            }
        }
    }
}
