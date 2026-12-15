using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfTextBox=System.Windows.Controls.TextBox;

namespace TrackpadForceClick
{
    internal sealed partial class SettingsWindow
    {
        private void SelectAppearance(ThemeMode mode)
        {
            var option=(RadioButton)themeSelector.Controls["Theme"+mode];
            option.Checked=true;
            bool expected=SettingsTheme.Resolve(mode,SettingsTheme.SystemDark());
            if(prefs.Theme!=mode || SettingsTheme.Dark!=expected || BackColor!=SettingsTheme.Canvas ||
                navigation.BackColor!=SettingsTheme.Rail || keyboardSwitch.BackColor!=SettingsTheme.Surface ||
                overview.Controls["SectionTitle"].ForeColor!=SettingsTheme.Ink ||
                compatibility!=null && compatibility.BackColor!=SettingsTheme.Canvas)
                throw new InvalidDataException("Theme did not reach all controls: "+mode);
        }

        private static void CaptureSettings(Form view,string folder,string file)
        {
            if(string.IsNullOrEmpty(folder))return;
            Directory.CreateDirectory(folder);
            using(var bitmap=new Bitmap(view.Width,view.Height))
            {
                view.DrawToBitmap(bitmap,new Rectangle(0,0,view.Width,view.Height));
                using(var small=new Bitmap(bitmap,870,870*view.Height/view.Width))
                    small.Save(Path.Combine(folder,file+".png"));
            }
        }

        internal static void ThemeChecks(string folder)
        {
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls=true;
            if(SettingsTheme.Resolve(ThemeMode.Light,true) || !SettingsTheme.Resolve(ThemeMode.Dark,false) ||
                SettingsTheme.Resolve(ThemeMode.FollowSystem,false) || !SettingsTheme.Resolve(ThemeMode.FollowSystem,true))
                throw new InvalidDataException("System preference not honored");
            using(var window=new SettingsWindow(false,true,new Preferences()))
            {
                window.ShowInTaskbar=false;window.Opacity=0;window.Show();
                window.ShowCompatibility();
                Application.DoEvents();
                foreach(var mode in new[]{ThemeMode.Light,ThemeMode.Dark})
                {
                    window.SelectAppearance(mode);
                    foreach(TabPage page in window.settingsTabs.TabPages)
                    {
                        window.settingsTabs.SelectedTab=page;
                        Application.DoEvents();
                        CaptureSettings(window,folder,mode+"-"+page.Name);
                    }
                    CaptureSettings(window.compatibility,folder,mode+"-Compatibility");
                    if(PointerChecks.Inspect(window)<28)throw new InvalidDataException("Missing hand targets");
                    window.settingsTabs.SelectedIndex=0;
                }
                window.compatibility.Close();
                window.SelectAppearance(ThemeMode.FollowSystem);
                window.SelectAppearance(ThemeMode.Light);
                LocalPreviewChecks.ThemeSmoke(()=>window.SelectAppearance(ThemeMode.Dark),
                    ()=>window.SelectAppearance(ThemeMode.Light),folder);
            }
            Console.WriteLine("Light/dark settings, shared report, system mode and retained preview recoloring passed.");
        }
    }

    internal static partial class LocalPreviewChecks
    {
        internal static void ThemeSmoke(Action dark,Action light,string directory)
        {
            using(var files=new Fixtures())
            {
                var area=Screen.PrimaryScreen.WorkingArea;
                var anchor=new Rectangle(area.Left+32,area.Top+54,52,36);
                var session=Resolve(files.Text,anchor,null,peekExe:"unused-application.exe");
                try
                {
                    var window=WaitForLocalWindow(session);
                    PumpUntil(()=>TextFixtureVisible(window),3500,"theme sample rendered");
                    WaitForExpandedCard(window);
                    Check(session.KeepAfterRelease(),"keep preview open across theme changes");
                    var text=Find<WpfTextBox>(Root(window),x=>x.Text.Contains(Marker));
                    foreach(bool useDark in new[]{true,false,true,false})
                    {
                        if(useDark)dark();else light();
                        Application.DoEvents();
                        Check(!session.IsClosed && session.WindowHandle==window && text.Text.Contains(Marker),"same view after switch");
                        var bg=(SolidColorBrush)text.Background;
                        var fg=(SolidColorBrush)text.Foreground;
                        Check(useDark ? bg.Color.R<80 && fg.Color.R>200 : bg.Color.R>210 && fg.Color.R<80,"live preview color");
                        if(!string.IsNullOrEmpty(directory))
                        {
                            var root=ReplacementCard(window);
                            var image=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
                            var snapshot=new DrawingVisual();
                            using(var dc=snapshot.RenderOpen())
                            {
                                var brush=new VisualBrush(root);
                                dc.DrawRectangle(brush,null,new System.Windows.Rect(0,0,root.ActualWidth,root.ActualHeight));
                            }
                            image.Render(snapshot);
                            var encoder=new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(image));
                            using(var stream=File.Create(Path.Combine(directory,(useDark?"Dark":"Light")+"-Preview.png")))encoder.Save(stream);
                        }
                    }
                }
                finally { session.Close();PeekImageWindow.DismissActive();light(); }
            }
        }
    }
}
