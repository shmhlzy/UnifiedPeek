using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using TrackpadForceClick;
using Timer = System.Windows.Forms.Timer;

namespace SurfacePenPeek
{
    internal sealed partial class SettingsPanel : Form, IMessageFilter
    {
        private readonly PreviewCoordinator previews;
        private bool listening;
        private readonly HoverSettings settings;
        private readonly HoverDwell dwell;
        private readonly PreviewCloseTracker closeTracker = new PreviewCloseTracker();
        private readonly PenHaptics haptics = new PenHaptics();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Timer hoverTimer = new Timer { Interval = 15 };
        private readonly Timer statusTimer = new Timer { Interval = 250 };
        private readonly Timer saveTimer = new Timer { Interval = 350 };
        private readonly Label inputStatus = new Label(), previewStatus = new Label(), hapticStatus = new Label();
        private readonly NumericUpDown delay = new NumericEditor();
        private readonly PreferenceList list = new PreferenceList("手写笔悬停预览");
        private readonly DeviceLine penLine = new DeviceLine(Symbol.Pen) { Name="PenDevice",Text="笔输入" };
        private readonly Button rescan = new SoftButton { Text="重新检测",Name="RescanPen" };
        private Control threshold, openingStrength, closingStrength;
        private Control[] dismiss;
        private bool requested, occupied, example, bluetoothPen;
        private System.Threading.Tasks.Task<bool> scanning;
        private int nextScan;
        private bool discardScan;

        private readonly Button check = new SoftButton { Text = "兼容性检查…", AutoSize = true };
        private readonly CheckBox feedback = new PreferenceSwitch {Name="PenFeedback"};
        private PenInput input;
        internal event Action CompatibilityRequested;
        internal PenInput CurrentInput { get { return Listening ? input : null; } }
        private PenSample lastSample;
        private Point? position;
        private System.Windows.Rect closedByPen = System.Windows.Rect.Empty;
        private HoverRequest pending, shown;
        private bool retained, exiting, dirty, disposed;

        internal SettingsPanel(PreviewCoordinator previews)
        {
            this.previews = previews;
            previews.ExplicitRequested += StopDwell;
            settings = HoverSettings.Load(HoverSettings.SettingsFile);
            dwell = new HoverDwell(settings.Delay);
            BuildPanel();

            hoverTimer.Tick += (sender, args) => CheckDwell();
            statusTimer.Tick += delegate { UpdateHapticStatus(); };
            saveTimer.Tick += delegate { SaveSettings(); };
            VisibleChanged += delegate {
                statusTimer.Enabled = Visible && !exiting;
                if (Visible) { nextScan=Environment.TickCount; UpdateHapticStatus(); }
            };
        }

        internal bool Listening { get { return listening && input != null; } }
        internal string InputStatus { get { return inputStatus.Text; } }

        internal void SetListening(bool enabled)
        {
            if (enabled == listening && (!enabled || input != null))
            {
                if (!enabled) inputStatus.Text = "笔输入未启动";
                return;
            }
            listening = enabled;
            if (enabled)
            {
                StartInput();
                if (input == null) { listening = false; return; }
                haptics.Enabled = listening && settings.Haptics;
                if (haptics.IsAvailable) Application.AddMessageFilter(this);
                previewStatus.Text = "将笔尖悬停在文件上方，无需选中或接触屏幕。";
            }
            else
            {
                Application.RemoveMessageFilter(this);
                ResetHover(false);
                if (input != null) { input.Dispose(); input = null; }
                haptics.Enabled = false;
                haptics.ForgetPointer();
                bluetoothPen=false; discardScan=true;
                inputStatus.Text = "笔输入已关闭，可在「常规设置与权限」中启用";
            }
            rescan.Enabled = Listening;
        }

        private void StopDwell()
        {
            hoverTimer.Stop();
            dwell.Reset();
            position = null;
        }

        private void BuildPanel()
        {
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            Dock = DockStyle.Fill;
            AutoScaleMode = AutoScaleMode.None;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(544, 689);
            BackColor = SettingsTheme.Canvas;
            var scroll = new Panel { Dock=DockStyle.Fill,AutoScroll=true };
            Controls.Add(scroll);scroll.Controls.Add(list);
            check.Name="CheckCompatibility";
            check.Click += delegate {
                var open = CompatibilityRequested;
                if (open != null) open();
            };
            rescan.Click += delegate {
                if (input!=null) input.Rescan();
                nextScan=Environment.TickCount;
                UpdateHapticStatus();
            };
            list.Group(penLine,SettingsTheme.Actions(check,rescan));
            delay.AccessibleName = "悬停触发时间（毫秒）";
            delay.Name="HoverDelay";
            delay.Minimum=HoverSettings.MinimumDelay;delay.Maximum=HoverSettings.MaximumDelay;
            delay.Increment=25;delay.Value=settings.Delay;
            threshold=SettingsTheme.Actions(NewLabel("悬停触发时间"), delay, NewLabel("毫秒"));
            list.Section("触发方式");
            list.Group(threshold,previewStatus);
            var focusDismissal = new PreferenceSwitch { Text = "保留的预览失去焦点时收起",
                AccessibleDescription = "保留后切换窗口或再次点击预览窗外时收起", Checked = settings.CloseRetainedOnFocusLoss };
            focusDismissal.CheckedChanged += delegate
            {
                settings.CloseRetainedOnFocusLoss = focusDismissal.Checked;
                if (retained && shown != null) shown.Session.SetCloseOnFocusLoss(settings.CloseRetainedOnFocusLoss);
                QueueSave();
            };
            dismiss = new Control[] {
                DismissOption("笔抬出屏幕感应范围", CloseTrigger.Lift),
                DismissOption("笔尖接触屏幕", CloseTrigger.Touch),
                DismissOption("笔尖移出原文件或图标", CloseTrigger.MoveAway),focusDismissal };
            list.Section("自动收起");
            list.Group(dismiss);
            feedback.Text = "预览弹出和收起时振动";
            feedback.Checked = settings.Haptics;
            openingStrength = StrengthRow(true);
            closingStrength = StrengthRow(false);
            list.Section("触感反馈");
            list.Group(feedback,hapticStatus,openingStrength,closingStrength);
            inputStatus.Text = "笔输入未启动";
            previewStatus.Text = "将笔尖悬停在文件上方，无需选中或接触屏幕。";
            previewStatus.ForeColor=hapticStatus.ForeColor=SettingsTheme.Muted;
            previewStatus.UseMnemonic=hapticStatus.UseMnemonic=false;

            delay.ValueChanged += delegate
            {
                settings.Delay = Decimal.ToInt32(delay.Value);
                CancelPending();
                hoverTimer.Stop();
                dwell.SetDelay(settings.Delay);
                QueueSave();
            };
            feedback.CheckedChanged += delegate
            {
                settings.Haptics = feedback.Checked;
                haptics.Enabled = listening && settings.Haptics;
                UpdateHapticStatus();
                QueueSave();
            };
        }

        internal void ApplyLayoutDpi(int dpi)
        {
            list.ScaleFor(dpi);
            foreach (Control row in new[] {threshold,openingStrength,closingStrength})
            foreach (Control item in row.Controls)
            {
                var number=item as NumericUpDown;
                if (number!=null) number.Width=SettingsTheme.Unit(dpi,86);
                item.Margin=new Padding(0,SettingsTheme.Unit(dpi,item is Label ? 5 : item is Button ? 0 : 2),SettingsTheme.Unit(dpi,9),0);
            }
        }

        private CheckBox DismissOption(string text, CloseTrigger trigger)
        {
            var option = new PreferenceSwitch { Text = text, AutoSize = true, Checked = (settings.AutoClose & trigger) != 0 };
            option.CheckedChanged += delegate
            {
                if (option.Checked) settings.AutoClose |= trigger;
                else settings.AutoClose &= ~trigger;
                QueueSave();
            };
            return option;
        }

        private Control StrengthRow(bool opening)
        {
            string caption = opening ? "弹出力度" : "收起力度";
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Enabled = settings.Haptics };
            var label = NewLabel(caption);
            label.Margin = new Padding(0, 6, 8, 0);
            var value = new NumericEditor {
                AccessibleName = caption + "（百分比）", Minimum = 0, Maximum = HoverSettings.MaximumStrength,
                Value = opening ? settings.OpeningStrength : settings.ClosingStrength, Width = 63, Margin = new Padding(0, 2, 5, 0)
            };
            value.ValueChanged += delegate
            {
                if (opening) settings.OpeningStrength = (int)value.Value;
                else settings.ClosingStrength = (int)value.Value;
                QueueSave();
            };
            var unit = NewLabel("%");
            unit.Margin = new Padding(0, 6, 10, 0);
            var test = new PenHapticButton(haptics) { Text = "试振", AccessibleName = "试振" + caption, AutoSize = true };
            test.Click += delegate
            {
                if (!Listening) { previewStatus.Text = "请先在「常规设置与权限」中启用手写笔"; return; }
                haptics.Pulse(opening, (int)value.Value, true);
                UpdateHapticStatus();
            };
            row.Controls.AddRange(new Control[] { label, value, unit, test });
            return row;
        }

        private static Label NewLabel(string text) { return new EditorCaption { Text = text, AutoSize = true }; }
        private void StartInput()
        {
            try { input = new PenInput(OnPen, message => inputStatus.Text = "笔输入  " + message,
                keepRetained => {
                    ResetHover(false,keepRetained);
                    haptics.ForgetPointer();
                    nextScan=Environment.TickCount;
                }); }
            catch (System.ComponentModel.Win32Exception e) { inputStatus.Text = "笔输入初始化失败。错误码 " + e.NativeErrorCode; }
        }

        private void OnPen(PenSample sample)
        {
            if (!listening || exiting) return;
            bool? inside = null;
            bool mayPreviewBehind = false;
            if (shown != null && shown.Session.IsClosed) SessionClosed(shown);
            if (shown != null && !retained && sample.InRange && sample.ButtonOrEraser) CloseShown();
            if (shown != null)
            {
                bool overPreview = false;
                bool? overSource = null;
                if (sample.InRange && sample.HasPosition)
                {
                    overPreview = retained && shown.Session.ContainsInteractionPoint(sample.Position);
                    bool moved = !lastSample.HasPosition || sample.Position != lastSample.Position;
                    overSource = !retained && moved ? shown.Session.HoverContains(sample.Position) :
                        shown.Session.HoverItemContains(sample.Position);
                    inside = overPreview || overSource.Value;
                    mayPreviewBehind = overPreview && !overSource.Value && shown.Session.RetainedHoverLocalWindowHandle != IntPtr.Zero;
                }
                // The retained preview has usable controls, including the manual Peek button.
                var events = closeTracker.Observe(sample, overSource, overPreview);
                var closingEvents = settings.AutoClose & events;
                if (closingEvents != CloseTrigger.None)
                {
                    if ((closingEvents & CloseTrigger.Touch) != 0 && inside != false)
                        closedByPen = shown.Session.HoverItemBounds;
                    CloseShown();
                }
                else if (events != CloseTrigger.None && !retained) RetainShown(events, sample);
                else if (!retained && inside == true) shown.Position.Move(sample.Position);
            }

            if (!sample.InRange || (sample.HasPosition && !closedByPen.Contains(sample.Position.X, sample.Position.Y)))
                closedByPen = System.Windows.Rect.Empty;
            lastSample = sample;
            position = sample.CanHover && closedByPen.IsEmpty && (shown == null || inside != true || mayPreviewBehind)
                ? (Point?)sample.Position : null;
            if (!previews.CanHover) { StopDwell(); return; }
            if (dwell.Track(position, clock.ElapsedMilliseconds, pending != null)) CancelPending();
            if (pending != null && position.HasValue) pending.Position.Move(position.Value);
            if (dwell.IsWaiting && !hoverTimer.Enabled) Preview.WarmPickerDialog(Native.GetForegroundWindow());
            hoverTimer.Enabled = dwell.IsWaiting;
        }

        private void CheckDwell()
        {
            if (!position.HasValue || !dwell.TryTrigger(clock.ElapsedMilliseconds)) return;
            hoverTimer.Stop();
            Point point = position.Value;
            IntPtr covering = IntPtr.Zero, retainedList = IntPtr.Zero;
            if (retained && shown != null)
            {
                covering = shown.Session.RetainedHoverLocalWindowHandle;
                retainedList = shown.Session.RetainedHoverListWindowHandle;
                if (shown.Session.ContainsInteractionPoint(point))
                {
                    if (!PeekImageWindow.CanPreviewBehind(covering, point)) return;
                }
            }
            var ticket = previews.Begin(PreviewInput.Pen);
            if (ticket == null) { StopDwell(); return; }
            var request = new HoverRequest(point);
            pending = request;
            request.Session = ticket.Open(present => Preview.OpenHover(point, request.Position.Read, message =>
            {
                if (pending == request || shown == request) previewStatus.Text = message;
            }, delegate
            {
                if (!ticket.Active || pending != request) return;
                pending = null;
                // When opening succeeds, the shared renderer has already started the old card's shrink animation.
                CloseShown(false);
                shown = request;
                retained = false;
                closeTracker.Begin(lastSample);
                dwell.Reset();
                haptics.Pulse(true, settings.OpeningStrength);
            }, present, coveringRetainedWindow: covering, retainedListWindow: retainedList));
            if (request.Session == null)
            {
                PendingClosed(request);
                if (shown == null) previewStatus.Text = "等待悬停于文件或文件夹";
            }
            else if (request.Session.IsClosed) SessionClosed(request);
            else
            {
                request.Session.Closed += () => SessionClosed(request);
                if (pending == request && shown == null) previewStatus.Text = "正在定位悬停项目";
            }
        }

        private void SessionClosed(HoverRequest request)
        {
            if (shown == request)
            {
                CloseShown(false);
                if (pending == null) previewStatus.Text = "预览已收起";
            }
            else PendingClosed(request);
        }

        private void PendingClosed(HoverRequest request)
        {
            if (pending != request) return;
            pending = null;
            request.Position.End();
            if (!previews.CanHover) { StopDwell(); return; }
            dwell.Track(position, clock.ElapsedMilliseconds);
            hoverTimer.Enabled = dwell.IsWaiting;
        }

        private void RetainShown(CloseTrigger events, PenSample sample)
        {
            var request = shown;
            Point? retentionPress = null;
            if ((events & CloseTrigger.Touch) != 0)
            {
                if (sample.HasPosition) retentionPress = sample.Position;
                else if (lastSample.HasPosition) retentionPress = lastSample.Position;
            }
            retained = request.Session.TryKeepAfterHover(manual =>
            {
                if (shown != request) return;
                if (manual && lastSample.InRange && lastSample.HasPosition &&
                    request.Session.HoverItemBounds.Contains(lastSample.Position.X, lastSample.Position.Y))
                    closedByPen = request.Session.HoverItemBounds;
                CloseShown();
            }, settings.CloseRetainedOnFocusLoss, retentionPress);
            if (retained) previewStatus.Text = "预览已保留，可用窗口右上角关闭";
            else CloseShown();
        }

        private void CancelPending()
        {
            var request = pending;
            pending = null;
            EndRequest(request);
        }

        private void CloseShown(bool notify = true)
        {
            var request = shown;
            if (request == null) return;
            shown = null;
            retained = false;
            EndRequest(request);
            if (!notify) return;
            previewStatus.Text = "预览已收起";
            if (!exiting) haptics.Pulse(false, settings.ClosingStrength);
        }

        private static void EndRequest(HoverRequest request)
        {
            if (request == null) return;
            request.Position.End();
            if (request.Session != null) request.Session.Close();
        }

        private void ResetHover(bool notify = true, bool keepRetained = false)
        {
            hoverTimer.Stop();
            dwell.Reset();
            lastSample = default(PenSample);
            position = null;
            closedByPen = System.Windows.Rect.Empty;
            closeTracker.Reset();
            CancelPending();
            if (keepRetained && retained) return;
            CloseShown(notify);
            if (!notify) previewStatus.Text = !listening ? "已暂停悬停预览" : "等待笔尖悬停";
        }

        private sealed class HoverRequest
        {
            internal readonly HoverPosition Position;
            internal PreviewSession Session;
            internal HoverRequest(Point point) { Position = new HoverPosition(point); }
        }

        internal void SetRequested(bool on, bool blocked)
        {
            requested=on; occupied=blocked;
            nextScan=Environment.TickCount;
            UpdateHapticStatus();
        }

        private PenDigitizerAvailability exampleInput;
        internal void ShowExample(PenDigitizerAvailability device = PenDigitizerAvailability.Present)
        {
            exampleInput=device;
            example=true;
            requested=true;
            UpdateHapticStatus();
        }

        private PenDigitizerAvailability Availability
        {
            get { return example ? exampleInput :
                input==null ? PenDigitizerAvailability.Unavailable : input.Compatibility.Digitizer; }
        }
        private bool CanConfigure
        {
            get { return (example || Listening) && ((Listening && input.ReceivedCoordinates) ||
                Availability==PenDigitizerAvailability.Present || Availability==PenDigitizerAvailability.Unavailable); }
        }

        internal string Summary
        {
            get
            {
                if(!requested)return "已关闭";
                if(occupied)return "等待独立版退出，随后自动启用";
                if(!example && !Listening)return InputStatus;
                if(!CanConfigure)return Availability==PenDigitizerAvailability.ExternalOnly ?
                    "仅检测到外置数位板，需要内置笔输入" : "未检测到内置笔输入，等待设备";
                if (example) return "已识别内置笔输入，等待悬停";
                if (input.ReceivedCoordinates) return InputStatus;
                if (input.Compatibility.RawPacketsSeen) return InputStatus;
                return Availability==PenDigitizerAvailability.Present ? "已识别内置笔输入，等待悬停" : "暂无法确认设备，等待笔输入";
            }
        }

        private void UpdateHapticStatus()
        {
            if (exiting || disposed)return;
            bool editable=CanConfigure;
            bool received=Listening && input.ReceivedCoordinates;
            bool unknown=Availability==PenDigitizerAvailability.Unavailable;
            bool external=Availability==PenDigitizerAvailability.ExternalOnly;
            rescan.Enabled=Listening || example;
            threshold.Enabled=editable;
            previewStatus.Visible=editable;
            foreach(var option in dismiss)option.Enabled=editable;
            penLine.Text=external && !editable ? "外置数位板" : "手写笔";
            penLine.State=!requested ? "已关闭" : occupied ? "等待接管" : !Listening && !example ? "未启动" :
                !editable ? (external ? "仅外置" : "未检测到") : received ? "已收到输入" : unknown ? "待确认" : "等待悬停";
            penLine.Tone=received?SettingsTheme.Good:!editable && requested ? SettingsTheme.Warning : SettingsTheme.Muted;
            penLine.Description=!requested ? "在「常规设置与权限」中开启手写笔悬停。" :
                occupied ? "退出独立版手写笔预览后将自动启用。" :
                !Listening && !example ? InputStatus :
                !editable ? (external ? "仅支持内置笔数字化仪，外置数位板无法触发悬停预览。" :
                    "未发现内置笔输入。可使用键盘或妙控板，设备就绪后自动恢复。") :
                received ? InputStatus :
                unknown ? "暂时无法读取设备列表，仍会接收悬停信号。" :
                    "屏幕支持笔输入。请唤醒手写笔，在文件上方移动笔尖。";

            // Inspect connected endpoints only when this page is visible.
            // Pending Windows pen reports do not imply a pen is paired or awake.
            if (!editable) { bluetoothPen=false; discardScan=true; haptics.ForgetPointer(); }
            if (Visible && editable && !example && haptics.IsAvailable)
            {
                if (scanning!=null && scanning.IsCompleted)
                {
                    bluetoothPen=!discardScan && scanning.Status==System.Threading.Tasks.TaskStatus.RanToCompletion && scanning.Result;
                    scanning=null;
                    if(discardScan)nextScan=Environment.TickCount;
                }
                if(scanning==null && unchecked(Environment.TickCount-nextScan)>=0)
                {
                    nextScan=unchecked(Environment.TickCount+6000);
                    discardScan=false;
                    scanning=System.Threading.Tasks.Task.Run(delegate {
                        try { return PenHaptics.PenConnection.Present(); } catch(Exception e) { Debug.WriteLine(e); return false; }
                    });
                }
            }
            bool available=editable && haptics.IsAvailable && (haptics.WindowsController || bluetoothPen);
            feedback.Enabled=available;
            openingStrength.Enabled=closingStrength.Enabled=available && feedback.Checked;
            hapticStatus.Text=!editable ? "笔输入就绪后，可检测触感支持。" :
                !haptics.IsAvailable ? PenHaptics.UnavailableStatus :
                !available ? "未检测到触感设备。可用笔触碰此页或连接蓝牙笔，悬停预览不受影响。" :
                bluetoothPen && !haptics.WindowsController && feedback.Checked && haptics.Status=="等待首次触感请求" ?
                    "已识别蓝牙触感设备，可试振。" : haptics.Status;
        }

        private void QueueSave()
        {
            dirty = true;
            saveTimer.Stop();
            saveTimer.Start();
        }

        private void SaveSettings()
        {
            saveTimer.Stop();
            if (!dirty) return;
            try { settings.Save(HoverSettings.SettingsFile); dirty = false; }
            catch (IOException) { previewStatus.Text = "设置已应用，写入本地设置失败"; }
            catch (UnauthorizedAccessException) { previewStatus.Text = "设置已应用，写入本地设置失败"; }
        }

        bool IMessageFilter.PreFilterMessage(ref Message message)
        {
            haptics.ObservePointerMessage(message.Msg, message.WParam);
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                exiting = true;
                Application.RemoveMessageFilter(this);
                ResetHover();
                if (input != null) input.Dispose();
                haptics.Dispose();
                hoverTimer.Dispose();
                statusTimer.Dispose();
                SaveSettings();
                saveTimer.Dispose();
                previews.ExplicitRequested -= StopDwell;
                inputStatus.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class PenHapticButton : SoftButton
    {
        private readonly PenHaptics haptics;
        internal PenHapticButton(PenHaptics haptics) { this.haptics = haptics; }

        protected override void WndProc(ref Message message)
        {
            if (Enabled) haptics.ObservePointerMessage(message.Msg, message.WParam);
            base.WndProc(ref message);
        }
    }
}
