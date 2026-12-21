using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Forms;
using TrackpadForceClick;

namespace KeyboardPeek
{
    internal static class KeyboardSelection
    {
        private static readonly Condition SelectionContainer =
            new PropertyCondition(AutomationElement.IsSelectionPatternAvailableProperty, true);
        private static readonly Condition SelectedRows = new AndCondition(
            new PropertyCondition(SelectionItemPattern.IsSelectedProperty, true),
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem)));

        internal static bool AllowsHotkey(IntPtr foreground)
        {
            string type = Native.ClassName(foreground);
            if (type == "CabinetWClass" || type == "ExploreWClass" || type == "Progman" || type == "WorkerW")
                return !Native.HasTextInputFocus(foreground);
            return Capture(foreground) != null;
        }

        internal static PreviewTarget Capture(IntPtr foreground)
        {
            string type = Native.ClassName(foreground);
            bool desktop = type == "Progman" || type == "WorkerW";
            bool picker = type == "#32770";
            if (Native.HasTextInputFocus(foreground)) return null;
            if (!desktop && !picker && type != "CabinetWClass" && type != "ExploreWClass")
                return SearchResultSelection.CaptureKeyboard(foreground);

            IntPtr view = Native.SingleVisibleChild(foreground, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero && desktop) view = FindDesktopView(foreground);
            Native.Rect bounds;
            if (view == IntPtr.Zero || !Native.GetWindowRect(view, out bounds) ||
                bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
                return picker ? SearchResultSelection.CaptureKeyboard(foreground) : null;

            var viewBounds = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            var sourceScreen = Screen.FromHandle(foreground);
            var visibleView = Rectangle.Intersect(viewBounds, sourceScreen.Bounds);
            var point = Center(visibleView.Width > 0 && visibleView.Height > 0 ? visibleView : sourceScreen.WorkingArea);
            var target = picker ? Preview.CommonPickerItemSurface(point, view, foreground, foreground) :
                new PreviewTarget { Foreground = foreground, ForegroundAtDown = foreground, Hit = view,
                    ShellView = view, Desktop = desktop, Point = point };
            if (target == null) return SearchResultSelection.CaptureKeyboard(foreground);
            target.KeyboardSelection = true;
            return target;
        }

        private static IntPtr FindDesktopView(IntPtr foreground)
        {
            uint process;
            Native.GetWindowThreadProcessId(foreground, out process);
            if (process == 0) return IntPtr.Zero;
            IntPtr result = IntPtr.Zero;
            foreach (string type in new[] { "Progman", "WorkerW" })
            {
                for (IntPtr window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, type, null); window != IntPtr.Zero;
                    window = FindWindowEx(IntPtr.Zero, window, type, null))
                {
                    if (!Native.IsWindowVisible(window) || !Native.OwnedBy(window, (int)process)) continue;
                    IntPtr view = Native.SingleVisibleChild(window, "SHELLDLL_DefView", null);
                    if (view == IntPtr.Zero) continue;
                    if (result != IntPtr.Zero) return IntPtr.Zero;
                    result = view;
                }
            }
            return result;
        }

        internal static bool SameSource(PreviewTarget target)
        {
            return Native.GetForegroundWindow() == target.Foreground && Native.IsWindowVisible(target.ShellView) &&
                !Native.HasTextInputFocus(target.Foreground) && (target.Search == SearchSource.None ||
                    (Native.OwnedBy(target.Foreground, target.SearchPid) && Native.OwnedBy(target.ShellView, target.SearchPid)));
        }

        internal static string Read(PreviewTarget target, AutomationElement cached, out SelectionIssue issue)
        {
            issue = SelectionIssue.ItemChanged;
            if (!SameSource(target)) return null;
            var focus = AutomationElement.FocusedElement;
            if (focus != null && focus.Current.ControlType == ControlType.Edit &&
                Native.OwnedBy(target.Foreground, focus.Current.ProcessId))
            { issue = SelectionIssue.Editing; return null; }

            if (target.Search != SearchSource.None) return SearchResultSelection.Read(target, out issue);

            if (!target.CommonPicker)
            {
                string selection = ShellSelection.ReadActiveSelection(target, out issue);
                if (selection != null) AnchorShellSelection(target, selection);
                return selection;
            }

            var row = ReadSelectedRow(target.ShellView, out issue);
            if (row == null) return null;
            var item = CacheRow(row);
            if (!IsFileRow(target, item.Cached))
            { issue = SelectionIssue.ItemChanged; return null; }

            target.PickerRowBounds = AnchorRow(target, item.Cached)
                ? item.Cached.BoundingRectangle : System.Windows.Rect.Empty;
            string path = CommonPickerSelection.Read(target, item, null, out issue);
            if (path == null) return null;
            var current = ReadSelectedRow(target.ShellView, out issue);
            if (current == null || !Automation.Compare(row, current))
            {
                target.ResolvedItem = null;
                issue = SelectionIssue.ItemChanged;
                return null;
            }
            return path;
        }

        private static void AnchorShellSelection(PreviewTarget target, string path)
        {
            // The desktop view can span every monitor. Use the selected Shell
            // item's physical bounds to choose the monitor whenever the provider exposes them.
            try
            {
                SelectionIssue issue;
                var row = ReadSelectedRow(target.ShellView, out issue);
                if (row == null) return;
                var item = CacheRow(row).Cached;
                if (ShellSelection.ExplorerNameMatches(item.Name, target.SelectedDisplayName, path))
                    AnchorRow(target, item);
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            catch (InvalidOperationException) { }
            catch (NotSupportedException) { }
        }

        private static AutomationElement CacheRow(AutomationElement row)
        {
            var request = new CacheRequest();
            request.Add(AutomationElement.NameProperty);
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.IsOffscreenProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.ProcessIdProperty);
            return row.GetUpdatedCache(request);
        }

        private static bool AnchorRow(PreviewTarget target, AutomationElement.AutomationElementInformation row)
        {
            if (row.IsOffscreen || !IsFileRow(target, row)) return false;
            var anchor = PeekImageAnchor.FromHit(row.BoundingRectangle, System.Windows.Rect.Empty, System.Windows.Rect.Empty, target.Hit);
            if (anchor.IsEmpty) return false;
            target.ImageAnchor = anchor;
            target.Point = Center(anchor);
            return true;
        }

        private static bool IsFileRow(PreviewTarget target, AutomationElement.AutomationElementInformation row)
        {
            return (row.ControlType == ControlType.ListItem || row.ControlType == ControlType.DataItem) &&
                Native.OwnedBy(target.Foreground, row.ProcessId);
        }

        private static Point Center(Rectangle bounds)
        {
            return new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        }

        private static AutomationElement ReadSelectedRow(IntPtr view, out SelectionIssue issue)
        {
            issue = SelectionIssue.ViewPending;
            IntPtr nativeList = Native.ClassName(view) == "SysListView32" ? view :
                Native.SingleVisibleChild(view, "SysListView32", null);
            uint pid;
            long count;
            int error;
            if (nativeList != IntPtr.Zero && Native.GetWindowThreadProcessId(view, out pid) != 0 &&
                Native.OwnedBy(nativeList, (int)pid) && Native.TryGetListSelectionCount(nativeList, out count, out error) && count > 1)
            { issue = SelectionIssue.Multiple; return null; }

            var root = AutomationElement.FromHandle(view);
            if (root == null) return null;
            object pattern;
            if (root.TryGetCurrentPattern(SelectionPattern.Pattern, out pattern))
                return Single(((SelectionPattern)pattern).Current.GetSelection(), out issue);
            var provider = BoundedAutomation.First(root, SelectionContainer);
            if (provider != null && provider.TryGetCurrentPattern(SelectionPattern.Pattern, out pattern))
                return Single(((SelectionPattern)pattern).Current.GetSelection(), out issue);

            var rows = BoundedAutomation.Matches(root,SelectedRows,new CacheRequest(),2,stopAtSecond:true);
            if (rows==null) return null;
            issue = SelectionProblem(rows.Count);
            return rows.Count == 1 ? rows[0] : null;
        }

        private static AutomationElement Single(AutomationElement[] rows, out SelectionIssue issue)
        {
            int count = rows == null ? 0 : rows.Length;
            issue = SelectionProblem(count);
            return count == 1 ? rows[0] : null;
        }

        private static SelectionIssue SelectionProblem(int count)
        {
            if (count > 1) return SelectionIssue.Multiple;
            return count == 0 ? SelectionIssue.SelectionPending : SelectionIssue.None;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
    }
}
