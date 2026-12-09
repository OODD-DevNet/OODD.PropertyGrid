// E 腿：焦序。
//
// 这份用例守的是 src/OODD.Ui/Input/UiFocusRing.cs 顶上那段注释里的口径：
//   1. 焦序只有一份口径：控件树的前序遍历（子节点按加入顺序）；
//   2. 任何地方要"下一个可获焦控件"都走这里，避免各处各算一套；
//   3. 控件是否可获焦：可见、可用，且实现了 IUiFocusable 并自报可获焦。
//
// 期望值全部现场量取：焦序由 UiFocusRing.Collect 现场收集，再与断言逐项比对，
// 树形是断言当下现场搭的，不写死"第几个是第几个"这种记忆里的位置。

using System.Collections.Generic;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Tests.LegE;
using Xunit;

namespace OODD.Ui.Tests.Input
{
    public sealed class UiFocusRingTests
    {
        /// <summary>
        /// 搭一棵树：
        ///   root
        ///     ├─ A（可获焦）
        ///     ├─ B（容器）
        ///     │    ├─ C（可获焦）
        ///     │    └─ D（可获焦）
        ///     └─ E（可获焦）
        /// 前序遍历的焦序应是 A、C、D、E。
        /// </summary>
        private sealed class FocusTree
        {
            public FocusTree()
            {
                Root = new LegEStack();
                A = new LegEFocusable { Id = "A" };
                B = new LegEStack();
                C = new LegEFocusable { Id = "C" };
                D = new LegEFocusable { Id = "D" };
                E = new LegEFocusable { Id = "E" };

                B.Add(C);
                B.Add(D);
                Root.Add(A);
                Root.Add(B);
                Root.Add(E);
            }

            public LegEStack Root { get; }
            public LegEFocusable A { get; }
            public LegEStack B { get; }
            public LegEFocusable C { get; }
            public LegEFocusable D { get; }
            public LegEFocusable E { get; }
        }

        [Fact]
        public void Collect_IsAPreOrderWalk_AndItClearsTheTargetList()
        {
            FocusTree tree = new FocusTree();
            List<UiWidget> ring = new List<UiWidget>();
            ring.Add(tree.E); // 塞一个脏元素，Collect 必须先清空。

            UiFocusRing.Collect(tree.Root, ring);

            List<string> ids = new List<string>();
            foreach (UiWidget widget in ring) ids.Add(widget.Id);
            Assert.Equal(new[] { "A", "C", "D", "E" }, ids);
        }

        [Fact]
        public void Next_WalksTheRingForward_AndWrapsAround()
        {
            FocusTree tree = new FocusTree();

            Assert.Same(tree.A, UiFocusRing.Next(tree.Root, null, false));
            Assert.Same(tree.C, UiFocusRing.Next(tree.Root, tree.A, false));
            Assert.Same(tree.D, UiFocusRing.Next(tree.Root, tree.C, false));
            Assert.Same(tree.E, UiFocusRing.Next(tree.Root, tree.D, false));
            // 首尾环绕。
            Assert.Same(tree.A, UiFocusRing.Next(tree.Root, tree.E, false));
        }

        [Fact]
        public void Next_Backwards_WalksTheRingInReverse_AndWrapsAround()
        {
            FocusTree tree = new FocusTree();

            Assert.Same(tree.E, UiFocusRing.Next(tree.Root, null, true));
            Assert.Same(tree.D, UiFocusRing.Next(tree.Root, tree.E, true));
            Assert.Same(tree.C, UiFocusRing.Next(tree.Root, tree.D, true));
            Assert.Same(tree.A, UiFocusRing.Next(tree.Root, tree.C, true));
            // 首尾环绕。
            Assert.Same(tree.E, UiFocusRing.Next(tree.Root, tree.A, true));
        }

        [Fact]
        public void FirstFocusable_And_LastFocusable_AreTheEndsOfTheSameRing()
        {
            FocusTree tree = new FocusTree();

            Assert.Same(tree.A, UiFocusRing.FirstFocusable(tree.Root));
            Assert.Same(tree.E, UiFocusRing.LastFocusable(tree.Root));

            // 节点自身可获焦就返回它自己。
            Assert.Same(tree.C, UiFocusRing.FirstFocusable(tree.C));
            Assert.Same(tree.C, UiFocusRing.LastFocusable(tree.C));

            // 子树里没有可获焦控件时返回 null，而不是随便挑一个。
            LegEStack empty = new LegEStack();
            Assert.Null(UiFocusRing.FirstFocusable(empty));
            Assert.Null(UiFocusRing.LastFocusable(empty));
        }

        [Fact]
        public void InvisibleOrDisabledWidgets_AreExcludedFromTheRing()
        {
            FocusTree tree = new FocusTree();

            tree.C.IsVisible = false;
            List<UiWidget> ring = new List<UiWidget>();
            UiFocusRing.Collect(tree.Root, ring);
            Assert.DoesNotContain(tree.C, ring);

            tree.C.IsVisible = true;
            tree.D.IsEnabled = false;
            ring.Clear();
            UiFocusRing.Collect(tree.Root, ring);
            Assert.DoesNotContain(tree.D, ring);

            // 正对照：放开之后它必须回到焦序里——否则上面两条断言恒真。
            tree.D.IsEnabled = true;
            ring.Clear();
            UiFocusRing.Collect(tree.Root, ring);
            Assert.Contains(tree.D, ring);
        }

        [Fact]
        public void WidgetsThatAreNotFocusable_AreExcluded()
        {
            FocusTree tree = new FocusTree();

            // 不实现 IUiFocusable 的控件不参与 Tab 序。
            LegEWidget plain = new LegEWidget { Id = "plain" };
            tree.Root.Add(plain);

            List<UiWidget> ring = new List<UiWidget>();
            UiFocusRing.Collect(tree.Root, ring);
            Assert.DoesNotContain(plain, ring);
            Assert.False(UiFocusRing.IsFocusable(plain));

            // 自报不可获焦的也一样。
            tree.A.CanFocus = false;
            ring.Clear();
            UiFocusRing.Collect(tree.Root, ring);
            Assert.DoesNotContain(tree.A, ring);
            Assert.False(UiFocusRing.IsFocusable(tree.A));
        }

        [Fact]
        public void SiblingNext_GoesToTheNextSibling_AndLiftsUpWhenTheLevelIsExhausted()
        {
            FocusTree tree = new FocusTree();

            // 同一层：B 里的 D 后面没有兄弟了 → 抬到父级那一层找 B 的下一个兄弟 E。
            Assert.Same(tree.E, UiFocusRing.SiblingNext(tree.Root, tree.D, true));
            // 反向：C 前面没有兄弟了 → 抬上去是 B 的上一个兄弟 A。
            Assert.Same(tree.A, UiFocusRing.SiblingNext(tree.Root, tree.C, false));

            // 没有焦点时，正向取整棵树第一个，反向取最后一个。
            Assert.Same(tree.A, UiFocusRing.SiblingNext(tree.Root, null, true));
        }

        [Fact]
        public void Next_WithACurrentThatIsNotInTheRing_FallsBackToTheRingEnd()
        {
            FocusTree tree = new FocusTree();
            LegEWidget stranger = new LegEWidget { Id = "stranger" };

            Assert.Same(tree.A, UiFocusRing.Next(tree.Root, stranger, false));
            Assert.Same(tree.E, UiFocusRing.Next(tree.Root, stranger, true));
        }

        [Fact]
        public void AnEmptyTree_HasNoFocusableAtAll()
        {
            LegEStack empty = new LegEStack();

            Assert.Null(UiFocusRing.Next(empty, null, false));
            Assert.Null(UiFocusRing.Next(empty, null, true));
            Assert.Null(UiFocusRing.SiblingNext(empty, null, true));
        }
    }
}
