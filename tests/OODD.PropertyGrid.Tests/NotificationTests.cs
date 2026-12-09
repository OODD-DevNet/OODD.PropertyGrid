// G 腿：通知合并。
//
// 三条纪律：
//   1. 通知只标脏，重算在排空之后做一次——所以"后台改值"到"界面更新"
//      中间隔着一次 DrainNotifications，用例必须显式排空。
//   2. 合并之后正在编辑的那一格不能被换掉：换了，正在输入的字就没了。
//      断言用 ReferenceEquals，比"文本还在"更严。
//   3. 滚动位置也不能因为重算投影而跳回去——用户正在看的地方不能被人重置。

using System;
using OODD.PropertyModel;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class NotificationTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        [Fact]
        public void 后台改值会投递通知但不会自己改界面()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(PathOf("Child"), true);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Child").AppendName("Text"))!;
            Assert.Equal("child", editor.Text);

            model.Child.Text = "changed";

            // 通知已经投递，但还没排空：界面这会儿不动。
            Assert.True(harness.Session.Tree.PendingNotificationCount > 0,
                "改值之后本该有待处理的通知");
            Assert.Equal("child", editor.Text);
        }

        [Fact]
        public void 排空通知之后那一格就更新()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(PathOf("Child"), true);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Child").AppendName("Text"))!;

            model.Child.Text = "changed";
            int drained = harness.Grid.DrainNotifications();
            harness.Render();

            Assert.True(drained > 0, "这次排空本该发出至少一条通知");
            Assert.Equal("changed", editor.Text);
        }

        [Fact]
        public void 合并之后正在编辑的编辑器不被换掉()
        {
            var model = new WideModel(300);
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(PathOf("Items"), true);
            harness.Render();

            int itemIndex = IndexOfDisplayName(harness, "[0]");
            Assert.True(itemIndex >= 0);

            harness.Grid.ActiveRowIndex = itemIndex;
            harness.Render();

            Assert.True(harness.Grid.BeginEdit());
            var before = harness.Grid.GetEditor(itemIndex);
            Assert.NotNull(before);

            // 滚走：这一行离开可见窗口，但正在编辑的编辑器必须活着。
            harness.Grid.ScrollTo(600f);
            harness.Render();
            float offsetBefore = harness.Grid.ScrollOffset;

            model.Child.Text = "changed";
            harness.Grid.DrainNotifications();
            harness.Render();

            var after = harness.Grid.GetEditor(itemIndex);
            Assert.NotNull(after);
            Assert.True(ReferenceEquals(before, after), "重算投影把正在编辑的编辑器换掉了");
            Assert.True(harness.Grid.IsEditing);
            Assert.Equal(offsetBefore, harness.Grid.ScrollOffset);
        }

        [Fact]
        public void 合并之后滚动位置不变()
        {
            var model = new WideModel(300);
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(PathOf("Items"), true);
            harness.Render();

            harness.Grid.ScrollTo(1234f);
            harness.Render();

            float offsetBefore = harness.Grid.ScrollOffset;
            Assert.True(offsetBefore > 0f, "本该已经滚下去一段，不然测不出滚动位置");

            model.Child.Text = "changed";
            harness.Grid.DrainNotifications();
            harness.Render();

            Assert.Equal(offsetBefore, harness.Grid.ScrollOffset);
        }

        [Fact]
        public void 排空通知不会把行投影弄乱()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(PathOf("Child"), true);
            harness.Render();

            int before = harness.Grid.Rows.Count;

            model.Child.Text = "changed";
            harness.Grid.DrainNotifications();
            harness.Render();

            Assert.Equal(before, harness.Grid.Rows.Count);
        }
    }
}
