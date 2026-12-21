using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using TrackpadForceClick;
using Timer = System.Windows.Forms.Timer;

namespace KeyboardPeek
{
    internal sealed partial class KeyboardModule : IDisposable
    {
        private readonly string settingsPath;
        private readonly PreviewCoordinator previews;
        private HotkeyWindow hotkeys;
        private readonly NotifyIcon tray;
        private readonly Timer releaseTimer, scopeTimer;
        private Settings options;
        internal readonly SettingsForm Page;
        private PreviewSession preview;
        private IntPtr previewSource, scope;
        private string scopeError, lastNotifiedScopeError;
        private int lastRegistrationAttempt;

        internal KeyboardModule(PreviewCoordinator previews, NotifyIcon tray, string settingsPath)
        {
            this.previews = previews;
            this.tray = tray;
            this.settingsPath = settingsPath;
            string notice;
            options = Settings.Load(settingsPath, out notice);
            Page = new SettingsForm(Probe, ApplySettings);
            Page.LoadOptions(options, notice);
            releaseTimer = new Timer { Interval = 15 };
            releaseTimer.Tick += delegate { CheckHeldPreview(); };
            // Foreground notifications can be missed when another process switches
            // windows with attached input queues. Reconcile the actual foreground.
            scopeTimer = new Timer { Interval = 120 };
            scopeTimer.Tick += delegate
            {
                RefreshScope();
                var active = CurrentPreview;
                if (active != null && options.Keep && options.CloseOnFocusLoss)
                    active.CheckRetainedFocus(Native.GetForegroundWindow());
            };
        }

        internal bool Listening { get { return hotkeys != null; } }
        internal string ShortcutName { get { return options.Shortcut.ToString(); } }
        internal string CheckShortcut() { return Listening ? hotkeys.Probe(options.Shortcut) : null; }
        internal string Status { get { return scopeError ?? options.Shortcut.ToString(); } }

        internal void SetListening(bool enabled)
        {
            if (Listening == enabled) return;
            scope = IntPtr.Zero;
            scopeError = lastNotifiedScopeError = null;
            if (enabled)
            {
                hotkeys = new HotkeyWindow(ActivatePreview, RefreshScope);
                scopeTimer.Start();
                RefreshScope();
            }
            else
            {
                scopeTimer.Stop();
                ClosePreview();
                var old = hotkeys;
                hotkeys = null;
                old.Dispose();
            }
        }

        private string Probe(Hotkey shortcut)
        {
            if (Listening) return hotkeys.Probe(shortcut);
            using (var probe = new HotkeyWindow(delegate { }, delegate { }, observeScope: false)) return probe.Probe(shortcut);
        }

        internal PreviewSession CurrentPreview { get { return preview != null && !preview.IsClosed ? preview : null; } }
        internal string PreviewStatus { get; private set; }

        internal string ApplySettings(Settings candidate)
        {
            bool shortcutChanged = !options.Shortcut.Equals(candidate.Shortcut);
            if (shortcutChanged)
            {
                string error = Probe(candidate.Shortcut);
                if (error != null) return error;
            }
            try { candidate.Save(settingsPath); }
            catch (IOException e) { return "无法保存设置。" + e.Message; }
            catch (UnauthorizedAccessException e) { return "无法保存设置。" + e.Message; }
            catch (SecurityException e) { return "无法保存设置。" + e.Message; }

            if (shortcutChanged || options.Keep != candidate.Keep) ClosePreview();
            if (shortcutChanged) lastNotifiedScopeError = null;
            options = candidate;
            if (options.Keep && CurrentPreview != null)
                preview.SetCloseOnFocusLoss(options.CloseOnFocusLoss);
            scope = IntPtr.Zero;
            scopeError = null;
            RefreshScope();
            return null;
        }

        private void RefreshScope()
        {
            if (!Listening) return;
            IntPtr foreground = Native.GetForegroundWindow();
            bool inPreview = IsPreviewWindow(foreground);
            if (!options.Keep && CurrentPreview != null && foreground != IntPtr.Zero &&
                foreground != previewSource && !inPreview)
                ClosePreview();

            if (!inPreview && !KeyboardSelection.AllowsHotkey(foreground))
            {
                hotkeys.Release();
                scope = IntPtr.Zero;
                if (scopeError != null)
                {
                    scopeError = null;
                }
                return;
            }
            int now = Environment.TickCount;
            if (scope == foreground && (scopeError == null || unchecked((uint)(now - lastRegistrationAttempt)) < 1000)) return;
            // Registering again while the same chord is down can turn key repeat into a new activation.
            if (!hotkeys.IsRegistered(options.Shortcut) && options.Shortcut.IsHeld())
            {
                hotkeys.Release();
                return;
            }
            scope = foreground;
            lastRegistrationAttempt = now;
            scopeError = hotkeys.Acquire(options.Shortcut);
            if (scopeError != null && scopeError != lastNotifiedScopeError)
                tray.ShowBalloonTip(4000, "键盘快捷键", scopeError, ToolTipIcon.Warning);
            lastNotifiedScopeError = scopeError;
        }

        private bool IsPreviewWindow(IntPtr foreground)
        {
            var active = previews.Current;
            return active != null && active.OwnsForeground(foreground);
        }

        private void ActivatePreview()
        {
            IntPtr foreground = Native.GetForegroundWindow();
            bool inPreview = IsPreviewWindow(foreground);
            // Closing an owned preview does not require the previous file to
            // still be selected. Its source might now be empty or refreshed.
            if (options.Keep && CurrentPreview != null &&
                (inPreview || foreground == previewSource || KeyboardSelection.AllowsHotkey(foreground)))
            {
                ClosePreview();
                RefreshScope();
                return;
            }
            if (inPreview && previews.CurrentInput != PreviewInput.Keyboard)
            {
                // Only an explicit shortcut can return focus to the originating list.
                IntPtr source = previews.Current.SourceWindow;
                if (source == IntPtr.Zero || !Native.IsWindowVisible(source) ||
                    !Native.SetForegroundWindow(source) || Native.GetForegroundWindow() != source) return;
                foreground = source;
                inPreview = false;
            }
            PreviewTarget target = inPreview ? null : KeyboardSelection.Capture(foreground);
            if (!inPreview && target == null) return;

            if (target == null || (!options.Keep && !options.Shortcut.IsHeld())) return;
            ClosePreview();
            var openingOptions = options;
            previewSource = foreground;
            PreviewStatus = null;
            var preparation = new PreviewPreparation(target, false, KeyboardSelection.Read,
                item => KeyboardSelection.SameSource(item) && (openingOptions.Keep || openingOptions.Shortcut.IsHeld()));
            var ticket = previews.Begin(PreviewInput.Keyboard);
            PreviewSession opening = null;
            opening = ticket.Open(present => Preview.TryOpen(target, preparation, ReportPreviewStatus, delegate
            {
                if (!ticket.Active || !openingOptions.Keep) return;
                if (opening.KeepAfterRelease()) opening.SetCloseOnFocusLoss(options.CloseOnFocusLoss);
                else opening.Close();
            }, present));
            if (opening == null) { preparation.Cancel(); return; }
            preview = opening;
            opening.Closed += delegate {
                if (preview != opening) return;
                preview = null;
                previewSource = IntPtr.Zero;
                releaseTimer.Stop();
            };
            if (!openingOptions.Keep) releaseTimer.Start();
        }

        private void ReportPreviewStatus(string status)
        {
            PreviewStatus = status;
            if (status == SelectionWakeRetry.Describe(SelectionIssue.SelectionPending) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.Multiple))
                tray.ShowBalloonTip(2500, "键盘快捷键", "请在文件列表中选中一个文件或文件夹。", ToolTipIcon.Info);
            else if (status == SelectionWakeRetry.Describe(SelectionIssue.PickerSearchBudgetExceeded))
                tray.ShowBalloonTip(2500, "键盘快捷键", "搜索范围较大，本次预览未能核实选中项的路径。", ToolTipIcon.Info);
            else if (status == SelectionWakeRetry.Describe(SelectionIssue.SearchPathUnavailable) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.SearchAccessDenied) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.PickerAccessDenied) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.SearchRowChanged) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.PickerSearchUnresolved) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.AmbiguousPickerItem) ||
                status == SelectionWakeRetry.Describe(SelectionIssue.PickerLocationUnresolved))
                tray.ShowBalloonTip(3000, "键盘快捷键", status, ToolTipIcon.Info);
        }

        private void CheckHeldPreview()
        {
            if (CurrentPreview == null || !options.Shortcut.IsHeld())
            {
                ClosePreview();
                RefreshScope();
            }
        }

        private void ClosePreview()
        {
            releaseTimer.Stop();
            var previous = preview;
            preview = null;
            previewSource = IntPtr.Zero;
            if (previous != null) previous.Close();
        }

        public void Dispose()
        {
            SetListening(false);
            scopeTimer.Dispose();
            releaseTimer.Dispose();
            Page.Dispose();
        }
    }
}
