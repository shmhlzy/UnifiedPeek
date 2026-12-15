using System;
using System.Drawing;
using System.IO;
using System.Windows.Automation;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using Screen = System.Windows.Forms.Screen;

namespace TrackpadForceClick
{
    internal static partial class LocalPreviewChecks
    {
        internal static void RetainedActions()
        {
            using(var files=new Fixtures())
            {
                var area=Screen.PrimaryScreen.WorkingArea;
                var anchor=new Rectangle(area.Left+60,area.Top+68,48,40);
                string installed=Preview.PeekPath();
                Console.WriteLine("Detected Peek for this process: {0}",!string.IsNullOrEmpty(installed));
                foreach(bool keyboard in new[]{false,true})
                foreach(int mode in new[]{0,1,2})
                {
                    string file=mode==2 ? files.Binary : files.Media;
                    string exe=mode==1 ? null : installed??Path.Combine(Path.GetTempPath(),"unused-preview-command.exe");
                    var target=new PreviewTarget { KeyboardSelection=keyboard, ImageAnchor=anchor, Point=anchor.Location,
                        ResolvedItem=ShellPreviewItem.FromNames(Path.GetFileName(file), file, file) };
                    var prep=new PreviewPreparation(target,false,
                        delegate(PreviewTarget t,AutomationElement e,out SelectionIssue issue){issue=SelectionIssue.None;return file;},
                        delegate{return true;});
                    var session=PreviewSession.Resolve(target,prep,exe,null,null);
                    try
                    {
                        IntPtr view=WaitForLocalWindow(session);
                        if(keyboard)Check(session.KeepAfterRelease(),"keyboard retention");
                        PumpUntil(()=>Find<TextBlock>(Root(view),x=>x.Text=="9 字节")!=null,4800,"details displayed");
                        var action=Find<Button>(Root(view),x=>x.Name=="OpenInPeekButton");
                        Check(action!=null,"Peek action exists");
                        if(!keyboard)
                        {
                            Check(!action.IsVisible,"hidden while held");
                            Check(session.KeepAfterRelease(),"pad retention");
                        }
                        if(mode!=1) PumpUntil(()=>action.IsVisible,1500,"available after release");
                        else Check(!action.IsVisible,"no action without Peek");
                        Console.WriteLine("{0} | {1} | Peek={2} | visible={3} | {4}",
                            keyboard?"keyboard":"trackpad",Path.GetFileName(file),exe!=null,action.IsVisible,action.Content);
                    }
                    finally{session.Close();PeekImageWindow.DismissActive();}
                }
            }
        }
    }
}
