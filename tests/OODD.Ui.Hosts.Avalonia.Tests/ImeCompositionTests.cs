// (c) 输入法状态机：组合 → 提交。
//
// 这一条守的是"宿主报告的组合状态与内核的组合状态是同一份"。
// 症状很典型：候选窗出来了但组合区不显示（宿主没报组合），
// 或者组合区一直挂着不上屏（宿主报了组合却没报提交）。
//
// 反证：没有组合就直接来一段正文（英文/数字），**不能**进组合态。
// 这一条挡住的是"把所有输入都当成组合"的实现——那种实现下
// 用户敲英文会一直挂着组合区。

using System;
using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    public sealed class ImeCompositionTests
    {
        /// <summary>组合串进来 → 进入组合态，组合串就是它。</summary>
        [Fact]
        public void 组合串进来就进入组合态()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            Assert.False(harness.Host.IsComposing);
            Assert.Equal(string.Empty, harness.Host.CompositionText);

            harness.Host.ImeComposition("ni", 2);

            Assert.True(harness.Host.IsComposing);
            Assert.Equal("ni", harness.Host.CompositionText);
        }

        /// <summary>提交上来 → 组合态结束，组合串清空。</summary>
        [Fact]
        public void 提交上来就结束组合态()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            harness.Host.ImeComposition("ni", 2);
            Assert.True(harness.Host.IsComposing);

            harness.Host.ImeCommit("你");

            Assert.False(harness.Host.IsComposing);
            Assert.Equal(string.Empty, harness.Host.CompositionText);
        }

        /// <summary>
        /// 反证：没有组合就直接来正文 → 不能进组合态。
        /// </summary>
        [Fact]
        public void 反证_直接输入的正文不进组合态()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            harness.Host.ImeText("ab");

            Assert.False(harness.Host.IsComposing);
            Assert.Equal(string.Empty, harness.Host.CompositionText);
        }

        /// <summary>
        /// 组合状态变化这条出口也要真的响：宿主得知道内核进/出组合了。
        ///
        /// 触发口径是"真交互"：先点进文本格让编辑器进入编辑态，再喂组合串。
        /// 直接对没在打字的宿主喂组合串不算数——那时候内核没有编辑目标，
        /// 报"进组合了"只会让候选窗挂在一个没有预编辑文本的格子上。
        /// </summary>
        [Fact]
        public void 组合状态变化会通知宿主()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var seen = new System.Collections.Generic.List<bool>();
            harness.Host.CompositionStateChanged = flag => seen.Add(flag);

            int rowIndex = harness.RowIndexOfValueType(typeof(string));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串类型的属性");
            EnterEditTextCell(harness, rowIndex);

            harness.Host.ImeComposition("ni", 2);
            harness.Host.ImeCommit("你");

            Assert.True(seen.Count >= 2, "宿主一次也没收到组合状态变化");
            Assert.True(seen[0], "组合开始时没告诉宿主");
            Assert.True(seen[seen.Count - 1] == false, "提交之后没有告诉宿主组合结束了");
        }

        /// <summary>
        /// 反证：没有编辑目标时喂组合串 → 不能报"进组合了"。
        /// 这一条挡住的是"宿主自己在 ReportComposition 里无条件通知"那种实现——
        /// 那种实现下点空白处再切中文，候选窗会凭空冒出来。
        /// </summary>
        [Fact]
        public void 反证_没有编辑目标就不报进组合()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var seen = new System.Collections.Generic.List<bool>();
            harness.Host.CompositionStateChanged = flag => seen.Add(flag);

            harness.Host.ImeComposition("ni", 2);

            Assert.DoesNotContain(true, seen);
        }

        /// <summary>
        /// 正对照：组合期间宿主拿到插入符的设备矩形，而且它随组合串变长往右走。
        /// 候选窗（Avalonia 的 TextInputMethodClient）就靠这个矩形定位——
        /// 内核不产它，每条腿只能自己按几何反推，七个宿主七套反推。
        /// </summary>
        [Fact]
        public void 组合期间宿主拿到插入符矩形()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var carets = new System.Collections.Generic.List<SkiaSharp.SKRect>();
            harness.Host.CaretRectRequested = rect => carets.Add(rect);

            int rowIndex = harness.RowIndexOfValueType(typeof(string));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串类型的属性");
            EnterEditTextCell(harness, rowIndex);

            Assert.True(carets.Count >= 1, "点进文本格后宿主一个插入符矩形都没收到");
            Assert.True(carets[carets.Count - 1].Height > 0f, "插入符矩形没有高度，宿主没法拿它定位候选窗");

            harness.Host.ImeComposition("ni", 2);
            float x1 = carets[carets.Count - 1].Left;

            harness.Host.ImeComposition("nijiuhao", 8);
            float x2 = carets[carets.Count - 1].Left;

            Assert.True(x2 > x1,
                "组合串从 2 个字变到 8 个字，插入符矩形却没往右走（x1=" + x1 + "，x2=" + x2 +
                "）：候选窗会压在已经打出来的字上");
        }

        /// <summary>
        /// 反证：点复选格（没有插入符这种东西）→ 宿主不该收到插入符矩形。
        /// 这一条挡住"任何格子都报一个矩形"的实现。
        /// </summary>
        [Fact]
        public void 反证_复选格不报插入符矩形()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var carets = new System.Collections.Generic.List<SkiaSharp.SKRect>();
            harness.Host.CaretRectRequested = rect => carets.Add(rect);

            int rowIndex = harness.RowIndexOfValueType(typeof(bool));
            Assert.True(rowIndex >= 0, "样例模型里没有布尔类型的属性");
            SkiaSharp.SKRectI value = harness.ValueRect(rowIndex);
            harness.Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);

            Assert.Empty(carets);
        }

        /// <summary>点进某一行的值格，让它的编辑器进入编辑态。</summary>
        /// <param name="harness">测试台。</param>
        /// <param name="rowIndex">行下标。</param>
        private static void EnterEditTextCell(AvaloniaHarness harness, int rowIndex)
        {
            SkiaSharp.SKRectI value = harness.ValueRect(rowIndex);
            harness.Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);
        }
    }
}
