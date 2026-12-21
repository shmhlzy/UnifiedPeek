using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal static class StartupMigrationChecks
    {
        private const string Sid="S-1-5-21-100000-200000-300000-1001";
        private const string Previous=@"D:\工具\UnifiedPeek 旧版\UnifiedPeek.exe";
        private const string Current=@"D:\工具\UnifiedPeek\UnifiedPeek.exe";
        private static int checks;
        private static void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("Migration: "+label);
            checks++;
        }

        private static StartupMigration Fixture()
        {
            var review=new StartupMigration { Package=Current,Payload=new string('b',64) };
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"UnifiedPeek Login Startup",Sid);
            string old=Path.Combine(root,new string('a',64),"UnifiedPeek.exe");
            foreach(var kind in new[]{ElevatedTaskKind.Logon,ElevatedTaskKind.Manual})
            {
                string xml=ElevatedLoginTask.BuildTaskXml(Sid,old,kind,Previous);
                var item=ElevatedLoginTask.DecodeBinding(Sid,kind,xml,Current,Path.Combine(root,review.Payload));
                if(kind==ElevatedTaskKind.Manual)review.Manual=item; else review.Logon=item;
            }
            return review;
        }

        internal static int Run()
        {
            checks=0;
            var review=Fixture();
            var residual = new StartupMigration { Manual = new StartupBinding { IsCurrent = true, Enabled = true } };
            Check(residual.PermissionNotice().Contains("撤销"), "missing preference does not hide a manual authorization");
            residual.Preference = "10";
            Check(residual.PermissionNotice().Contains("撤销"), "ordinary logon and residual authorization");
            residual.Preference = "11";
            Check(residual.PermissionNotice() == "", "manual authorization matches preference");
            residual.Manual.Enabled = false;
            Check(residual.PermissionNotice().Contains("禁用"), "disabled manual task is labelled separately");
            residual.Manual.IsCurrent = false;
            Check(residual.PermissionNotice() == "", "a foreign task belongs to migration");
            residual.Manual = null;
            Check(residual.PermissionNotice().Contains("重新确认"), "preference alone is not saved authorization");
            string digest=review.Digest();
            Check(review.Found && review.Inventory().Contains(Previous) && review.NeedsAdmin(null),"old task discovery");
            var proposed=review.Suggested(null);
            Check(proposed.Logon && proposed.Administrator,"retain both options");
            var saved=new Dictionary<ElevatedTaskKind,string> {
                {ElevatedTaskKind.Logon,Previous},{ElevatedTaskKind.Manual,Previous}
            };
            Action<ElevatedTaskKind,StartupBinding,bool,Stack<Action>> write=(kind,prior,enabled,undo)=>{
                string previousAction=saved[kind];
                saved[kind]=enabled ? Current : null;
                undo.Push(()=>saved[kind]=previousAction);
            };
            bool failed=false;
            try { review.Execute(digest,proposed,write,(options,undo)=>{throw new IOException("config busy");}); }
            catch(IOException){failed=true;}
            Check(failed && saved.Values.All(s=>s==Previous),"late failure restores both");
            review.Execute(digest,proposed,write,delegate{});
            Check(saved[ElevatedTaskKind.Manual]==Current && saved[ElevatedTaskKind.Logon]==null,"only pad task survives migration");
            review.Execute(digest,null,write,delegate{});
            Check(saved.Values.All(s=>s==null),"remove old pair only");
            review.Logon.IsCurrent=true;
            saved[ElevatedTaskKind.Logon]=Current;saved[ElevatedTaskKind.Manual]=Previous;
            review.Execute(review.Digest(),null,write,delegate{});
            Check(saved[ElevatedTaskKind.Logon]==Current && saved[ElevatedTaskKind.Manual]==null,"mixed ownership");
            var samePath=Fixture();
            var executable=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(samePath.Manual.File)),samePath.Payload,"UnifiedPeek.exe");
            var same=ElevatedLoginTask.DecodeBinding(Sid,ElevatedTaskKind.Manual,
                ElevatedLoginTask.BuildTaskXml(Sid,samePath.Manual.File,ElevatedTaskKind.Manual,Current),Current,Path.GetDirectoryName(executable));
            Check(!same.IsCurrent && same.From(Current),"same path new bits");
            samePath.Manual=same;
            failed=false;
            try { samePath.Execute(digest,proposed,write,delegate{}); }catch(IOException){failed=true;}
            Check(failed,"reject changed approval");
            var run=new StartupMigration { Package=Current,Command="\""+Previous+"\" --tray",OtherRun=true };
            Check(run.Found && !run.NeedsAdmin(null) && run.Suggested(null).Logon,"ordinary path can migrate without UAC");
            Check(StartupMigration.CommandPath(run.Command)==Previous,"exact recognized Run");
            foreach(string cmd in new[]{run.Command+" --extra",run.Command.Replace("UnifiedPeek.exe","Else.exe"),
                run.Command.Replace("UnifiedPeek.exe","KeyboardPeek.exe"),"\"UnifiedPeek.exe\" --tray","powershell.exe",null})
                Check(StartupMigration.CommandPath(cmd)==null,"protect foreign command");
            run.Blocked="ambiguous";
            failed=false;
            try {run.Execute(run.Digest(),null,write,delegate{});}catch(IOException){failed=true;}
            Check(failed,"blocked registration");
            var old=Fixture();
            old.Manual.Enabled=false;old.Logon.Enabled=false;
            Check(old.Found && !old.Suggested(null).Administrator && !old.Suggested(null).Logon,"disabled tasks are not auto enabled");
            Console.WriteLine("Manual startup migration: {0} checks passed.",checks);
            return checks;
        }

        internal static void ReadOnly()
        {
            var state=LoginStartup.ReviewMigration();
            Console.WriteLine("Earlier registrations found: {0}. Earlier Run: {1}. Manual: {2}. Logon: {3}.",
                state.Found,state.OtherRun,StartupMigration.Older(state.Manual),StartupMigration.Older(state.Logon));
            if(state.Blocked!=null)throw new InvalidOperationException(state.Blocked);
        }

        internal static void Layout(string dir)
        {
            Application.EnableVisualStyles();
            foreach(int dpi in new[]{96,144,192,240,288})
            using(var font=new Font("Microsoft YaHei UI",13f*dpi/96,GraphicsUnit.Pixel))
            using(var form=new StartupMigrationWindow(font,new Rectangle(0,0,1250*dpi/96,710*dpi/96),Fixture(),null))
            {
                form.Opacity=0;form.ShowInTaskbar=false;form.Show();Application.DoEvents();
                var list=(TextBox)form.Controls.Find("PriorRegistrations",true)[0];
                var move=form.Controls.Find("MigrateStartup",true)[0];
                var remove=form.Controls.Find("RemoveOldStartup",true)[0];
                Check(list.Text.Contains(Previous) && list.Text.Contains(Current) && list.ReadOnly,"expected registration paths");
                Check(move.Enabled && remove.Enabled && move.Right<=move.Parent.ClientSize.Width &&
                    list.Bottom<remove.Parent.Top+remove.Top,"button layout "+dpi);
                if(dir!=null && dpi==144)
                {
                    Directory.CreateDirectory(dir);
                    using(var bmp=new Bitmap(form.Width,form.Height))
                    {
                        form.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                        bmp.Save(Path.Combine(dir,"Migration.png"));
                    }
                }
                form.Close();
            }
            Console.WriteLine("Migration dialog: five font scales passed.");
        }
    }
}
