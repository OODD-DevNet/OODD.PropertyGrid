// 第三十六批：六条重量层宿主腿的"窗口化弹层只画可见窗口"接线。
//
// 0.36 批的诚实边界：字体族有 228 个族名，内核只画 12 行窗口，但 WPF/Avalonia/Eto/WinUI/Uno/MAUI
// 的重量层按 Items 全量竖列表渲染（行高还用"总高 ÷ 全量项数"反推），于是弹层变成通天瀑或细线带。
// WinForms 本来就是对的：它认 IPopupWindowedListContent 并直接调内核 PaintContent。
//
// 修法：内核集中给出 DisplayItems / DisplayFirstIndex / DisplayItemCount / DisplayItemHeight，
// 六腿只消费这四项；点击侧 WPF 的 Tag 与 WinUI 的 LastFirstIndex 把窗口行号加回首项偏移，
// 其余四腿走表面坐标，由内核窗口化的 SelectAt/SelectVisibleAt 映射，天然正确。
//
// 判据性质同 CtrlXHostWiringTests / PopupHighlightHostWiringTests：重量层弹层窗口 headless 拿不到，
// 读拷进输出目录的壳层源码，剥注释后切方法体。关机制：把任一腿换回 request.Items 必红。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>六腿重量层是否只画窗口化内容给出的那一段候选项。</summary>
    public sealed class WindowedPopupHostWiringTests
    {
        private static string Shell(string leg, string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Shell", leg, file);
            Assert.True(File.Exists(path), "壳层源码没拷进输出目录：" + path);
            return StripCommentsAndStrings(File.ReadAllText(path));
        }

        private static string Body(string code, string signature)
        {
            int at = code.LastIndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法签名：" + signature);
            int open = code.IndexOf('{', at);
            Assert.True(open > at, "签名后面没有方法体：" + signature);

            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}')
                {
                    depth--;
                    if (depth == 0) return code.Substring(open, i - open + 1);
                }
            }
            throw new InvalidOperationException("方法体没闭合：" + signature);
        }

        private static void AssertWindow(string leg, string file, string signature, string redraw)
        {
            string body = Body(Shell(leg, file), signature);

            Assert.True(body.IndexOf("DisplayItems", StringComparison.Ordinal) >= 0,
                leg + "：渲染仍吃全量 Items，几百族名会挤成通天瀑（关机制：换回 request.Items 必红）");
            Assert.True(body.IndexOf("DisplayFirstIndex", StringComparison.Ordinal) >= 0,
                leg + "：没拿窗口首项偏移，滚动后高亮与命中会错位");
            Assert.True(body.IndexOf(redraw, StringComparison.Ordinal) >= 0,
                leg + "：正对照——渲染动作丢了，读到的不是真弹层方法");
        }

        [Fact]
        public void Wpf腿_只画窗口切片且Tag保留全量下标()
        {
            string file = "WpfPropertyGridControl.cs";
            AssertWindow("Wpf", file, "private void BuildPopupContent(PopupRequest request, int displayedIndex)", "Height = rowHeight");
            string body = Body(Shell("Wpf", file), "private void BuildPopupContent(PopupRequest request, int displayedIndex)");
            Assert.True(body.IndexOf("DisplayItemHeight", StringComparison.Ordinal) >= 0,
                "WPF：行高不能用总高 ÷ 全量项数反推");
            Assert.True(body.IndexOf("Tag = first + i", StringComparison.Ordinal) >= 0,
                "WPF：Tag 必须是全量下标，点击路径 SelectPopupItem 收的是全量下标");
        }

        [Fact]
        public void Avalonia腿_只画窗口切片()
        {
            AssertWindow("Avalonia", "AvaloniaPropertyGridControl.cs",
                "private void OpenPopupHost(PopupRequest request)", "_popupSurface.Update(");
        }

        [Fact]
        public void Avalonia弹层_绘制与命中同用内核行高()
        {
            string code = Shell("Avalonia", "AvaloniaPopupSurface.cs");
            foreach (string signature in new[] { "protected override void RecordFrame(SKCanvas canvas, double nativeScaling, int deviceWidth, int deviceHeight)",
                                                 "private int HitRow(Point point)" })
            {
                string body = Body(code, signature);
                Assert.True(body.IndexOf("_itemHeight", StringComparison.Ordinal) >= 0,
                    "Avalonia：" + signature + " 仍在用总高 ÷ 项数反推行高，绘制与命中会一起错位");
            }
        }

        [Fact]
        public void Eto腿_只画窗口切片且行高问内核()
        {
            const string signature = "private void OnPopupRequested(PopupRequest request)";
            AssertWindow("Eto", "EtoPropertyGridControl.cs", signature, "popup.Show(");
            string body = Body(Shell("Eto", "EtoPropertyGridControl.cs"), signature);
            Assert.True(body.IndexOf("ItemHeightOf()", StringComparison.Ordinal) >= 0,
                "Eto：行高必须走 ItemHeightOf（内核 DisplayItemHeight），不能按全量项数反推");
        }

        [Fact]
        public void WinUI腿_只画窗口切片且点击加回首项()
        {
            const string signature = "public bool TryShowPopup(PopupRequest request)";
            AssertWindow("WinUi", "WinUiPopupLayerLogic.cs", signature, "_window.ShowAt(");
            string code = Shell("WinUi", "WinUiPopupLayerLogic.cs");
            string pick = Body(code, "public bool OnWindowItemPicked(int index)");
            Assert.True(pick.IndexOf("LastFirstIndex + index", StringComparison.Ordinal) >= 0,
                "WinUI：窗口回报的相对行号必须加上 LastFirstIndex 才是全量下标");
        }

        [Fact]
        public void Uno腿_只画窗口切片且用内核行高()
        {
            const string signature = "private void BuildPopupRows(PopupRequest request, int displayedIndex)";
            AssertWindow("Uno", "UnoPropertyGridControl.cs", signature, "_popupContent.Children.Clear()");
            string body = Body(Shell("Uno", "UnoPropertyGridControl.cs"), signature);
            Assert.True(body.IndexOf("DisplayItemHeight", StringComparison.Ordinal) >= 0,
                "Uno：行高不能用总高 ÷ 全量项数反推");
        }

        [Fact]
        public void Maui腿_只画窗口切片()
        {
            AssertWindow("Maui", "MauiPropertyGridControl.cs",
                "private void OnPopupRequested(PopupRequest request)", "_popup.Update(");
        }

        /// <summary>
        /// 抢焦点的三个框架弹层（WPF Popup / Avalonia Popup / Uno Popup）会把滚轮吃掉，
        /// 到不了主表面，必须在弹层控件上补一条转发回内核的线；内核再按弹层语义
        /// 滚窗口或关层。无焦点弹层（WinForms/Eto/WinUI/MAUI）主窗滚轮本就到得了，不在此判据范围。
        /// </summary>
        [Theory]
        [InlineData("Wpf", "WpfPropertyGridControl.cs", "private void OnPopupMouseWheel(object sender, MouseWheelEventArgs e)", "_host.Wheel(")]
        [InlineData("Avalonia", "AvaloniaPropertyGridControl.cs", "private void OnPopupPointerWheeled(object? sender, PointerWheelEventArgs e)", "_host.Wheel(")]
        [InlineData("Uno", "UnoPropertyGridControl.cs", "private void OnPopupPointerWheelChanged(object sender, PointerRoutedEventArgs e)", "_host.Wheel(")]
        public void 抢焦点弹层_滚轮转发回内核(string leg, string file, string signature, string forward)
        {
            string body = Body(Shell(leg, file), signature);
            Assert.True(body.IndexOf(forward, StringComparison.Ordinal) >= 0,
                leg + "：抢焦点弹层没把滚轮转回内核，字体族弹层上滚不动（关机制：删掉转发行必红）");
            Assert.True(body.IndexOf("e.Handled = true", StringComparison.Ordinal) >= 0,
                leg + "：转发后要标记已处理，防止滚轮继续冒泡触发主表面二次滚动");
        }

        /// <summary>与 PopupLifecycleHostWiringTests 同一套扫描器：剥掉注释与字符串字面量。</summary>
        private static string StripCommentsAndStrings(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool block = false, line = false, str = false, chr = false, verbatim = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char n = i + 1 < text.Length ? text[i + 1] : '\0';
                if (line) { if (c == '\n') { line = false; sb.Append('\n'); } continue; }
                if (block) { if (c == '*' && n == '/') { block = false; i++; } continue; }
                if (str)
                {
                    if (!verbatim && c == '\\') { i++; continue; }
                    if (verbatim && c == '"' && n == '"') { i++; continue; }
                    if (c == '"') str = false;
                    continue;
                }
                if (chr) { if (c == '\\') { i++; continue; } if (c == '\'') chr = false; continue; }

                if (c == '/' && n == '/') { line = true; i++; continue; }
                if (c == '/' && n == '*') { block = true; i++; continue; }
                if (c == '@' && n == '"') { str = true; verbatim = true; i++; continue; }
                if (c == '"') { str = true; verbatim = false; continue; }
                if (c == '\'') { chr = true; continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
