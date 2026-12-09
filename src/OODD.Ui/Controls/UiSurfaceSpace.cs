// 坐标映射：控件树的 Bounds 一律是绝对（表面）坐标，唯一会改坐标的是滚动视口。
//
// 弹层要同时报两个矩形：树坐标（内核画轻量层用）与表面坐标（宿主开重量层、命中测试用）。
// 两者只差滚动偏移，差多少由视口自己说，内核不猜。

using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Controls
{
    /// <summary>能把内容坐标映射到表面坐标的容器。</summary>
    public interface ISurfaceSpace
    {
        /// <summary>把内容坐标（未滚动）下的矩形映射到表面坐标。</summary>
        SKRect MapToSurface(SKRect rect);
    }

    /// <summary>坐标映射工具。</summary>
    public static class UiSurfaceMapping
    {
        /// <summary>
        /// 把节点所在坐标系的矩形一路映射到表面坐标：从内往外逐层套用视口的映射。
        /// </summary>
        public static SKRect ToSurface(SKRect rect, UiWidget? node)
        {
            UiWidget? current = node;
            while (current != null)
            {
                UiWidget? parent = current.Parent;
                if (parent is ISurfaceSpace space) rect = space.MapToSurface(rect);
                current = parent;
            }
            return rect;
        }
    }
}
