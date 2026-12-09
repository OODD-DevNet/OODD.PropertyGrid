// 矩形口径：把"有没有面积"和"是不是哨兵矩形"分成两件事。
//
// SkiaSharp 的 IsEmpty 只对**全零**矩形为真，零宽零高不算空——实测：
//   new SKRectI(0, 0, 0, 10).IsEmpty == false
//   new SKRectI(0, 0, 10,  0).IsEmpty == false
//   new SKRectI(5, 5, 5,  9).IsEmpty == false
//   new SKRectI(0, 0, 0,  0).IsEmpty == true
// 拿 IsEmpty 当"这块地方有没有东西"用，零宽的脏区会一路漏到宿主那里，
// 而宿主拿到的仍是一块画不出东西的区域——这种脏区既不减工作量也不该存在。
//
// 全零矩形在宿主契约里还有另一层含义：SKRectI.Empty 表示"整面重绘"
// （插入符闪烁这类动画不知道自己占多大地方时用它）。这两种语义必须分开写，
// 否则"空"这个字在同一个内核里就有两个意思。

using SkiaSharp;

namespace OODD.Ui.Core
{
    /// <summary>矩形口径。</summary>
    public static class UiRects
    {
        /// <summary>矩形有没有面积。零宽或零高都算没有。</summary>
        /// <param name="rect">设备像素矩形。</param>
        /// <returns>是否覆盖到至少一个像素。</returns>
        public static bool HasArea(SKRectI rect)
        {
            return rect.Width > 0 && rect.Height > 0;
        }

        /// <summary>矩形有没有面积。零宽或零高都算没有。</summary>
        /// <param name="rect">逻辑坐标矩形。</param>
        /// <returns>是否覆盖到至少一个像素。</returns>
        public static bool HasArea(SKRect rect)
        {
            return rect.Width > 0f && rect.Height > 0f;
        }

        /// <summary>是不是"范围未指定"的哨兵矩形（宿主契约里表示整面重绘）。</summary>
        /// <param name="rect">设备像素矩形。</param>
        /// <returns>是否为全零矩形。</returns>
        public static bool IsUnspecified(SKRectI rect)
        {
            return rect.Left == 0 && rect.Top == 0 && rect.Right == 0 && rect.Bottom == 0;
        }

        /// <summary>是不是"范围未指定"的哨兵矩形。</summary>
        /// <param name="rect">逻辑坐标矩形。</param>
        /// <returns>是否为全零矩形。</returns>
        public static bool IsUnspecified(SKRect rect)
        {
            return rect.Left == 0f && rect.Top == 0f && rect.Right == 0f && rect.Bottom == 0f;
        }
    }
}
