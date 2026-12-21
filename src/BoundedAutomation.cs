using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Automation;

namespace TrackpadForceClick
{
    internal static class BoundedAutomation
    {
        // Bound the number of nodes inspected, including non-matches.
        // A filtered Descendants query can visit the entire file list before returning.
        internal static AutomationElement First(AutomationElement root, Condition condition, int maximum=512)
        {
            if (root==null || root.GetRuntimeId()==null) return null;
            var watch=Stopwatch.StartNew();
            var walker=TreeWalker.RawViewWalker;
            var parents=new Queue<AutomationElement>();
            parents.Enqueue(root);
            while (parents.Count!=0)
            {
                PreviewNetwork.CheckSelectionCancellation();
                if (watch.ElapsedMilliseconds>=CommonPickerSelection.EnumerationBudgetMs) return null;
                for (var node=walker.GetFirstChild(parents.Dequeue()); node!=null; node=walker.GetNextSibling(node))
                {
                    PreviewNetwork.CheckSelectionCancellation();
                    if (--maximum<0 || watch.ElapsedMilliseconds>=CommonPickerSelection.EnumerationBudgetMs) return null;
                    var match=node.FindFirst(TreeScope.Element,condition);
                    if (match!=null) return match;
                    parents.Enqueue(node);
                }
            }
            return null;
        }

        // Walk the same filtered UIA tree, including nested matches. A truncated
        // search cannot establish uniqueness, so callers must not use a prefix.
        internal static List<AutomationElement> Matches(AutomationElement root, Condition condition,
            CacheRequest cache, int maximum, bool stopAtSecond=false)
        {
            var watch=Stopwatch.StartNew();
            // A filtered walker can otherwise treat matches outside this HWND as
            // siblings of the last match when the root itself fails the filter.
            int[] runtime=root==null ? null : root.GetRuntimeId();
            if (runtime==null || runtime.Length==0) return null;
            var anchor = new PropertyCondition(AutomationElement.RuntimeIdProperty,runtime);
            var walker=new TreeWalker(new OrCondition(anchor,condition));
            var items=new List<AutomationElement>();
            if (!Visit(walker,root,cache,items,maximum,watch,0,stopAtSecond)) return null;
            return items;
        }

        private static bool Visit(TreeWalker walker,AutomationElement parent,CacheRequest cache,
            List<AutomationElement> items,int maximum,Stopwatch watch,int depth,bool stopAtSecond)
        {
            if (depth>24 || watch.ElapsedMilliseconds>=CommonPickerSelection.EnumerationBudgetMs) return false;
            PreviewNetwork.CheckSelectionCancellation();
            var child=walker.GetFirstChild(parent,cache);
            while (child!=null)
            {
                if (items.Count>=maximum || watch.ElapsedMilliseconds>=CommonPickerSelection.EnumerationBudgetMs) return false;
                items.Add(child);
                // A second selected row is enough to prove a multiple selection.
                if (stopAtSecond && items.Count>=2) return true;
                if (!Visit(walker,child,cache,items,maximum,watch,depth+1,stopAtSecond)) return false;
                if (stopAtSecond && items.Count>=2) return true;
                PreviewNetwork.CheckSelectionCancellation();
                child=walker.GetNextSibling(child,cache);
            }
            return watch.ElapsedMilliseconds<CommonPickerSelection.EnumerationBudgetMs;
        }
    }
}
