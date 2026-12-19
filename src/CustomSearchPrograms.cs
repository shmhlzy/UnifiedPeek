using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    // The immutable array doubles as the identity of the current configuration.
    // Replacing it invalidates cached keyboard lookups, even after clearing.
    internal static class CustomSearchPrograms
    {
        internal static string SettingsPath { get { return PortableData.CustomSearch; } }
        private static volatile string[] current = new string[0];
        private static string loadError;

        internal static object Identity { get { return current; } }
        internal static bool HasEntries { get { return current.Length != 0; } }
        internal static int Count { get { return current.Length; } }

        internal static bool MatchesExecutable(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                Array.Exists(current, entry => string.Equals(entry, name, StringComparison.OrdinalIgnoreCase));
        }

        internal static string[] Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in text.Split(new[] { '\r','\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = line.Trim();
                if (name.Length == 0) continue;
                if (name.Length > 255 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    name.Substring(0, name.Length - 4).Trim(' ','.').Length == 0)
                    throw new FormatException("请每行填写一个以 .exe 结尾的文件名，不要带路径、引号或通配符。");
                if (seen.Add(name)) names.Add(name);
                if (names.Count > 32) throw new FormatException("最多可以添加 32 个程序。");
            }
            return names.ToArray();
        }

        internal static string[] ReadFile(string file)
        {
            SettingsFile.VerifyPath(file);
            try
            {
                // Preserve the missing-file default without treating access failures as an empty list.
                File.GetAttributes(file);
                using (var stream = SettingsFile.ReadBounded(file,32768))
                {
                    if (stream == null) throw new FormatException("程序名单文件过大。");
                    using (var reader = new StreamReader(stream, new UTF8Encoding(false,true)))
                        return Parse(reader.ReadToEnd());
                }
            }
            catch (FileNotFoundException) { return new string[0]; }
            catch (DirectoryNotFoundException) { return new string[0]; }
        }

        internal static void Load()
        {
            try { current = ReadFile(SettingsPath); loadError = null; }
            catch (Exception ex)
            {
                current = new string[0];
                loadError = "未能读取自定义名单，本次暂不使用。请检查后重新保存。\n" + ex.Message;
            }
        }

        internal static string[] SaveFile(string file, string text)
        {
            string[] names = Parse(text);
            if (Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine,names)) + 2 > 32768)
                throw new FormatException("程序名单文件过大。");
            SettingsFile.WriteLines(file, names);
            return names;
        }

        internal static void Save(string text)
        {
            // Do not replace the working list if validation or the disk write fails.
            current = SaveFile(SettingsPath, text);
            loadError = null;
        }

        internal static Form CreateEditor(Font font, Rectangle area, Action<string> save)
        {
            var form = new Form { BackColor=SettingsTheme.Canvas, ForeColor=SettingsTheme.Ink,
                Text = "自定义搜索程序", StartPosition = FormStartPosition.CenterParent,
                AutoScaleMode = AutoScaleMode.None, Font = font, ShowInTaskbar = false,
                MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.Sizable
            };
            int unit = font.Height;
            form.MinimumSize = new Size(Math.Min(area.Width,unit * 20), Math.Min(area.Height,unit * 15));
            form.ClientSize = new Size(Math.Min(area.Width-unit*2, unit*30),Math.Min(area.Height-unit*4,unit*18));
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(unit),
                ColumnCount = 1, RowCount = 3, AutoScroll = true };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note = new Label { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0,0,0,unit/2),
                Text = "Everything 默认可用，无需添加。其他基于 Everything 的搜索程序须手动添加，且结果列表需能提供完整文件路径。\n\n在任务管理器的“详细信息”中核对程序名。每行填写一个完整的 .exe 文件名，不含路径，不区分大小写。清空并保存后只保留 Everything。" };
            var editor = new TextBox { Name = "ExecutableNames", AccessibleName = "搜索程序文件名", Multiline = true,
                Dock = DockStyle.Fill, WordWrap = false, AcceptsReturn = true, MaxLength = 16384,
                ScrollBars = ScrollBars.Both, Lines = current, Margin = Padding.Empty, TabIndex = 0 };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true, WrapContents = true, Margin = new Padding(0,unit/2,0,0), TabIndex = 1 };
            var cancel = new SoftButton { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            var apply = new SoftButton { Primary=true, Name = "SaveNames", Text = "保存", AutoSize = true };
            var reset = new SoftButton { Name = "ClearNames", Text = "清空名单", AutoSize = true };
            reset.Click += delegate { editor.Clear(); editor.Focus(); };
            apply.Click += delegate {
                try { save(editor.Text); form.DialogResult = DialogResult.OK; }
                catch (Exception ex)
                {
                    MessageBox.Show(form,ex.Message,"无法保存搜索程序名单",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    editor.Focus();
                }
            };
            buttons.Controls.AddRange(new Control[] { cancel,apply,reset });
            layout.Controls.Add(note,0,0);
            layout.Controls.Add(editor,0,1);
            layout.Controls.Add(buttons,0,2);
            form.Controls.Add(layout);
            form.CancelButton = cancel;
            SettingsTheme.ApplyDialog(form);
            return form;
        }

        internal static void Edit(Form owner)
        {
            if (loadError != null) MessageBox.Show(owner,loadError,"自定义搜索程序",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            using (var form = CreateEditor(owner.Font, Screen.FromControl(owner).WorkingArea, Save))
                form.ShowDialog(owner);
        }
    }
}
