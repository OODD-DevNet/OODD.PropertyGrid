// 窗口化列表弹层：候选几百条（系统字体族）装不下一个不滚动的弹层。
//
// 为什么单开一个接口而不是往 IPopupContent 加成员：那条接口有 5 个实现者，
// 其中 3 个是测试假件，加成员等于把假件全牵连一遍；而且"需要滚动窗口"
// 并不是每个弹层都需要的最低要求——下拉/flags/日历的条目数都是个位数。
// 只挂在这条路上，认得它的内容才有窗口行为。
//
// 滚轮语义的分界也挂在这条契约上：内容认滚轮（WheelScroll 返回 true）＝滚弹层
// 自己的可见窗口，弹层留着；内容不认＝老契约，滚轮是三条关闭路径之一。
// 判定收口在 PopupLayerManager.WheelScroll，输入处理器与重量层宿主问的是同一个口，
// 不会出现"轻量层滚了、重量层却关了"两套语义。
//
// 命中映射必须归内容自己算（SelectVisibleAt）：可见窗口里有第 0..N-1 行，
// 但它们对应的是 Items[FirstVisible..]，管理器"点 y 除行高"的全量下标数学
// 会把窗口第 3 行当成 Items[3]——滚动一格之后就是选错行。

using System.Collections.Generic;
using SkiaSharp;

namespace OODD.Ui.Layer
{
    /// <summary>带可见窗口的列表弹层：窗口滚动归内容，命中映射与绘制同一份几何。</summary>
    public interface IPopupWindowedListContent : IPopupContent
    {
        /// <summary>可见窗口的容量（条）。弹层高度按它算，不随 Items.Count 膨胀。</summary>
        int VisibleItemCount { get; }

        /// <summary>当前窗口首项在 Items 里的下标。</summary>
        int FirstVisibleIndex { get; }

        /// <summary>
        /// 滚轮滚动可见窗口。返回 true 表示已消费（弹层不收）——到头也消费，
        /// 滚到底继续滚不该把弹层关掉。
        /// </summary>
        bool WheelScroll(float delta);

        /// <summary>
        /// 表面坐标点中一个可见项：命中并选中返回 true；点到窗口外/空处返回 false
        /// （返回 false 时弹层不收，与网格内容同一语义）。
        /// </summary>
        bool SelectVisibleAt(SKPoint point);
    }
}
