using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TrackpadForceClick;

namespace KeyboardPeek
{
    internal sealed partial class SettingsForm : UserControl
    {
        private readonly Panel viewport = new Panel { Name = "SettingsViewport", Dock = DockStyle.Fill, AutoScroll = true };
        private readonly PreferenceList content = new PreferenceList("键盘触发预览");
        private readonly FlowLayoutPanel shortcutRow = FlowRow(), modes = FlowRow();
        private readonly KeyCaps caps = new KeyCaps();
        private readonly Label introduction = Label("在资源管理器、桌面、标准文件对话框或 Everything 中选中一项，再按快捷键预览。焦点在搜索框或文件名输入框时，请先转到文件列表。");
        private readonly Label status = Label("");
        private readonly Label keepHint = Label("保留模式下，再按一次同一快捷键即可收起预览。");
        private readonly Button editShortcut = Command("编辑快捷键"), cancelShortcut = Command("取消"), check = Command("检测冲突");
        private readonly SoftButton resetButton = new SoftButton { Name="ResetKeyboard", Destructive=true,
            Text="恢复键盘触发预览的默认设置" };
        private bool syncing;
        private readonly ShortcutBox shortcut;
        private readonly RadioButton hold, keep;
        private readonly CheckBox closeOnFocusLoss;
        private readonly Func<Hotkey, string> probe;
        private readonly Func<Settings, string> save;
        private Settings savedOptions = Settings.Defaults;
        private Font shortcutFont;
        private int layoutDpi;

        internal SettingsForm(Func<Hotkey, string> probe, Func<Settings, string> save)
        {
            this.probe = probe;
            this.save = save;
            AutoScaleMode = AutoScaleMode.None;
            Dock = DockStyle.Fill;
            BackColor = SettingsTheme.Canvas;
            viewport.SizeChanged += delegate { if (layoutDpi > 0) SetContentWidth(viewport.ClientSize.Width); };
            shortcut = new ShortcutBox(ShortcutChanged) { AccessibleName = "预览快捷键" };
            editShortcut.Click += delegate
            {
                SetShortcutEditing(true);
                ShowStatus("按下新的组合键即可应用，按 Esc 取消。", false);
                shortcut.Focus();
                shortcut.SelectAll();
            };
            cancelShortcut.Click += delegate { CancelRecording(); };
            check.Click += delegate { CheckShortcut(); };
            shortcut.TextChanged+=delegate { caps.Text=shortcut.Text; };
            caps.Text=shortcut.Text;
            caps.Click+=delegate { editShortcut.PerformClick(); };
            shortcutRow.Controls.Add(caps);
            shortcutRow.Controls.Add(shortcut);
            shortcutRow.Controls.Add(editShortcut);
            shortcutRow.Controls.Add(cancelShortcut);
            shortcutRow.Controls.Add(check);
            status.AccessibleName = "快捷键状态";

            hold = new ModeButton { Text = "立即收起", AutoSize = false };
            keep = new ModeButton { Text = "保留预览", AutoSize = false };
            modes.Controls.Add(hold);
            modes.Controls.Add(keep);
            closeOnFocusLoss = new PreferenceSwitch { Text = "保留的预览失焦时自动关闭", AutoSize = true };
            keep.CheckedChanged += delegate { if (keep.Checked) ApplyBehavior(); };
            hold.CheckedChanged += delegate { if (hold.Checked) ApplyBehavior(); };
            closeOnFocusLoss.CheckedChanged += delegate { ApplyBehavior(); };

            introduction.ForeColor=keepHint.ForeColor=SettingsTheme.Muted;
            content.Section("预览快捷键");
            content.Group(shortcutRow,status);
            content.Section("松开快捷键后");
            content.Group(modes,closeOnFocusLoss,keepHint);
            content.Plain(introduction);
            var actions=SettingsTheme.Actions(resetButton);
            actions.FlowDirection=FlowDirection.RightToLeft;
            content.Plain(actions);
            viewport.Controls.Add(content);
            resetButton.Click += delegate
            {
                if (!TrySave(Settings.Defaults)) return;
                DisplayOptions(Settings.Defaults);
                ShowStatus("已恢复键盘默认设置。按住 Ctrl + Alt + Space 预览，松开收起。", false);
            };
            Controls.Add(viewport);
            SetShortcutEditing(false);
        }

        private static Label Label(string text)
        {
            return new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = Padding.Empty };
        }

        private static Button Command(string text)
        {
            return new SoftButton { Text = text, Margin = Padding.Empty };
        }

        private static FlowLayoutPanel FlowRow()
        {
            return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData != Keys.Escape) return base.ProcessCmdKey(ref message, keyData);
            if (shortcut.Recording)
            {
                CancelRecording();
            }
            else return base.ProcessCmdKey(ref message, keyData);
            return true;
        }

        internal void ApplyLayoutDpi(int dpi)
        {
            dpi = dpi > 0 ? dpi : 96;
            if (layoutDpi != dpi)
            {
                layoutDpi = dpi;
                ApplyMetrics();
            }
            SetContentWidth(viewport.ClientSize.Width);
        }

        private void ApplyMetrics()
        {
            SuspendLayout();
            var oldShortcut=shortcutFont;
            shortcutFont = new Font("Microsoft YaHei UI", 11F * layoutDpi / 72F, FontStyle.Regular, GraphicsUnit.Pixel);
            shortcut.Font=shortcutFont;
            content.ScaleFor(layoutDpi);
            caps.Height=Dip(36);
            foreach (Button button in new[] { editShortcut, cancelShortcut, check, resetButton })
                button.Margin = new Padding(Dip(6),Dip(3),0,Dip(3));
            hold.Margin=keep.Margin=Padding.Empty;
            ResumeLayout(true);
            if(oldShortcut!=null)oldShortcut.Dispose();
        }

        private void SetContentWidth(int width)
        {
            int inner=Math.Max(Dip(132),width-Dip(86));
            int commands=Math.Max(editShortcut.GetPreferredSize(Size.Empty).Width,cancelShortcut.GetPreferredSize(Size.Empty).Width)+
                check.GetPreferredSize(Size.Empty).Width+Dip(14);
            caps.Width=shortcut.Width=inner-commands>=Dip(172)?inner-commands:inner;
            caps.Margin=Padding.Empty;
            shortcut.Margin=new Padding(0,Dip(4),0,Dip(4));
            hold.Width=keep.Width=Math.Max(1,inner/2);
            hold.Height=keep.Height=Dip(36);
        }

        private int Dip(int value) {return SettingsTheme.Unit(layoutDpi,value);}
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing && shortcutFont!=null) {shortcutFont.Dispose(); shortcutFont=null;}
        }

        private sealed class ModeButton : RadioButton
        {
            internal ModeButton()
            {
                SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer,true);
                Cursor=SystemPointer.Hand;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;g.Clear(SettingsTheme.Surface);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                float d=Height/36f;
                float diameter=19*d;
                var ring=new RectangleF(2*d,(Height-diameter)/2,diameter,diameter);
                using(var p=new Pen(Checked?SettingsTheme.Accent:SettingsTheme.Muted,(Checked?5:1.3f)*d))
                {
                    ring.Inflate(-p.Width/2,-p.Width/2);
                    g.DrawEllipse(p,ring);
                }
                var textBounds = new Rectangle((int)(30*d),0,Math.Max(1,Width-(int)(32*d)),Height);
                TextRenderer.DrawText(g,Text,Font,textBounds,SettingsTheme.Ink,SettingsTheme.Single);
                if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5));
            }
        }

        private sealed class KeyCaps : Control
        {
            internal KeyCaps()
            {
                Cursor=SystemPointer.Hand;
                AccessibleName="当前预览快捷键";
                SetStyle(ControlStyles.ResizeRedraw|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
                TabStop=false;
            }
            protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;g.Clear(SettingsTheme.Surface);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int d=Math.Max(1,Height/12), x=0;
                string[] parts=Text.Split('+');
                int[] widths=Array.ConvertAll(parts, key=>TextRenderer.MeasureText(g,key,Font,Size.Empty,TextFormatFlags.NoPadding).Width+6*d);
                int total=(parts.Length-1)*5*d;
                foreach(int w in widths) total+=w;
                if (total>Width)
                {
                    TextRenderer.DrawText(g,Text,Font,ClientRectangle,SettingsTheme.Ink,SettingsTheme.Single);return;
                }
                for(int i=0;i<parts.Length;i++)
                {
                    if(i!=0)
                    {
                        TextRenderer.DrawText(g,"+",Font,new Rectangle(x,0,5*d,Height),SettingsTheme.Muted,SettingsTheme.Single|TextFormatFlags.HorizontalCenter);
                        x+=5*d;
                    }
                    SettingsTheme.Round(g,new Rectangle(x+1,d,widths[i]-2,Height-2*d),1.2f*d,SettingsTheme.Soft,SettingsTheme.Line);
                    TextRenderer.DrawText(g,parts[i],Font,new Rectangle(x,0,widths[i],Height),SettingsTheme.Ink,SettingsTheme.Single|TextFormatFlags.HorizontalCenter);
                    x+=widths[i];
                }
            }
        }

        internal void LoadOptions(Settings settings, string notice)
        {
            DisplayOptions(settings);
            ShowStatus(notice ?? "点击组合键可更改。所有更改立即生效。", notice != null);
        }

        private void DisplayOptions(Settings settings)
        {
            syncing=true;
            try
            {
                savedOptions = settings;
                SetShortcutEditing(false);
                keep.Checked = settings.Keep;
                hold.Checked = !settings.Keep;
                closeOnFocusLoss.Checked = settings.CloseOnFocusLoss;
                closeOnFocusLoss.Enabled = settings.Keep;
            }
            finally { syncing=false; }
        }

        private void ApplyBehavior()
        {
            if(syncing)return;
            var next=new Settings(savedOptions.Shortcut,keep.Checked,closeOnFocusLoss.Checked);
            if (!TrySave(next))
            {
                DisplayOptions(savedOptions);
                return;
            }
            closeOnFocusLoss.Enabled=next.Keep;
            if (shortcut.Recording) SetShortcutEditing(false);
            ShowStatus(next.Keep ? (next.CloseOnFocusLoss ? "已应用。切换到其他窗口时自动收起。" :
                "已应用。松开快捷键后保留预览。") : "已应用。松开快捷键时立即收起。", false);
        }

        private void CancelRecording()
        {
            SetShortcutEditing(false);
            ShowStatus("已取消快捷键编辑。", false);
            editShortcut.Focus();
        }

        private void SetShortcutEditing(bool editing)
        {
            caps.Visible=!editing;
            shortcut.Visible=editing;
            shortcut.Recording = editing;
            shortcut.TabStop = editing;
            editShortcut.Visible = !editing;
            cancelShortcut.Visible = editing;
            if (layoutDpi > 0) SetContentWidth(viewport.ClientSize.Width);
            if (!editing) shortcut.Shortcut = savedOptions.Shortcut;
        }

        private bool TrySave(Settings candidate)
        {
            string error = save(candidate);
            if (error != null)
            {
                ShowStatus(error, true);
                return false;
            }
            savedOptions = candidate;
            return true;
        }

        private void ShortcutChanged(string error)
        {
            if (error != null) { ShowStatus(error + " 原快捷键未更改。", true); return; }
            if (!TrySave(new Settings(shortcut.Shortcut, savedOptions.Keep, savedOptions.CloseOnFocusLoss)))
            {
                shortcut.Shortcut=savedOptions.Shortcut;
                shortcut.SelectAll();
                return;
            }
            SetShortcutEditing(false);
            ShowStatus("已应用快捷键 " + savedOptions.Shortcut + "。",false);
            editShortcut.Focus();
        }

        private void CheckShortcut()
        {
            string error = probe(shortcut.Shortcut);
            ShowStatus(error ?? shortcut.Shortcut + " 当前可注册。", error != null);
            if (shortcut.Recording) shortcut.Focus();
        }

        private void ShowStatus(string message, bool error)
        {
            status.ForeColor = error ? SettingsTheme.Error : SettingsTheme.Muted;
            status.Text = message;
            if (layoutDpi != 0) SetContentWidth(viewport.ClientSize.Width);
        }

        private sealed class ShortcutBox : TextBox
        {
            private readonly Action<string> recorded;
            private Hotkey current;
            internal bool Recording { get; set; }

            internal ShortcutBox(Action<string> recorded)
            {
                this.recorded = recorded;
                ReadOnly = true;
                ShortcutsEnabled = false;
                BackColor = SettingsTheme.Surface;
            }

            internal Hotkey Shortcut
            {
                get { return current; }
                set { current = value; Text = value.ToString(); SelectionLength = 0; }
            }

            protected override bool ProcessCmdKey(ref Message message, Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if (!Recording || keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab) ||
                    keyData == Keys.Escape || keyData == Keys.Enter)
                    return base.ProcessCmdKey(ref message, keyData);
                if (Hotkey.IsModifier(key)) return true;
                var candidate = Hotkey.FromKeyData(keyData);
                string error = candidate.ValidationError;
                if(error==null)Shortcut = candidate;
                recorded(error);
                return true;
            }
        }
    }
}
