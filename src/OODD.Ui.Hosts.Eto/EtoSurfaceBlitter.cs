// Eto 宿主适配 · 贴图（**框架壳层**）。
//
// 这一层只有一件事：**用 (source, destination) 那条重载把位图贴到宿主 Graphics 上**。
//
// 为什么不能图省事用 DrawImage(image, x, y)：
// 反编译 Eto.WinForms 看到那条重载走的是 GDI+ 的 `DrawImage(Image, float, float)`——
// 它按**图像自身分辨率**换算物理尺寸。PerMonitorV2 下 hdc 的 DpiX 是 192（200%），
// 而新建位图的 DpiX 是 96，于是直接贴**只画出半幅**。
// 现象很像"内容偏上/偏小"，很容易被误判成缩放换算错误——FINDINGS 第 3 条记的就是这个。
//
// (source, destination) 那条后端会翻成
// `Graphics.DrawImage(img, destRect, srcRect, GraphicsUnit.Pixel)`：像素对像素，1:1。
//
// 这条纪律是**可机检**的：tests/OODD.Ui.Hosts.Eto.Tests/BlitOverloadTests.cs
// 直接读本方法的 IL，断言它调的是 DrawImage(Image, RectangleF, RectangleF)，
// 而不是 DrawImage(Image, float, float)——写错了测试立刻红。
// （Eto 的 Graphics 是个 Widget，构造函数就要 Platform.Instance，无头环境造不出来，
//  所以"假 Graphics 记录调用参数"那条路在本腿上走不通，只能查 IL。）

using Eto.Drawing;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// 把 Eto 位图贴到 Eto 的绘制上下文上。
    /// </summary>
    public static class EtoSurfaceBlitter
    {
        /// <summary>
        /// 按 (source, destination) 重载贴图。像素对像素。
        /// </summary>
        /// <param name="graphics">宿主的绘制上下文。</param>
        /// <param name="image">要贴的位图。</param>
        /// <param name="source">源矩形（位图坐标）。</param>
        /// <param name="destination">目标矩形（宿主坐标）。</param>
        public static void Blit(Graphics graphics, Image image, RectangleF source, RectangleF destination)
        {
            if (graphics == null) return;
            if (image == null) return;
            graphics.DrawImage(image, source, destination);
        }
    }
}
