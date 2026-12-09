// (b) IME 与插入符取证：宿主是内核矩形与内核组合态的**消费者**，不是第二处真相。
//
// 这一组断言守的是 2026-11 那次与 WinForms 腿对齐的结果：
//   · 插入符设备矩形由内核产出（UiEventHandler.PushCaretToDevice →
//     UiHostBase.SetCaretDeviceRect → WpfPropertyGridHost.OnCaretDeviceRect），
//     本腿以前另有一份"按焦点格几何反推"的算法每帧覆盖它——那一份已经删掉，
//     这里钉住"删了之后内核这一路仍然完整到达宿主"；
//   · 组合态通知只在内核钩子上发一次，输入法的每一路回程不再各自补发一遍。
//
// 三条测试纪律（与 PixelInkTests 同一口径）：
//   1. 期望值在断言当下从被测对象上量（值格矩形、行下标现场读），不写死记忆里的数字；
//   2. 每条"这里没有"的断言都配一条"这里确实有"的正对照，且在同一份装置上量；
//   3. 不写不可能失败的断言——每条断言都先想清楚哪一处实现退回去会让它红。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.Ui.Hosts.Wpf.Tests
{
    /// <summary>(b) 插入符矩形与组合态：内核产出、宿主消费。</summary>
    public sealed class ImeCaretTests
    {
        /// <summary>
        /// 只把内核焦点交给网格时，宿主一个插入符矩形都不该收到：
        /// 焦点变了不等于有插入符，插入符只在内核推矩形时才有位置。
        /// 正对照在同一条测试里：点到值格（内核的 HandleRowPointerDown 会认领这一格），
        /// 同一个出口必须收到矩形。
        /// </summary>
        [Fact]
        public void 仅给焦点不产生插入符_进入编辑后内核才推矩形()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            harness.Host.FocusGrid();
            Assert.Empty(harness.CaretRects);

            // 正对照：点到值格——这一格进入编辑态，内核算得出插入符，同一个出口必须收到矩形。
            int row = EditableTextRow(harness);
            ClickValueCell(harness, row);

            Assert.True(harness.Grid.IsEditing, "正对照失效：点进文本格之后这一格没在编辑");
            Assert.NotEmpty(harness.CaretRects);
        }

        /// <summary>
        /// 内核推下来的矩形原样到达宿主事件出口，且确实落在该值格的那一条横带上。
        /// 期望值当场从被测网格上量：行控件的编辑器 Bounds → 表面坐标 → 乘本帧缩放。
        /// </summary>
        [Fact]
        public void 内核给的插入符落在值格设备带上()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);

            SKRect caret = LastCaret(harness);
            SKRectI valueDevice = harness.ToDeviceRect(harness.ValueRect(row));

            Assert.True(caret.Height > 0f, "内核查到的插入符高度为 0，这条断言等于没测");
            Assert.True(caret.Left >= valueDevice.Left - 2 && caret.Right <= valueDevice.Right + 2,
                "插入符 x 跑出了值格（caret=" + caret + ", 值格设备带=" + valueDevice + "）");
            Assert.True(Math.Abs(caret.Top - valueDevice.Top) <= 2f && Math.Abs(caret.Bottom - valueDevice.Bottom) <= 2f,
                "插入符 y 与值格上下缘对不上（caret=" + caret + ", 值格设备带=" + valueDevice + "）");
        }

        /// <summary>
        /// 插入符的 x 随文本前进，且前进量取自字形宽度而不是固定步长。
        /// 反证目标：本腿那份被删掉的反推里有"取值格左缘 + 4"的兜底常数，
        /// 常数版与真整形版的差别就在这里量得出来。
        /// </summary>
        [Fact]
        public void 插入符按字形宽度前进()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);
            float start = LastCaret(harness).Left;

            harness.Host.ImeText("iii");
            float afterNarrow = LastCaret(harness).Left;
            harness.Host.ImeText("WWW");
            float afterWide = LastCaret(harness).Left;

            Assert.True(afterNarrow > start, "输入三个窄字符后插入符没有前进（start=" + start + "）");
            Assert.True(afterWide > afterNarrow, "输入三个宽字符后插入符没有前进（narrow=" + afterNarrow + "）");

            float narrow = afterNarrow - start;
            float wide = afterWide - afterNarrow;
            Assert.True(wide > narrow,
                "宽字符的推进量不比窄字符大——推进量像是固定常数而不是字形宽度（narrow=" + narrow + ", wide=" + wide + "）");
        }

        /// <summary>
        /// 失焦时宿主把记住的矩形归零并广播一次。
        /// 这是内核留下的空档：PushCaretToDevice 在"没有插入符"时直接 return，
        /// 从不推空矩形，所以消费方不清就等于把旧位置当成当前插入符。
        /// </summary>
        [Fact]
        public void 失焦把插入符矩形归零()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);
            Assert.NotEmpty(harness.CaretRects);
            int before = harness.CaretRects.Count;

            harness.Host.BlurGrid();

            Assert.Equal(before + 1, harness.CaretRects.Count);
            Assert.True(harness.CaretRects[harness.CaretRects.Count - 1].IsEmpty,
                "失焦后广播的不是空矩形（" + harness.CaretRects[harness.CaretRects.Count - 1] + "）");
            Assert.True(harness.Host.CaretDeviceRect.IsEmpty,
                "失焦后宿主还留着上一次的插入符矩形（" + harness.Host.CaretDeviceRect + "）");
        }

        /// <summary>
        /// 内核没接住组合串时，宿主一个组合态都不能报。
        /// 这一条钉的是删掉的第二次通知：ImeComposition 尾部那句 NotifyCompositionState
        /// 只看基座那个"报告进来就置真"的标志位，内核有没有 StartComposition 它不知道，
        /// 于是宿主会替内核宣布"我在组合中"。
        /// 正对照在下一条测试里：有编辑格接住时同一个调用必须报出 true。
        /// </summary>
        [Fact]
        public void 内核没接住组合时宿主不报组合态()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            // 没有焦点格、没有编辑器接住这笔组合。
            harness.Host.ImeComposition("nihao", 5);

            Assert.Empty(harness.CompositionStates);
        }

        /// <summary>
        /// 组合的正路：进入编辑态后 pre-edit 报一次 true，提交报一次 false，各只一次。
        /// 提交路径尤其要数得准——内核的 OnCompositionCompleted 是无条件 EndComposition 的，
        /// 宿主再补发一次就成了两次。
        /// </summary>
        [Fact]
        public void 组合开始与提交各通知一次()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);

            harness.Host.ImeComposition("ni", 2);
            harness.Host.ImeComposition("nihao", 5);
            Assert.Single(harness.CompositionStates);
            Assert.True(harness.CompositionStates[0], "第一次组合通知报的是 false，组合根本没进去");

            harness.Host.ImeCommit("你好");
            Assert.Equal(2, harness.CompositionStates.Count);
            Assert.False(harness.CompositionStates[1], "提交之后组合态没有落回 false");
            Assert.False(harness.Host.IsComposing, "提交之后基座还认为在组合中");
        }

        /// <summary>
        /// 直输正文不制造组合态：内核这一路只在"上一笔组合还挂着"时收掉它。
        /// </summary>
        [Fact]
        public void 直输正文不进入组合态()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);

            harness.Host.ImeText("abc");
            Assert.Empty(harness.CompositionStates);
            Assert.False(harness.Host.IsComposing, "直输正文之后基座认为在组合中");

            // 正对照：先组合再直输，这一次必须把组合态收掉（收在基座钩子上，一次）。
            harness.Host.ImeComposition("ni", 2);
            harness.Host.ImeText("a");
            Assert.Equal(2, harness.CompositionStates.Count);
            Assert.True(harness.CompositionStates[0], "组合开始没报 true");
            Assert.False(harness.CompositionStates[1], "直输正文没把挂着的组合收掉");
        }

        /// <summary>
        /// 摆放函数拿到的必须是内核给的那个矩形，而且只做"除以 scale"这一件事。
        /// 点击落在值格中间，内核的插入符就该在中间（PlaceCaret 按点击位置摆光标）——
        /// 这一条同时否掉"宿主给个常数位置"的写法：常数版不管点哪都落在同一个 x 上。
        /// 期望值全部从内核给的设备矩形现算，不是抄一个记下来的数。
        /// </summary>
        [Fact]
        public void 摆放结果取自内核而不是宿主估算()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);

            SKRect caretDevice = harness.Host.CaretDeviceRect;
            SKRectI value = harness.ValueRect(row);
            Assert.True(caretDevice.Height > 0f, "内核没推来过插入符，这条判据没有对象");
            Assert.True(caretDevice.Left > value.Left,
                "插入符 x 贴在值格左缘上——那是被删掉的宿主估算的落点，不是内核按点击位置查到的光标（caret="
                    + caretDevice.Left + ", 值格左=" + value.Left + "）");
            Assert.True(caretDevice.Right <= value.Right,
                "插入符跑出值格右缘了（caret=" + caretDevice + ", 值格=" + value + "）");

            Assert.True(
                WpfImePlacement.TryGetProxyPosition(caretDevice, 1f, out double x, out double y),
                "内核查到了插入符，摆放函数却判成没得锚");

            // scale=1：设备像素就是 DIP，一个数都不该动。
            Assert.Equal(caretDevice.Left, x, 6);
            Assert.Equal(caretDevice.Top - WpfImePlacement.GapAboveCaret, y, 6);

            // scale=2：只除一次。除两遍（或又乘了一次）在这里就会露出来。
            Assert.True(WpfImePlacement.TryGetProxyPosition(caretDevice, 2f, out double halfX, out double halfY));
            Assert.Equal(caretDevice.Left / 2.0, halfX, 6);
            Assert.Equal(caretDevice.Top / 2.0 - WpfImePlacement.GapAboveCaret, halfY, 6);
        }

        /// <summary>
        /// 点到只读文本格时一个插入符矩形都不该有——哪怕键盘焦点随后才落到输入法代理上。
        /// 这条序列是真机序列：壳层的按下处理先 Keyboard.Focus(代理) 再把指针事件交给宿主，
        /// 代理的 GotKeyboardFocus 回调随后才调 FocusGrid()。
        /// 内核这一路确实什么都不推：只读格进不了编辑态，网格的 CaretLogicalRect 是空矩形，
        /// 而 PushCaretToDevice 遇到空矩形直接 return（连空矩形都不推）。
        /// 对齐之前挂在 FocusGrid 里的那次反推就不分只读与否：
        /// 它按当前焦点格（点击已经把这一格变成当前格）的编辑器 Bounds 一律算得出一个位置，
        /// 候选窗于是挂在一个根本没有光标的格子上。
        /// 正对照：换成可写的格子，同样的"点击 + 交焦点"就必须推来一个真矩形。
        /// </summary>
        [Fact]
        public void 只读文本格不产生插入符()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int readOnlyRow = ReadOnlyTextRow(harness);
            ClickValueCell(harness, readOnlyRow);
            harness.Host.FocusGrid();

            Assert.False(harness.Grid.IsEditing, "正对照前提不成立：只读格被当成可编辑格用了");
            Assert.Equal(readOnlyRow, harness.Grid.ActiveRowIndex);
            Assert.Empty(harness.CaretRects);

            // 正对照：同一份装置、同样的"点击 + 交焦点"，可写的格子就得推来矩形。
            int writableRow = EditableTextRow(harness);
            ClickValueCell(harness, writableRow);
            harness.Host.FocusGrid();
            Assert.NotEmpty(harness.CaretRects);
            Assert.True(LastCaret(harness).Height > 0f, "正对照推来的矩形没有高度，上面的空判据就站不住");
        }

        /// <summary>
        /// 渲染帧不产生插入符矩形：绘制是绘制，IME 是 IME。
        /// 对齐之前这条腿是"每帧之后重算一次插入符"，画一帧就广播一次位置；
        /// 现在插入符只由内核的输入路径推，画多少帧都不该多出一条矩形。
        /// 正对照：先有一次真输入（点进可写格），拿它当下记录的条数作基线。
        /// </summary>
        [Fact]
        public void 多画几帧不会多推插入符()
        {
            using WpfHarness harness = new WpfHarness(new DeviceModel());
            harness.Render();

            int row = EditableTextRow(harness);
            BeginEditing(harness, row);
            int pushed = harness.CaretRects.Count;
            Assert.True(pushed > 0, "正对照失效：进入编辑态后内核一次都没推过插入符");

            harness.Render();
            harness.Render();
            harness.Render();

            Assert.Equal(pushed, harness.CaretRects.Count);
        }

        // ---------- 摆放换算（纯函数那一层） ----------

        /// <summary>
        /// 摆放换算是纯消费：拿内核给的设备矩形只除一次 scale，不乘、不测字。
        /// 期望值由同一条式子在断言当下算出，而不是抄一个记下来的数。
        /// </summary>
        [Fact]
        public void 代理摆放只除不乘()
        {
            const float scale = 2f;
            SKRect caret = new SKRect(120f, 64f, 122f, 88f);

            bool ok = WpfImePlacement.TryGetProxyPosition(caret, scale, out double x, out double y);

            Assert.True(ok, "有高度的插入符矩形被判成\"没得锚\"");
            Assert.Equal(caret.Left / scale, x, 6);
            Assert.Equal(caret.Top / scale - WpfImePlacement.GapAboveCaret, y, 6);

            // 反证的正对照配套：换一档 scale，同一个矩形必须落在不同的 DIP 上
            // （若换算被写死或乘了两遍，这一条就分不出来）。
            Assert.True(WpfImePlacement.TryGetProxyPosition(caret, 1f, out double x1, out double y1));
            Assert.NotEqual(x, x1);
            Assert.Equal(caret.Left, x1, 6);
        }

        /// <summary>
        /// 空矩形没得锚：返回 false，且把代理收回原点（0,0），绝不拿 0 高当插入符。
        /// 正对照就是上一条里那个真有高度的矩形。
        /// </summary>
        [Fact]
        public void 没有插入符时不锚代理()
        {
            bool ok = WpfImePlacement.TryGetProxyPosition(SKRect.Empty, 2f, out double x, out double y);

            Assert.False(ok, "空矩形被当成了可锚定的插入符");
            Assert.Equal(0.0, x);
            Assert.Equal(0.0, y);

            Assert.True(WpfImePlacement.TryGetProxyPosition(new SKRect(4f, 4f, 6f, 20f), 2f, out _, out _),
                "正对照：真有高度的矩形也没锚上——这条判据把两种情况混成一样了");
        }

        /// <summary>越过表面的插入符（负坐标）不得把代理摆到负 DIP 上。</summary>
        [Fact]
        public void 摆放结果不为负()
        {
            bool ok = WpfImePlacement.TryGetProxyPosition(new SKRect(-40f, -8f, -38f, 12f), 1f, out double x, out double y);

            Assert.True(ok, "有高度的矩形被判成没得锚");
            Assert.Equal(0.0, x);
            Assert.Equal(0.0, y);
        }

        // ---------- 内部装置 ----------

        /// <summary>
        /// 找到第一个"值格是可写字人格"的行下标。
        /// 现场量取：读的是网格当前物化出来的行控件，不是记忆里的行号。
        /// </summary>
        private static int EditableTextRow(WpfHarness harness)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = harness.Grid.RowWidgetAt(i);
                if (row == null) continue;
                if (row.Editor is TextEditor text && !text.IsReadOnly) return i;
            }

            throw new InvalidOperationException("一个可写字人格都没有（一行都没物化？）");
        }

        /// <summary>找到第一个"值格是只读字人格"的行下标（现场量取，不写死行号）。</summary>
        private static int ReadOnlyTextRow(WpfHarness harness)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = harness.Grid.RowWidgetAt(i);
                if (row == null) continue;
                if (row.Editor is TextEditor text && text.IsReadOnly) return i;
            }

            throw new InvalidOperationException("一个只读字人格都没有（模型里 Get-only 属性被摘掉了？）");
        }

        /// <summary>把指针按在某一行的值格中心（逻辑坐标＝表面坐标）。</summary>
        private static void ClickValueCell(WpfHarness harness, int rowIndex)
        {
            // 先渲染一帧才有 ScaleFactor 与布局；指针坐标本来就是逻辑单位（DIP）。
            SKRectI value = harness.ValueRect(rowIndex);
            float x = (value.Left + value.Right) * 0.5f;
            float y = (value.Top + value.Bottom) * 0.5f;

            harness.Host.PointerDown(x, y, PointerButton.Primary);
            harness.Host.PointerUp(x, y);
        }

        /// <summary>
        /// 点到某一文本格并把这一格交给内核焦点。
        /// 点进文本格本身就让编辑器进入编辑态（内核的 HandleRowPointerDown 会认领它），
        /// 于是插入符在这一步就该由内核推下来——不需要按键、不需要宿主补算。
        /// </summary>
        private static void BeginEditing(WpfHarness harness, int rowIndex)
        {
            harness.Host.FocusGrid();
            ClickValueCell(harness, rowIndex);
            if (!harness.Grid.IsEditing)
                throw new InvalidOperationException("第 " + rowIndex + " 行没能进入编辑态，后面的断言都会失去意义");
        }

        /// <summary>宿主收到的最后一个插入符矩形。</summary>
        private static SKRect LastCaret(WpfHarness harness)
        {
            Assert.NotEmpty(harness.CaretRects);
            return harness.CaretRects[harness.CaretRects.Count - 1];
        }
    }
}
