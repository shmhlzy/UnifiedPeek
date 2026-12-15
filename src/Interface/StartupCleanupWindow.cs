using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed class StartupCleanupWindow : Form
    {
        private readonly ComboBox programs = new ComboBox { Name = "CleanupProgram", Dock = DockStyle.Top,
            DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "要检查的程序" };
        private readonly TextBox inventory = new TextBox { Name = "StartupInventory", Dock = DockStyle.Fill,
            ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "当前账户检查结果" };
        private readonly SoftButton remove = new SoftButton { Name = "RemoveReviewed", Destructive = true,
            Text = "移除所列项目", Enabled = false };
        private readonly SoftButton refresh = new SoftButton { Text = "重新检查" };
        private readonly SoftButton close = new SoftButton { DialogResult = DialogResult.Cancel, Text = "关闭" };
        private readonly Label status = new Label { AutoSize = true, Dock = DockStyle.Fill };
        private CleanupReview review;
        private bool working;
        private readonly Func<string,CleanupReview> inspect;

        internal StartupCleanupWindow(Font font, Rectangle area, Func<string,CleanupReview> inspect)
        {
            this.inspect = inspect;
            Text = "移除启动项与管理员授权";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode = AutoScaleMode.None;
            Font = font;
            MinimizeBox = MaximizeBox = false;
            BackColor = SettingsTheme.Canvas;
            ForeColor = SettingsTheme.Ink;
            int unit = Font.Height;
            MinimumSize = new Size(Math.Min(area.Width,unit * 23),Math.Min(area.Height,unit * 18));
            ClientSize = new Size(Math.Min(area.Width - 2*unit, unit*34),Math.Min(area.Height - 4*unit,unit*23));
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
                AutoScroll = true, Padding = new Padding(unit) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for (int i=0; i<6; ++i) grid.RowStyles.Add(i == 3 ?
                new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.AutoSize));
            var note = new Label { AutoSize = true, Dock = DockStyle.Fill, Text =
                "只检查当前 Windows 账户。请选一个程序，核对路径后再移除。旧独立版需分别选择。其他预览设置、日志和驱动都会保留。" };
            var help = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = SettingsTheme.Muted, Text =
                "若副本被占用，先退出托盘，按住 Shift 双击便携包中的主程序再清理。手动处理可用 taskschd.msc 核对任务，用 regedit 检查当前用户的 Run 和 StartupApproved\\Run。具体路径见 README.md。" };
            inventory.MinimumSize = new Size(0,unit*4);
            inventory.Margin = new Padding(0,unit/3,0,unit/2);
            programs.Margin = new Padding(0,unit/2,0,unit/2);
            foreach (string name in LoginStartup.CleanupNames)
                programs.Items.Add(name == "UnifiedPeek" ? "UnifiedPeek（三合一）" : name + "（旧独立版）");
            programs.SelectedIndex = 0;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                Margin = new Padding(0,unit/2,0,0), FlowDirection = FlowDirection.RightToLeft, WrapContents = true };
            buttons.Controls.AddRange(new Control[] { close, remove, refresh });
            grid.Controls.Add(note,0,0);
            grid.Controls.Add(programs,0,1);
            grid.Controls.Add(status,0,2);
            grid.Controls.Add(inventory,0,3);
            grid.Controls.Add(help,0,4);
            grid.Controls.Add(buttons,0,5);
            Controls.Add(grid);
            CancelButton = close;
            programs.SelectedIndexChanged += delegate { Check(false); };
            refresh.Click += delegate { Check(false); };
            Shown += delegate { Check(false); };
            remove.Click += delegate {
                if (working || review == null || !review.CanRemove) return;
                string prompt = "确认移除 " + review.Name + " 列出的启动登记、授权和副本？\n\n" +
                    "这会影响本账户使用的同名程序，包括其他路径的旧版本。请先确认不再需要它们的启动设置。";
                if (MessageBox.Show(this,prompt,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes) Check(true);
            };
            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (working && args.CloseReason == CloseReason.UserClosing) args.Cancel = true;
            };
            SettingsTheme.ApplyDialog(this);
        }

        private void Check(bool apply)
        {
            if (working) return;
            SettingsTheme.OnUi(delegate { UpdateList(apply); });
        }

        private async void UpdateList(bool apply)
        {
            working = true;
            programs.Enabled = remove.Enabled = refresh.Enabled = close.Enabled = false;
            status.Text = apply ? "正在移除并复查…" : "正在检查，尚未更改任何项目…";
            string name = LoginStartup.CleanupNames[programs.SelectedIndex];
            string error = null;
            if (apply)
            {
                try { await LoginStartup.RemoveAsync(review); }
                catch (Win32Exception e) { error = e.NativeErrorCode == LoginStartup.CancelledByUser ?
                    "已取消授权，未移除任何项目。" : e.Message; }
                catch (Exception e) { error = e.Message; }
            }
            review = null;
            try
            {
                review = await Task.Run(() => inspect(name));
                if (IsDisposed || Disposing) return;
                bool incomplete = review.CanRemove || review.HasWarnings;
                status.Text = error != null ? "操作未完成，请查看下方复查结果。" :
                    apply ? (incomplete ? "仍有项目未清理，请核对下方列表。" : "已移除并复查。可以从托盘退出了。") :
                    review.CanRemove ? "确认后将移除以下项目" : "检查完成";
                status.ForeColor = error != null || review.HasWarnings ? SettingsTheme.Warning : SettingsTheme.Ink;
                inventory.Text = (error == null ? "" : error + "\r\n\r\n") + review.Summary();
                inventory.Select(0,0);
                inventory.ScrollToCaret();
            }
            catch (Exception e)
            {
                if (IsDisposed || Disposing) return;
                status.Text = "检查未完成";
                inventory.Text = (error == null ? "" : error + "\r\n") + e.Message;
            }
            finally
            {
                working = false;
                if (!IsDisposed && !Disposing)
                {
                    programs.Enabled = refresh.Enabled = close.Enabled = true;
                    remove.Enabled = review != null && review.CanRemove;
                }
            }
        }
    }
}
