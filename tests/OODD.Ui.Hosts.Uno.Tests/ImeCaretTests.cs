// 插入符矩形与组合态：内核是唯一的生产者。
//
// 这一组是这条腿刚刚被"对齐"过的那部分，所以断言全都奔着两条纪律去：
//
//   1. **插入符设备矩形只有一个来源——内核**。
//      UiEventHandler.PushCaretToDevice() 在指针按下、按键被焦点控件消费、正文进入、
//      组合串变化、组合提交这五个时机，取焦点控件的 IUiCaretRectProvider.CaretLogicalRect
//      （文本编辑器那份是文本引擎整形后的真实插入符 x），逐层套视口映射成表面坐标，
//      再乘一次 Host.ScaleFactor，落到 UiHostBase.OnCaretDeviceRect。
//      A 层曾经另有一份按编辑器几何反推的实现（ComputeCaretDeviceRect / UpdateCaretRect），
//      在渲染帧尾和 FocusGrid 里各调一次——那是**第二份真相**：两份算法迟早漂，
//      表现是候选窗压在已打出的字上、而画面上的光标在别处。整份删掉之后，
//      "画一帧"这件事本身不该再产出任何插入符矩形，下面两条反证就钉这一件事。
//
//   2. **组合态的通知只有一份**。A 层的 ImeComposition / ImeCommit 曾经自己再
//      Invoke 一次 CompositionStateChanged，而基座的 OnStartComposition /
//      OnUpdateComposition / OnEndComposition 已经报了——同一件事报两遍，
//      壳层每次响应都要走两次。更糟的是那个"进组合"是**无条件**补的：
//      没有格子在打字时也会报，候选窗就挂在一个没有预编辑文本的格子上。
//
// 取证全在离屏 SKSurface 上：不开窗口、不起调度器、不进消息循环。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class ImeCaretTests
    {
        // ------------------------------------------------------------ 插入符矩形

        /// <summary>
        /// 正对照：点进文本格的值格 → 宿主收到内核给的插入符设备矩形，而且它有高度。
        /// 没有高度宿主就没法拿它定位候选窗。
        /// </summary>
        [Fact]
        public void 点进文本格宿主收到有高度的插入符矩形()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            Assert.Empty(harness.CaretRects);

            harness.ClickValueCell(EditableNameRow(harness, model));

            Assert.True(harness.CaretRects.Count >= 1,
                "点进文本格后宿主一个插入符矩形都没收到——内核那条路没接上");

            SKRect last = harness.CaretRects[harness.CaretRects.Count - 1];
            Assert.True(last.Height > 0f, "插入符矩形没有高度，宿主拿它定不了候选窗");
            Assert.True(last.Width > 0f, "插入符矩形没有宽度");
        }

        /// <summary>
        /// 插入符矩形的高度 = 值格的逻辑高度 × scale，**只乘一次**。
        /// 正对照落在两个测试台上：1 倍与 2 倍各点一次，2 倍那次必须是 1 倍那次的两倍高。
        /// 这条挡住"宿主再乘一次"（会变成四倍）与"根本没乘"（会相等）两种错。
        /// </summary>
        [Fact]
        public void 插入符矩形是逻辑高度乘一次缩放()
        {
            var modelOne = new DeviceModel();
            using UnoHarness one = new UnoHarness(modelOne);
            one.Render(1f);
            int rowOne = EditableNameRow(one, modelOne);
            float logicalHeight = one.Row(rowOne).Editor!.Bounds.Height;
            one.ClickValueCell(rowOne);
            float heightAtOne = one.CaretRects[one.CaretRects.Count - 1].Height;

            var modelTwo = new DeviceModel();
            using UnoHarness two = new UnoHarness(
                modelTwo, UnoHarness.SurfaceWidth * 2, UnoHarness.SurfaceHeight * 2);
            two.Render(2f);
            two.ClickValueCell(EditableNameRow(two, modelTwo));
            float heightAtTwo = two.CaretRects[two.CaretRects.Count - 1].Height;

            Assert.True(logicalHeight > 0f, "值格没有逻辑高度，这条断言没有区分力");
            Assert.True(heightAtOne > 0f, "1 倍下没拿到有高度的插入符矩形");
            Assert.Equal(heightAtOne * 2f, heightAtTwo, 1);
        }

        /// <summary>
        /// 组合串变长 → 插入符矩形往右走。候选窗得跟着正在打的那一段字，
        /// 不然它压在已经打出来的字上。
        /// </summary>
        [Fact]
        public void 组合串变长时插入符矩形往右走()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            harness.ClickValueCell(EditableNameRow(harness, model));

            Assert.True(harness.CaretRects.Count >= 1, "点进文本格后宿主一个插入符矩形都没收到");
            Assert.True(harness.CaretRects[harness.CaretRects.Count - 1].Height > 0f,
                "插入符矩形没有高度");

            harness.Host.ImeComposition("ni", 2);
            float shortLeft = harness.CaretRects[harness.CaretRects.Count - 1].Left;

            harness.Host.ImeComposition("nijiuhao", 8);
            float longLeft = harness.CaretRects[harness.CaretRects.Count - 1].Left;

            Assert.True(longLeft > shortLeft,
                "组合串从 2 个字变到 8 个字，插入符矩形却没往右走（short=" + shortLeft
                + "，long=" + longLeft + "）：候选窗会压在已经打出来的字上");
        }

        /// <summary>
        /// 反证：复选格（没有插入符这种东西）→ 宿主不该收到插入符矩形。
        /// 这一条挡住"任何格子都报一个矩形"的实现。
        /// 正对照就在同一个测试台的另一条用例里：点文本格确实收到矩形。
        /// </summary>
        [Fact]
        public void 反证_复选格不报插入符矩形()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int boolRow = harness.RowIndexOfValueType(typeof(bool));
            Assert.True(boolRow >= 0, "样例模型里没有布尔类型的属性");
            harness.ClickValueCell(boolRow);

            Assert.Empty(harness.CaretRects);

            // 同一台子上的正对照：换成文本格就有矩形，证明上面的"没有"不是整条链路死了。
            harness.ClickValueCell(EditableNameRow(harness, model));
            Assert.NotEmpty(harness.CaretRects);
        }

        /// <summary>
        /// 反证：**画帧不生产插入符矩形**。
        /// 对齐之前，A 层的 RenderTo 在帧尾自己按编辑器几何算一个再广播一次，
        /// 与内核那份并存（两份真相）。删掉之后，除了内核那五个时机，
        /// 任何一次 RenderTo 都不许再多出一条广播。
        /// 正对照就在同一台子上：点进文本格确实收到过矩形，所以"不再增加"不是空话。
        /// </summary>
        [Fact]
        public void 反证_渲染帧不生产插入符矩形()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            harness.ClickValueCell(EditableNameRow(harness, model));

            Assert.NotEmpty(harness.CaretRects);
            int afterClick = harness.CaretRects.Count;

            // 再来三帧（真实场景里壳层的定时器每 100ms 就来一帧）。
            harness.Render();
            harness.Render();
            harness.Render();

            Assert.Equal(afterClick, harness.CaretRects.Count);
        }

        /// <summary>
        /// 反证：把焦点直接给/收网格也不生产插入符矩形。
        /// FocusGrid / BlurGrid 走的是 UiRoot.SetFocus，不经过输入处理器，
        /// 这一刻并没有格子在打字——候选窗本来就不该有锚点。
        /// 对齐之前 FocusGrid 会顺手调一次 UpdateCaretRect。
        /// </summary>
        [Fact]
        public void 反证_焦点交给网格不生产插入符矩形()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            harness.Host.FocusGrid();
            Assert.True(harness.Grid.IsFocused, "焦点没真的落到网格上");
            Assert.Empty(harness.CaretRects);

            harness.ClickValueCell(EditableNameRow(harness, model));
            Assert.NotEmpty(harness.CaretRects);

            harness.Host.BlurGrid();
            Assert.False(harness.Grid.IsFocused, "焦点没真的从网格上拿走");
        }

        // ------------------------------------------------------------ 组合态通知

        /// <summary>
        /// 正对照：真交互之后喂组合串 → 宿主收到"进组合"，提交之后收到"组合结束"。
        /// </summary>
        [Fact]
        public void 组合开始与结束都会通知宿主()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            harness.ClickValueCell(EditableNameRow(harness, model));

            Assert.False(harness.Host.IsComposing);

            harness.Host.ImeComposition("ni", 2);
            Assert.True(harness.Host.IsComposing, "报了组合串却没进组合态");
            Assert.Equal("ni", harness.Host.CompositionText);

            harness.Host.ImeCommit("你");
            Assert.False(harness.Host.IsComposing, "提交之后组合态还挂着");
            Assert.Equal(string.Empty, harness.Host.CompositionText);

            Assert.NotEmpty(harness.CompositionStates);
            Assert.True(harness.CompositionStates[0], "组合开始时没告诉宿主");
            Assert.False(harness.CompositionStates[harness.CompositionStates.Count - 1],
                "提交之后没有告诉宿主组合结束了");
        }

        /// <summary>
        /// 反证（对齐的核心）：**提交只报一次"组合结束"**。
        /// A 层的 ImeCommit 曾经在基座已经报过之后自己再 Invoke 一次（double fire），
        /// 壳层每响应一次就要把代理重摆两次。这一条把"恰好一次"钉死。
        /// </summary>
        [Fact]
        public void 反证_提交只报一次组合结束()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            harness.ClickValueCell(EditableNameRow(harness, model));

            harness.Host.ImeComposition("ni", 2);
            harness.Host.ImeCommit("你");

            int ends = 0;
            foreach (bool flag in harness.CompositionStates)
            {
                if (!flag) ends++;
            }

            Assert.Equal(1, ends);
        }

        /// <summary>
        /// 反证（对齐的核心）：**没有编辑目标时不报"进组合"**。
        /// A 层的 ImeComposition 曾经无条件补发一次通知（不管内核有没有接住），
        /// 那种实现下点空白处再切中文，候选窗会凭空冒出来。
        /// 正对照在同一个测试台上：点进文本格之后再喂就真的报了。
        /// </summary>
        [Fact]
        public void 反证_没有编辑目标时不报进组合()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            // 没有格子在打字：组合串落不到任何编辑器上。
            harness.Host.ImeComposition("ni", 2);
            Assert.Empty(harness.CompositionStates);

            // 正对照：同一条喂法，落到一个正在打字的格子上就必须报。
            harness.ClickValueCell(EditableNameRow(harness, model));
            harness.Host.ImeComposition("ni", 2);
            Assert.Contains(true, harness.CompositionStates);
        }

        /// <summary>
        /// 反证：直接键入的正文（英文/数字）**不进组合态**。
        /// 这一条挡住"把所有输入都当组合"的实现——那种实现下用户敲英文会一直挂着组合区。
        /// </summary>
        [Fact]
        public void 反证_直接输入的正文不进组合态()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            harness.ClickValueCell(EditableNameRow(harness, model));
            harness.Host.ImeText("ab");

            Assert.False(harness.Host.IsComposing);
            Assert.Equal(string.Empty, harness.Host.CompositionText);
        }

        // ------------------------------------------------------------ 工具

        /// <summary>
        /// 找"名称"那一行：当前值 == 模型的 Name、已物化、编辑器是可写文本格。
        /// </summary>
        /// <remarks>
        /// 定位靠被测对象自己：行下标从网格的行投影里现场找，判据是
        /// "这一格当前显示的值 == 模型的 Name 当前值"，不是行号也不是显示名——
        /// 行序受分类/分组/展开状态影响，写死行号就是写死一份会漂的记忆。
        /// 只读的设备编号那一格虽然也是字符串，但它的编辑器是只读的，自然被排除。
        /// </remarks>
        /// <param name="harness">测试台。</param>
        /// <param name="model">被承载的模型。</param>
        /// <returns>行下标。</returns>
        private static int EditableNameRow(UnoHarness harness, DeviceModel model)
        {
            string name = model.Name;

            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if ((harness.Grid.Rows[i].Value as string) != name) continue;

                PropertyGridRowWidget? row = harness.Grid.RowWidgetAt(i);
                var editor = row?.Editor as TextEditor;
                if (editor == null || editor.IsReadOnly) continue;
                return i;
            }

            throw new InvalidOperationException("行投影里找不到可编辑的名称那一格");
        }
    }
}
