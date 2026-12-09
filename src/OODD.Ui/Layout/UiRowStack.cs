// 纵向行序列：属性表格的基本排布单元。
//
// 这一层刻意不做"所有行等高"的假设。下拉、复选、颜色这些单元格的天然高度并不相同，
// 硬压成等高要么留白要么裁切，两边都不对。
// 所以每行自己量自己：量多高就画多高，下一行从它的底边接着排。
//
// 行高不等带来两条必须守住的纪律：
//   1. 相邻两行不许重叠——下一行的顶边必须正好等于上一行的底边（加上行间距）。
//   2. 行不许越界——最后一行的底边不许超出容器。
//   两条都是可以在测试里逐行断言的，不是靠眼睛看。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Layout
{
    /// <summary>纵向行序列容器。每行自己量自己，行高可以不等。</summary>
    public sealed class UiRowStack : UiContainer
    {
        /// <summary>行间距（逻辑单位）。</summary>
        public float RowGap { get; set; }

        /// <summary>内边距。</summary>
        public SKRect Padding { get; set; }

        /// <summary>
        /// 是否把行拉满容器宽度。属性网格的行要满宽，
        /// 否则标签列与值列的边界在各行之间对不齐。
        /// </summary>
        public bool StretchRows { get; set; } = true;

        /// <summary>可见行数。</summary>
        public int VisibleRowCount
        {
            get
            {
                int n = 0;
                IList<UiWidget> items = Items;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].IsVisible) n++;
                }
                return n;
            }
        }

        public override SKSize Measure(SKSize available)
        {
            float inner = available.Width - Padding.Left - Padding.Right;
            if (inner < 0f) inner = 0f;

            float width = 0f;
            float height = 0f;
            int visible = 0;
            IList<UiWidget> items = Items;
            for (int i = 0; i < items.Count; i++)
            {
                UiWidget child = items[i];
                if (!child.IsVisible) continue;
                SKSize childSize = child.Measure(new SKSize(inner, available.Height));
                if (childSize.Width > width) width = childSize.Width;
                height += childSize.Height;
                visible++;
            }
            if (visible > 1) height += RowGap * (visible - 1);
            return new SKSize(width + Padding.Left + Padding.Right, height + Padding.Top + Padding.Bottom);
        }

        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;

            float left = finalRect.Left + Padding.Left;
            float right = finalRect.Right - Padding.Right;
            float rowWidth = right - left;
            if (rowWidth < 0f) rowWidth = 0f;

            float y = finalRect.Top + Padding.Top;
            bool first = true;
            IList<UiWidget> items = Items;
            for (int i = 0; i < items.Count; i++)
            {
                UiWidget child = items[i];
                if (!child.IsVisible) continue;
                if (!first) y += RowGap;
                first = false;

                // 行高由子节点自己给：这里不夹取、不取平均、不按最矮的行对齐。
                SKSize childSize = child.Measure(new SKSize(rowWidth, finalRect.Height));
                float childWidth = StretchRows ? rowWidth : childSize.Width;
                child.Arrange(new SKRect(left, y, left + childWidth, y + childSize.Height));
                y += childSize.Height;
            }
        }
    }
}
