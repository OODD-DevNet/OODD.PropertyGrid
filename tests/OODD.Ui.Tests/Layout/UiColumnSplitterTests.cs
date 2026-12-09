// 列分隔条的验收：鼠标拖动与键盘调整改的是同一份列宽。
//
// 源文件写明的口径：
//   · 拖动按增量口径：列宽 = 抓取时的列宽 + (指针当前位置 − 抓取位置)；
//     抓偏了两像素，拖完也还是偏两像素，分隔条不会突然跳到指针底下。
//   · 键盘调整走同一个出口（ApplyWidth），两条路最后都落到 WidthChanged 事件上。
//
// 期望值现场量取：抓取时的列宽、步长都是当下从分隔条上读出来的。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Layout;
using OODD.Ui.Theme;

namespace OODD.Ui.Tests.Layout
{
    /// <summary>列分隔条测试。</summary>
    public sealed class UiColumnSplitterTests
    {
        /// <summary>
        /// 拖动按增量口径：抓偏了多少，拖完还是偏多少。
        /// </summary>
        [Fact]
        public void Drag_UsesDeltaFromTheGrabPoint()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                splitter.ColumnWidth = 150f;

                // 抓在列宽右边 10 像素的地方（抓偏了）
                float grab = 160f;
                Assert.True(splitter.BeginDrag(grab));
                Assert.True(splitter.IsDragging);

                // 指针往右走 30 → 列宽 = 抓取时的宽度 + 30
                Assert.True(splitter.DragTo(grab + 30f));
                Assert.Equal(150f + 30f, splitter.ColumnWidth, 4);

                // 往左走回原处 → 回到抓取时的宽度
                Assert.True(splitter.DragTo(grab));
                Assert.Equal(150f, splitter.ColumnWidth, 4);
            }
        }

        /// <summary>
        /// 键盘调整改的是同一份列宽，并且最后落到 WidthChanged 事件上。
        /// </summary>
        [Fact]
        public void Keyboard_And_Drag_ChangeTheSameWidth_AndRaiseTheSameEvent()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                splitter.ColumnWidth = 150f;
                List<float> reported = new List<float>();
                splitter.WidthChanged += w => reported.Add(w);

                // 甲：键盘
                Assert.True(splitter.HandleKey(KeyAction.Right));
                float afterKey = splitter.ColumnWidth;
                Assert.Equal(150f + UiMetrics.SplitterKeyboardStep, afterKey, 4);
                Assert.Single(reported);
                Assert.Equal(afterKey, reported[0], 4);

                // 乙：拖动——同一个出口
                Assert.True(splitter.BeginDrag(afterKey));
                Assert.True(splitter.DragTo(afterKey + 20f));
                Assert.Equal(2, reported.Count);
                Assert.Equal(splitter.ColumnWidth, reported[1], 4);
                Assert.Equal(afterKey + 20f, splitter.ColumnWidth, 4);
            }
        }

        /// <summary>
        /// 列宽有下限：拖到负数方向被夹住，越过夹住的位置不再发事件。
        /// </summary>
        [Fact]
        public void ColumnWidth_IsClampedToTheMinimum()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                splitter.ColumnWidth = 100f;
                float minimum = splitter.MinimumColumnWidth;

                Assert.True(splitter.BeginDrag(0f));
                splitter.DragTo(-1000f);
                Assert.Equal(minimum, splitter.ColumnWidth, 4);

                // 已经到下限，再往同一个方向拖：没有变化，也就没有事件
                int before = 0;
                splitter.WidthChanged += _ => before++;
                Assert.False(splitter.DragTo(-2000f));
                Assert.Equal(0, before);
            }
        }

        /// <summary>
        /// 拖动结束才发 DragEnded；没拖过就不发。
        /// </summary>
        [Fact]
        public void DragEnded_FiresOnlyAfterAnActualDrag()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                int ended = 0;
                splitter.DragEnded += () => ended++;

                splitter.EndDrag();
                Assert.Equal(0, ended);

                Assert.True(splitter.BeginDrag(100f));
                Assert.True(splitter.IsDragging);
                splitter.EndDrag();
                Assert.Equal(1, ended);
                Assert.False(splitter.IsDragging);
            }
        }

        /// <summary>
        /// 不可用/不可见时不能开始拖动，也不能命中。
        /// </summary>
        [Fact]
        public void DisabledOrHidden_Splitter_CannotBeDraggedOrHit()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                splitter.Arrange(new SKRect(100f, 0f, 105f, 100f));

                Assert.True(splitter.HitTest(new SKPoint(102f, 50f)));

                splitter.IsEnabled = false;
                Assert.False(splitter.BeginDrag(102f));
                Assert.False(splitter.HitTest(new SKPoint(102f, 50f)));

                splitter.IsEnabled = true;
                splitter.IsVisible = false;
                Assert.False(splitter.BeginDrag(102f));
                Assert.False(splitter.HitTest(new SKPoint(102f, 50f)));
            }
        }

        /// <summary>
        /// 命中区比可见厚度宽：命中区在厚度两侧各外扩 HitSlop。
        /// 期望值现场量取：外扩量取自分隔条自己的 HitSlop。
        /// </summary>
        [Fact]
        public void HitArea_IsWiderThanTheDrawnLine()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                splitter.Arrange(new SKRect(100f, 0f, 105f, 100f));
                float slop = splitter.HitSlop;

                Assert.True(splitter.HitTest(new SKPoint(100f - slop + 0.5f, 50f)));
                Assert.True(splitter.HitTest(new SKPoint(105f + slop - 0.5f, 50f)));

                // 再往外就不命中了——命中区确实是有限的一条
                Assert.False(splitter.HitTest(new SKPoint(100f - slop - 1f, 50f)));
                Assert.False(splitter.HitTest(new SKPoint(105f + slop + 1f, 50f)));
            }
        }

        /// <summary>
        /// 不是左右方向键就不改列宽。
        /// </summary>
        [Fact]
        public void OtherKeys_DoNotChangeTheWidth()
        {
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                splitter.ColumnWidth = 150f;
                Assert.False(splitter.HandleKey(KeyAction.Up));
                Assert.False(splitter.HandleKey(KeyAction.Down));
                Assert.False(splitter.HandleKey(KeyAction.Tab));
                Assert.False(splitter.HandleKey(KeyAction.None));
                Assert.Equal(150f, splitter.ColumnWidth, 4);
            }
        }
    }
}
