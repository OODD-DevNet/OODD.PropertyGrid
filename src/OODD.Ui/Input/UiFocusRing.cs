// 焦序与焦点移动。
//
// 焦序只有一份口径：控件树的前序遍历（子节点按加入顺序）。
// 任何地方要"下一个可获焦控件"都走这里，避免各处各算一套——
// 七个宿主如果各自算焦序，Tab 行为就会在宿主之间漂移。

using System.Collections.Generic;
using OODD.Ui.Core;

namespace OODD.Ui.Input
{
    /// <summary>焦序：控件树的有序遍历与基于它的焦点移动。</summary>
    public static class UiFocusRing
    {
        /// <summary>控件是否可获焦：可见、可用，且实现了 <see cref="IUiFocusable"/> 并自报可获焦。</summary>
        public static bool IsFocusable(UiWidget? widget)
        {
            if (widget == null) return false;
            if (!widget.IsVisible || !widget.IsEnabled) return false;
            IUiFocusable? focusable = widget as IUiFocusable;
            return focusable != null && focusable.CanFocus;
        }

        /// <summary>按前序遍历把可获焦控件收进 <paramref name="into"/>（调用方持有表，避免每帧分配）。</summary>
        public static void Collect(UiWidget root, List<UiWidget> into)
        {
            into.Clear();
            CollectInto(root, into);
        }

        private static void CollectInto(UiWidget? node, List<UiWidget> into)
        {
            if (node == null) return;
            if (IsFocusable(node)) into.Add(node);
            foreach (UiWidget child in node.Children) CollectInto(child, into);
        }

        /// <summary>节点自身可获焦就返回它，否则返回它子树里第一个可获焦控件。</summary>
        public static UiWidget? FirstFocusable(UiWidget? node)
        {
            if (node == null) return null;
            if (IsFocusable(node)) return node;
            foreach (UiWidget child in node.Children)
            {
                UiWidget? found = FirstFocusable(child);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>整棵树里最后一个可获焦控件。</summary>
        public static UiWidget? LastFocusable(UiWidget root)
        {
            UiWidget? last = null;
            foreach (UiWidget child in root.Children)
            {
                UiWidget? found = LastFocusable(child);
                if (found != null) last = found;
            }
            if (last != null) return last;
            return IsFocusable(root) ? root : null;
        }

        /// <summary>
        /// 焦序上的下一个（backwards 为 true 时是上一个），首尾环绕。
        /// current 为 null 时取焦序的（反）第一个。
        /// </summary>
        public static UiWidget? Next(UiWidget root, UiWidget? current, bool backwards)
        {
            List<UiWidget> ring = new List<UiWidget>();
            Collect(root, ring);
            if (ring.Count == 0) return null;
            if (current == null) return backwards ? ring[ring.Count - 1] : ring[0];

            int index = ring.IndexOf(current);
            if (index < 0) return backwards ? ring[ring.Count - 1] : ring[0];
            int next = index + (backwards ? -1 : 1);
            if (next < 0) next = ring.Count - 1;
            if (next >= ring.Count) next = 0;
            return ring[next];
        }

        /// <summary>
        /// 兄弟之间的移动（方向键）。当前控件所在层级没有下一个可获焦兄弟时，
        /// 抬到上一层继续找——属性网格的行就是靠这一抬跨过去的。
        /// 抬到顶还没有就环绕回焦序的另一端。
        /// </summary>
        public static UiWidget? SiblingNext(UiWidget root, UiWidget? current, bool forward)
        {
            if (current == null) return FirstFocusable(root);
            return SiblingNextIn(root, current, forward);
        }

        private static UiWidget? SiblingNextIn(UiWidget root, UiWidget current, bool forward)
        {
            UiWidget? parent = current.Parent;
            if (parent == null)
            {
                // 已经在根层级：环绕到焦序的另一端。
                return forward ? FirstFocusable(root) : LastFocusable(root);
            }

            IList<UiWidget> siblings = SiblingList(parent);
            int index = IndexOf(siblings, current);
            if (index >= 0)
            {
                if (forward)
                {
                    for (int i = index + 1; i < siblings.Count; i++)
                    {
                        UiWidget? found = FirstFocusable(siblings[i]);
                        if (found != null) return found;
                    }
                }
                else
                {
                    for (int i = index - 1; i >= 0; i--)
                    {
                        UiWidget? found = FirstFocusable(siblings[i]);
                        if (found != null) return found;
                    }
                }
            }

            // 本层没有 → 抬一层，在父级的兄弟里继续找。
            return SiblingNextIn(root, parent, forward);
        }

        private static IList<UiWidget> SiblingList(UiWidget parent)
        {
            UiContainer? container = parent as UiContainer;
            if (container != null) return container.Items;
            // 不是容器却自带子节点（自定义控件覆写了 Children）：只能按枚举顺序取。
            List<UiWidget> list = new List<UiWidget>();
            foreach (UiWidget child in parent.Children) list.Add(child);
            return list;
        }

        private static int IndexOf(IList<UiWidget> list, UiWidget widget)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], widget)) return i;
            }
            return -1;
        }
    }
}
