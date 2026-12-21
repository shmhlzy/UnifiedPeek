using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed class StartupMigrationWindow : Form
    {
        private readonly StartupMigration review;
        private readonly CheckBox logon=new CheckBox { Text="登录后自动启动",AutoSize=true };
        private readonly CheckBox admin=new CheckBox { Text="仅提升妙控板按压识别与振动权限",AutoSize=true };
        private readonly SoftButton migrate=new SoftButton { Text="迁移到当前包",Primary=true,Name="MigrateStartup" };
        private readonly SoftButton remove=new SoftButton { Text="只移除旧登记",Destructive=true,Name="RemoveOldStartup" };
        private readonly SoftButton cancel=new SoftButton { Text="取消",DialogResult=DialogResult.Cancel };
        private bool busy;
        internal string Result;

        internal StartupMigrationWindow(Font font,Rectangle area,StartupMigration review,StartupOptions requested)
        {
            this.review=review;
            Text="旧版启动项与管理员授权";
            AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.CenterParent; ShowInTaskbar=false;
            MaximizeBox=MinimizeBox=false;
            Font=font; ForeColor=SettingsTheme.Ink; BackColor=SettingsTheme.Canvas;
            Icon=SurfacePenPeek.AppIcon.Window;
            int u=font.Height;
            MinimumSize=new Size(Math.Min(area.Width,25*u),Math.Min(area.Height,19*u));
            ClientSize=new Size(Math.Min(area.Width-u*2,36*u),Math.Min(area.Height-u*4,24*u));
            var table=new TableLayoutPanel { Dock=DockStyle.Fill,AutoScroll=true,ColumnCount=1,RowCount=6,Padding=new Padding(u) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<6;i++)table.RowStyles.Add(i==1 ? new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            var title=new Label { Dock=DockStyle.Fill,AutoSize=true,ForeColor=SettingsTheme.Accent,
                Text="检测到当前 Windows 账户有其他版本的启动登记" };
            var inventory=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,TabStop=false,
                Name="PriorRegistrations",Dock=DockStyle.Fill,MinimumSize=new Size(0,u*4),
                Text=review.Inventory()+"\r\n\r\n当前包\r\n    "+review.Package,Margin=new Padding(3,u/2,3,u/2) };
            var caption=new Label { Dock=DockStyle.Fill,AutoSize=true,Text="迁移后，当前包使用以下启动设置" };
            var choices=SettingsTheme.Actions(logon,admin);
            choices.Margin=new Padding(0,u/3,0,u/2);
            var initial=review.Suggested(requested);
            logon.Checked=initial.Logon;admin.Checked=initial.Administrator;
            var info=new Label { Dock=DockStyle.Fill,AutoSize=true,ForeColor=SettingsTheme.Muted,
                Text="迁移会按上面的选项重新登记，涉及管理员权限时可能需要 Windows 确认。只移除旧登记会保留当前包已有的任务。两种操作都不会删除旧文件夹、历史副本或其他工具的启动项。" };
            var actions=new FlowLayoutPanel { Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,
                Margin=new Padding(0,u/2,0,0),WrapContents=true };
            actions.Controls.AddRange(new Control[]{cancel,migrate,remove});
            table.Controls.Add(title,0,0);table.Controls.Add(inventory,0,1);table.Controls.Add(caption,0,2);
            table.Controls.Add(choices,0,3);table.Controls.Add(info,0,4);table.Controls.Add(actions,0,5);
            Controls.Add(table);
            CancelButton=cancel;
            FormClosing+=delegate(object sender,FormClosingEventArgs e) { if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true; };
            logon.CheckedChanged+=delegate { EnableActions(); };
            admin.CheckedChanged+=delegate { EnableActions(); };
            migrate.Click+=delegate { SettingsTheme.OnUi(()=>Apply(new StartupOptions(logon.Checked,admin.Checked))); };
            remove.Click+=delegate {
                if(MessageBox.Show(this,"确认只移除上面列出的旧版登录命令和管理员计划任务？\n当前包不会因此获得管理员授权。",
                    Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                    SettingsTheme.OnUi(()=>Apply(null));
            };
            EnableActions();
            SettingsTheme.ApplyDialog(this);
        }

        private void EnableActions()
        {
            cancel.Enabled=!busy;
            admin.Enabled=logon.Enabled=remove.Enabled=!busy && review.Found && review.Blocked==null;
            migrate.Enabled=remove.Enabled && (logon.Checked || admin.Checked);
        }

        private async void Apply(StartupOptions desired)
        {
            if(busy)return;
            busy=true;EnableActions();
            var icon=MessageBoxIcon.Information;
            try
            {
                await LoginStartup.TransferAsync(review,desired);
                Result=desired==null ? "已移除旧版启动登记，旧文件和其他应用未改动。" :
                    "已迁移并核对启动设置。文件预览始终使用普通权限。";
            }
            catch(Win32Exception e)
            {
                if (e.NativeErrorCode!=LoginStartup.CancelledByUser) icon=MessageBoxIcon.Warning;
                Result=e.NativeErrorCode==LoginStartup.CancelledByUser ? "已取消授权，启动登记保持不变。" : "启动登记更新失败。"+e.Message;
            }
            catch(Exception e){ icon=MessageBoxIcon.Warning; Result="启动登记更新失败。"+e.Message; }
            finally {busy=false;}
            if(!IsDisposed)
            {
                MessageBox.Show(this,Result,Text,MessageBoxButtons.OK,icon);
                Close();
            }
        }

        internal static string Review(Form owner,StartupMigration state,StartupOptions requested)
        {
            if(state.Blocked!=null || !state.Found)
            {
                MessageBox.Show(owner,state.Blocked ?? "当前账户没有需要处理的其他版本启动项或管理员任务。",
                    "旧版启动项",MessageBoxButtons.OK,state.Blocked!=null ? MessageBoxIcon.Warning:MessageBoxIcon.Information);
                return null;
            }
            using(var window=new StartupMigrationWindow(owner.Font,Screen.FromControl(owner).WorkingArea,state,requested))
            {
                window.ShowDialog(owner);
                return window.Result;
            }
        }
    }

    internal sealed partial class SettingsWindow
    {
        private readonly SoftButton priorStartup=new SoftButton { Text="处理旧版启动项…",Name="ReviewOldStartup" };
        private readonly Label transferNotice=SettingsTheme.Note("");
        private int reviewGeneration;
        private bool updatingStartup;

        private bool BeginStartupChange()
        {
            if (updatingStartup || layoutOnly || exit || IsDisposed || Disposing) return false;
            updatingStartup=true; ++reviewGeneration;
            priorStartup.Enabled=cleanupStartup.Enabled=startup.Enabled=startAsAdministrator.Enabled=false;
            return true;
        }

        private void EndStartupChange()
        {
            updatingStartup=false;
            if (exit || IsDisposed || Disposing) return;
            priorStartup.Enabled=cleanupStartup.Enabled=true;
            SyncStartupOptions();
            DetectOldStartup();
        }

        private async void DetectOldStartup()
        {
            if(updatingStartup || layoutOnly || exit || !Visible)return;
            int generation=++reviewGeneration;
            var review=await Task.Run(()=>LoginStartup.ReviewMigration());
            if(updatingStartup || generation!=reviewGeneration || IsDisposed || Disposing || exit)return;
            transferNotice.Text=review.Blocked ?? (review.Found ?
                "旧版 UnifiedPeek 仍有启动登记。请点「处理旧版启动项」迁移到当前包，或只移除旧登记。" : review.PermissionNotice());
            transferNotice.Visible=transferNotice.Text.Length>0;
            // A background inventory must never change the active grant.
            priorStartup.Primary=review.Found && review.Blocked==null;
            priorStartup.Invalidate();
        }

        private async void OpenOldStartup()
        {
            if (!BeginStartupChange()) return;
            try
            {
                var review=await Task.Run(()=>LoginStartup.ReviewMigration());
                if(IsDisposed || Disposing)return;
                var result=StartupMigrationWindow.Review(this,review,null);
                ReadStartup();
                if(result!=null)Report(result);
            }
            finally { EndStartupChange(); }
        }
    }
}
