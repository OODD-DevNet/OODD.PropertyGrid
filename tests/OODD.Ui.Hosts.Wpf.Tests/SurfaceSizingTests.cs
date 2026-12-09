// 表面尺寸回落的源码级判据。
//
// 真机缺陷：UserControl 挂进 Border/网格卡片后，内部 Image（_surface）在 Loaded/SizeChanged
// 阶段长期保持 0×0（Stretch=Fill 但没有 Source 时不参与布局分配），RebuildBitmap 一看
// ActualWidth<1 就 return → 位图永远建不起来 → 整片自绘区空白（状态栏却有 28 行）。
// WpfHarness 直接调 RenderTo、绕过视觉树，测不到这条；所以这里用源码级事实钉死回落逻辑，
// 并配一条负对照（把回落两行删掉必须变红）。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.Ui.Hosts.Wpf.Tests
{
    /// <summary>自绘表面尺寸回落：surface 为 0 时必须用控件自身尺寸建位图。</summary>
    public sealed class SurfaceSizingTests
    {
        [Fact]
        public void RebuildBitmap_surface零尺寸时回落到控件尺寸()
        {
            string code = StripCommentsAndStrings(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LayerB", "WpfPropertyGridControl.cs")));

            // 先量 surface，再在 <1 时回落 ActualWidth/ActualHeight，最后才做 <1 的早退。
            int surfaceRead = code.IndexOf("_surface.ActualWidth", StringComparison.Ordinal);
            int fallbackW = code.IndexOf("dipW = ActualWidth", StringComparison.Ordinal);
            int fallbackH = code.IndexOf("dipH = ActualHeight", StringComparison.Ordinal);
            int guard = code.IndexOf("dipW < 1.0 || dipH < 1.0", StringComparison.Ordinal);

            Assert.True(surfaceRead >= 0, "没有先读 surface 尺寸");
            Assert.True(fallbackW > surfaceRead && fallbackH > surfaceRead,
                "surface 为 0 时没有回落到控件自身尺寸——真机上位图会永远建不起来");
            Assert.True(guard > fallbackH,
                "早退守卫必须排在回落之后，否则回落根本来不及执行");
        }

        private static string StripCommentsAndStrings(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool inLine = false, inBlock = false, inStr = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i], n = i + 1 < text.Length ? text[i + 1] : '\0';
                if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
                if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
                if (inStr) { if (c == '\\') { i++; } else if (c == '"') { inStr = false; } continue; }
                if (c == '/' && n == '/') { inLine = true; i++; continue; }
                if (c == '/' && n == '*') { inBlock = true; i++; continue; }
                if (c == '"') { inStr = true; continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
