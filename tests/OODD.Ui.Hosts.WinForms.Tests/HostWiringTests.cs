// (a) 像素取证 + (c) 输入法状态机 + (e) 弹层 + (f) 端到端写回。
//
// 这一条腿全部落在**纯逻辑层**上：离屏 SKSurface、无窗口、无消息循环。
// 框架壳那半边（GDI 贴图、按键表、IMM32 消息）由同目录的其它文件各自取证。
//
// 三条纪律：
//   1. 区域边界全部取自控件自己的布局（行控件的标签格 Bounds、编辑器 Bounds），
//      不写死像素坐标；
//   2. 阈值 247，且每个"这里没有"都配一条"这里确实有"——
//      否则整个渲染停了，空白表面一样能全过；
//   3. 期望值现场量取：行下标、编辑器实例、改前的值，都在断言当下读。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class HostWiringTests
    {
        // ---------- (a) 画面上到底有没有东西 ----------

        /// <summary>正对照：渲染一帧之后画面上有墨。</summary>
        [Fact]
        public void 渲染一帧之后画面上有墨()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            Assert.True(harness.Ink() > 0, "一帧画完，画面上一个墨点都没有——渲染根本没发生");
        }

        /// <summary>
        /// 反证：不调 RenderTo，画面上一个墨点都不能有。
        /// 这一条证明"墨点统计"真的有区分力。
        /// </summary>
        [Fact]
        public void 反证_不调RenderTo就没有墨()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());

            Assert.Equal(0, harness.Ink());
        }

        /// <summary>同一块表面上：画之前 0 墨，画之后有墨。</summary>
        [Fact]
        public void 同一块表面上_画之前没有墨_画之后有墨()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());

            int before = harness.Ink();
            harness.Render();
            int after = harness.Ink();

            Assert.Equal(0, before);
            Assert.True(after > before, "画了一帧之后墨点数没增加（before=" + before + "，after=" + after + "）");
        }

        /// <summary>标签格与值格两块都必须有墨：只有标签有墨说明编辑器没被画出来。</summary>
        [Fact]
        public void 标签格与值格里都必须有墨()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            int labelInk = 0;
            int valueInk = 0;
            int rows = 0;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = harness.Grid.RowWidgetAt(i);
                if (row == null || row.Editor == null) continue;

                labelInk += harness.Ink(harness.LabelRect(i));
                valueInk += harness.Ink(harness.ValueRect(i));
                rows++;
            }

            Assert.True(rows > 0, "一行都没物化，这条断言等于没测");
            Assert.True(labelInk > 0, "所有物化行的标签格里没有墨——画面上不是网格");
            Assert.True(valueInk > 0, "所有物化行的值格里没有墨——编辑器没被画出来");
        }

        /// <summary>
        /// 缩放只乘一次：200% 下画一帧，行标签按比例放大并仍在表面内。
        /// 乘了两遍的话画面会被裁掉右边一块，标签格反而落到画面外。
        /// </summary>
        [Fact]
        public void 两倍缩放下画面仍在同一块逻辑区域内()
        {
            using WinFormsHarness harness = new WinFormsHarness(
                new DeviceModel(), WinFormsHarness.SurfaceWidth, WinFormsHarness.SurfaceHeight);
            harness.Render(2f);

            int rowIndex = harness.FirstPlainRow();
            SKRectI device = harness.ToDeviceRect(harness.LabelRect(rowIndex));

            Assert.True(device.Left >= 0 && device.Right <= harness.PixelWidth,
                "标签格横向跑出表面了（left=" + device.Left + "，right=" + device.Right + "，表面宽=" + harness.PixelWidth + "）");
            Assert.True(device.Bottom <= harness.PixelHeight,
                "标签格纵向跑出表面了（bottom=" + device.Bottom + "，表面高=" + harness.PixelHeight + "）");
            Assert.True(harness.Ink(harness.LabelRect(rowIndex)) > 0, "两倍缩放下标签格里没有墨");
        }

        // ---------- (c) 输入法状态机 ----------

        /// <summary>组合串进来 → 进组合态；提交 → 出组合态。</summary>
        [Fact]
        public void 组合串进来进组合态_提交后出组合态()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());

            harness.Host.ImeComposition("ni", 2);
            Assert.True(harness.Host.IsComposing);
            Assert.Equal("ni", harness.Host.CompositionText);

            harness.Host.ImeCommit("你");
            Assert.False(harness.Host.IsComposing);
            Assert.Equal(string.Empty, harness.Host.CompositionText);
        }

        /// <summary>
        /// 反证：直接落盘的正文不进组合态。
        /// 这一条挡住"把所有输入都当组合"的实现——那种实现下用户敲英文会一直挂着组合区。
        /// </summary>
        [Fact]
        public void 反证_直接输入的正文不进组合态()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());

            harness.Host.ImeText("ab");

            Assert.False(harness.Host.IsComposing);
            Assert.Equal(string.Empty, harness.Host.CompositionText);
        }

        /// <summary>
        /// 组合状态变化这条出口要真的响：宿主得知道内核进/出组合了。
        /// 触发口径是"真交互"——先点进文本格让编辑器进入编辑态，再喂组合串。
        /// </summary>
        [Fact]
        public void 组合状态变化会通知宿主()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            int rowIndex = harness.RowIndexOfProperty(nameof(DeviceModel.Name));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串属性行");
            harness.ClickValueCell(rowIndex);

            harness.Host.ImeComposition("ni", 2);
            harness.Host.ImeCommit("你");

            Assert.True(harness.CompositionStates.Count >= 2, "宿主一次也没收到组合状态变化");
            Assert.True(harness.CompositionStates[0], "组合开始时没告诉宿主");
            Assert.False(harness.CompositionStates[harness.CompositionStates.Count - 1], "提交之后没说组合结束了");
        }

        /// <summary>
        /// 反证：没有编辑目标时喂组合串 → 不能报"进组合了"。
        /// 这一条挡住"宿主侧无条件通知"那种实现——那种实现下点空白处再切中文，
        /// 候选窗会凭空冒出来。
        /// </summary>
        [Fact]
        public void 反证_没有编辑目标就不报进组合()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            harness.Host.ImeComposition("ni", 2);

            Assert.DoesNotContain(true, harness.CompositionStates);
            Assert.Empty(harness.CaretRects);
        }

        /// <summary>
        /// 正对照：组合期间宿主拿到插入符的**设备矩形**，且它随组合串变长往右走。
        /// 候选窗就靠这个矩形定位——内核不产它，每条腿只能自己按几何反推，七条腿七套反推。
        /// </summary>
        [Fact]
        public void 组合期间宿主拿到插入符矩形()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            int rowIndex = harness.RowIndexOfProperty(nameof(DeviceModel.Name));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串属性行");
            harness.ClickValueCell(rowIndex);

            Assert.NotEmpty(harness.CaretRects);
            Assert.True(harness.CaretRects[harness.CaretRects.Count - 1].Height > 0f,
                "插入符矩形没有高度，宿主没法拿它定位候选窗");

            harness.Host.ImeComposition("ni", 2);
            float x1 = harness.CaretRects[harness.CaretRects.Count - 1].Left;

            harness.Host.ImeComposition("nijiuhao", 8);
            float x2 = harness.CaretRects[harness.CaretRects.Count - 1].Left;

            Assert.True(x2 > x1,
                "组合串从 2 个字变到 8 个字，插入符矩形却没往右走（x1=" + x1 + "，x2=" + x2 + "）：候选窗会压在已打出来的字上");
        }

        /// <summary>
        /// 反证：点复选格（没有插入符这种东西）→ 宿主不该收到插入符矩形。
        /// 这一条挡住"任何格子都报一个矩形"的实现。
        /// </summary>
        [Fact]
        public void 反证_复选格不报插入符矩形()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(bool));
            Assert.True(rowIndex >= 0, "样例模型里没有布尔属性行");
            harness.ClickValueCell(rowIndex);

            Assert.Empty(harness.CaretRects);
        }

        /// <summary>插入符矩形是设备像素：200% 下同一格子的矩形应比 100% 下宽。</summary>
        [Fact]
        public void 插入符矩形随缩放放大()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render(2f);

            int rowIndex = harness.RowIndexOfProperty(nameof(DeviceModel.Name));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串属性行");
            harness.ClickValueCell(rowIndex);

            Assert.NotEmpty(harness.CaretRects);
            SKRect caret = harness.CaretRects[harness.CaretRects.Count - 1];
            SKRectI value = harness.ToDeviceRect(harness.ValueRect(rowIndex));

            Assert.True(caret.Top >= value.Top - 2f && caret.Bottom <= value.Bottom + 2f,
                "两倍缩放下插入符跳出了值格（caret.Top=" + caret.Top + "，caret.Bottom=" + caret.Bottom +
                "，值格=" + value.Top + ".." + value.Bottom + "）");
        }

        // ---------- (e) 重量层弹层 ----------

        /// <summary>
        /// 点枚举行的值格 → 内核发出弹层请求，且锚点下标就是这一行。
        /// 锚点靠纯逻辑层的 SyncPopupAnchors 刷出来，不是宿主按几何反推——
        /// 反推在等高行下凑巧对，不等高行就认错格子。
        /// </summary>
        [Fact]
        public void 点枚举行会发出带锚点的弹层请求()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有枚举属性行");
            harness.ClickValueCell(rowIndex);

            Assert.Single(harness.PopupRequests);
            PopupRequest request = harness.PopupRequests[0];
            Assert.Equal(rowIndex, request.OwnerCellIndex);
            Assert.Equal(Enum.GetNames(typeof(RunMode)).Length, request.Items.Count);

            // 100% 时两个矩形必须重合：乘两次会直接体现为设备矩形是逻辑矩形的四倍面积。
            Assert.Equal(request.LogicalRect.Left, request.DeviceRect.Left, 3);
            Assert.Equal(request.LogicalRect.Bottom, request.DeviceRect.Bottom, 3);
        }

        /// <summary>
        /// 弹层矩形只乘一次缩放：设备矩形 = 逻辑矩形 × scale。
        /// 内核乘一次，宿主再乘一次的话，200% 下候选列表会打到隔壁格子去。
        /// </summary>
        [Fact]
        public void 弹层矩形按缩放只乘一次()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render(2f);

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有枚举属性行");
            harness.ClickValueCell(rowIndex);

            Assert.Single(harness.PopupRequests);
            PopupRequest request = harness.PopupRequests[0];

            Assert.Equal(request.LogicalRect.Left * 2f, request.DeviceRect.Left, 1f);
            Assert.Equal(request.LogicalRect.Width * 2f, request.DeviceRect.Width, 1f);
            Assert.Equal(request.LogicalRect.Height * 2f, request.DeviceRect.Height, 1f);
        }

        /// <summary>
        /// 宿主开不出重量层时内核不能假装开成了：请求照样发，但本层要如实返回 false。
        /// </summary>
        [Fact]
        public void 反证_壳层没接上时开重量层就是失败()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());

            // 刻意不设 HeavyPopupProvider：框架壳还没接上。
            Assert.False(harness.Host.TryOpenPopup(new PopupRequest
            {
                DeviceRect = new SKRect(0f, 0f, 100f, 40f),
                Items = new List<string> { "A" }
            }));
        }

        /// <summary>
        /// 选一项 → 值写回模型；收弹层 → 宿主侧收到关闭通知。
        /// 关闭这一条挡住"只藏窗口不清内核状态"的实现：
        /// 那种实现下选完一项之后的第一下点空会被弹层吃掉。
        /// </summary>
        [Fact]
        public void 弹层里选一项会写回模型且关闭会通知宿主()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有枚举属性行");
            RunMode before = model.Mode;

            harness.ClickValueCell(rowIndex);
            Assert.Single(harness.PopupRequests);

            IReadOnlyList<string> items = harness.PopupRequests[0].Items;
            Assert.True(items.Count > 1, "候选项只有一项，选谁都看不出写回有没有发生");
            int target = items.Count - 1;

            Assert.True(harness.Host.SelectPopupItem(target));
            Assert.NotEqual(before, model.Mode);

            harness.Host.ClosePopup();
            Assert.Equal(1, harness.PopupClosedCount);
        }

        /// <summary>
        /// 反证：没有弹层开着时 SelectPopupItem 必须返回 false，不能凭空写值。
        /// </summary>
        [Fact]
        public void 反证_没开弹层时选不中项()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            Assert.False(harness.Host.SelectPopupItem(0));
            Assert.Equal(RunMode.Auto, model.Mode);
        }

        // ---------- (f) 端到端写回 ----------

        /// <summary>
        /// 点进文本格 → 敲正文 → 回车：值必须真的落到模型上。
        /// 这条是整条腿的总验收：WM_CHAR 那一路的正文最终有没有变成模型的一次写入。
        /// </summary>
        [Fact]
        public void 文本格打字再回车会真的写进模型()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            int rowIndex = harness.RowIndexOfProperty(nameof(DeviceModel.Name));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串属性行");
            string before = model.Name;

            harness.ClickValueCell(rowIndex);
            TextEditor? editor = harness.Grid.GetEditor(rowIndex) as TextEditor;
            Assert.True(editor != null, "字符串属性行的编辑器不是文本编辑器");

            harness.Host.ImeText("Q7");
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));

            Assert.NotEqual(before, model.Name);
            // 用 Ordinal 而不是 Assert.Contains：后者两参重载走区域敏感的比较，
            // 大小写折叠会把"打进去的到底是哪几个字码"这件事糊掉。
            Assert.True(model.Name.IndexOf("Q7", StringComparison.Ordinal) >= 0,
                "输入的正文没有落到模型上：Name=" + model.Name);
        }

        /// <summary>
        /// 反证：没有编辑目标时敲正文不能改模型。
        /// 这一条挡住"宿主把字符直接塞进当前行"的实现——用户切走焦点之后还在改值。
        /// </summary>
        [Fact]
        public void 反证_没进编辑态打字不改模型()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            string before = model.Name;
            harness.Host.ImeText("Q7");
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Equal(before, model.Name);
        }

        /// <summary>
        /// 剪贴板出口：宿主要读写得走宿主给的那两个出口，而不是框架的静态剪贴板。
        /// 无头取证就落在这个假剪贴板上；真窗口上接的是系统剪贴板，同一对出口。
        /// </summary>
        [Fact]
        public void 剪贴板读写都走宿主出口()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());

            harness.Host.SetClipboardText("一号泵");
            Assert.Equal("一号泵", harness.Clipboard.Read());
            Assert.Equal("一号泵", harness.Host.GetClipboardText());
        }

        /// <summary>
        /// 反证：出口没接上时不能炸，也不能凭空读出一段文本。
        /// 这一条挡住"出口为 null 就直接 NPE"和"读不到就返回上一个宿主的残留"两种实现。
        /// </summary>
        [Fact]
        public void 反证_出口没接上时既不炸也不漏()
        {
            WinFormsPropertyGridHost host = new WinFormsPropertyGridHost(new DeviceModel());

            host.SetClipboardText("x");
            Assert.Equal(string.Empty, host.GetClipboardText());

            host.Dispose();
        }

        /// <summary>
        /// 交互之后内核必须要求重绘，否则画面不会跟进（D2 死锁的防线）。
        /// 现在"请宿主安排重绘"走独立的 kick 通道（RepaintRequested），
        /// 与帧尾的脏区报告（InvalidateRects）分离——交互立刻触发的是前者。
        /// 反照样是这一条：一帧画完、没有交互时不该再推一次（Idle 负对照见内核契约测试）。
        /// </summary>
        [Fact]
        public void 交互之后要求重绘()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();
            harness.RepaintRequests = 0;
            harness.InvalidateRects.Clear();

            harness.ClickValueCell(harness.FirstPlainRow());

            Assert.Equal(1, harness.RepaintRequests);
        }

        /// <summary>
        /// 一轮之内的多次输入只推一次重绘请求：一次滚轮、一串按键
        /// 不应该各自排一次 WM_PAINT（合并成一次绘制是这条腿的口径）。
        /// kick 通道一帧至多触发一次（连续的输入消息合并成一次唤醒）。
        /// </summary>
        [Fact]
        public void 连续输入合并成一次重绘请求()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render();
            harness.RepaintRequests = 0;
            harness.InvalidateRects.Clear();

            int rowIndex = harness.FirstPlainRow();
            SKRectI value = harness.ValueRect(rowIndex);
            for (int i = 0; i < 5; i++)
            {
                harness.Host.PointerMove(value.Left + 6f + i, value.Top + value.Height * 0.5f);
            }

            Assert.True(harness.RepaintRequests <= 1,
                "五次输入推出了 " + harness.RepaintRequests + " 次重绘请求：绘制会被排成一串");
        }

        /// <summary>
        /// 指针坐标换算只除一次：200% 下点某一行，选中的就是那一行，不是上一行或下一行。
        /// 这条挡住"宿主又按 DPI 除了一遍"或"漏除"的实现——
        /// 漏除时点击整体偏下（点第二行选到第五行），多除一次整体偏上，两种都不报错。
        /// </summary>
        [Fact]
        public void 两倍缩放下点的还是点的那一行()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Render(2f);

            int boolRow = harness.RowIndexOfValueType(typeof(bool));
            int intRow = harness.RowIndexOfValueType(typeof(int));
            Assert.True(boolRow >= 0 && intRow >= 0 && boolRow != intRow, "样例模型里找不到两行不同类型");

            SKRectI first = harness.ValueRect(boolRow);
            harness.Host.PointerDown(first.Left + 6f, first.Top + first.Height * 0.5f, PointerButton.Primary);
            Assert.Equal(boolRow, harness.Grid.ActiveRowIndex);

            SKRectI second = harness.ValueRect(intRow);
            harness.Host.PointerDown(second.Left + 6f, second.Top + second.Height * 0.5f, PointerButton.Primary);
            Assert.Equal(intRow, harness.Grid.ActiveRowIndex);
        }

        // ---------- 生命周期 ----------

        /// <summary>
        /// 释放要幂等：框架壳在窗口关闭时会再收一次，using 那块还会收第二次。
        /// 这条没有断言——第二次 Dispose 抛出异常本身就是失败。
        /// </summary>
        [Fact]
        public void 重复释放不炸()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Host.Dispose();
        }
    }
}
