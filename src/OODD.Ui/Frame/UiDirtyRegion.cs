// 脏矩形：按行带合并。
//
// 一帧里几十处变化，如果每次都单独报给宿主，宿主要重绘几十次。
// 合并成"行带"是为了让重绘的次数与变化的**行数**成正比，而不是与变化次数成正比：
// 表格滚一屏时几百个单元格变脏，合并后往往只落在少数几条行带上。
//
// 行带的定义：分解结果是一组**两两不重叠**的矩形。
// 纵向能并的先并成一条带（同一条带里的矩形纵向有交集或接触），
// 带内再按横向区间切开——切出来的几段横向互不相交。
// 于是"宿主拿这几块去重绘"不会把同一处画两遍，重绘面积也最小。
//
// 边界规则：两条矩形纵向接触（一条的底边 == 另一条的顶边）算同一带。
// 这不是随手定的——网格线正好画在行边界上，上下两行各脏半条线时，
// 按接触即合并算出来是一条带，按不合并算出来是两条，重绘次数差一倍。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Frame
{
    /// <summary>脏矩形集合，按行带合并。</summary>
    public sealed class UiDirtyRegion
    {
        private readonly List<SKRectI> _pending = new List<SKRectI>();
        private readonly List<SKRectI> _bands = new List<SKRectI>();
        private bool _merged = true;

        /// <summary>已加入但还没合并的矩形个数。</summary>
        public int PendingCount
        {
            get { return _pending.Count; }
        }

        /// <summary>是否没有任何脏区。</summary>
        public bool IsEmpty
        {
            get { return _pending.Count == 0; }
        }

        /// <summary>
        /// 所有脏区的外接矩形。没有任何脏区时是 <see cref="SKRectI.Empty"/>。
        /// </summary>
        public SKRectI Bounds
        {
            get
            {
                if (_pending.Count == 0) return SKRectI.Empty;
                int left = int.MaxValue;
                int top = int.MaxValue;
                int right = int.MinValue;
                int bottom = int.MinValue;
                for (int i = 0; i < _pending.Count; i++)
                {
                    SKRectI r = _pending[i];
                    if (r.Left < left) left = r.Left;
                    if (r.Top < top) top = r.Top;
                    if (r.Right > right) right = r.Right;
                    if (r.Bottom > bottom) bottom = r.Bottom;
                }
                return new SKRectI(left, top, right, bottom);
            }
        }

        /// <summary>
        /// 合并后的行带。两两不重叠（同一条带内横向互不相交，带与带之间纵向互不相交）。
        /// </summary>
        public IReadOnlyList<SKRectI> Bands
        {
            get
            {
                if (!_merged) Merge();
                return _bands;
            }
        }

        /// <summary>
        /// 加入一块脏区。空矩形（宽或高不大于 0）被忽略。
        /// </summary>
        /// <param name="rect">设备像素矩形。</param>
        public void Add(SKRectI rect)
        {
            if (!UiRects.HasArea(rect)) return;
            _pending.Add(rect);
            _merged = false;
        }

        /// <summary>清空。</summary>
        public void Clear()
        {
            _pending.Clear();
            _bands.Clear();
            _merged = true;
        }

        /// <summary>
        /// 立刻合并出行带。调用方不必等到读 <see cref="Bands"/>。
        /// </summary>
        public void Merge()
        {
            _bands.Clear();
            _merged = true;
            if (_pending.Count == 0) return;

            List<SKRectI> sorted = new List<SKRectI>(_pending);
            sorted.Sort(CompareByTopThenLeft);

            int i = 0;
            while (i < sorted.Count)
            {
                int bandTop = sorted[i].Top;
                int bandBottom = sorted[i].Bottom;

                // 与第一条纵向重叠（或接触）的都并进本带。
                List<SKRectI> members = new List<SKRectI>();
                members.Add(sorted[i]);
                int j = i + 1;
                while (j < sorted.Count && sorted[j].Top <= bandBottom)
                {
                    if (sorted[j].Bottom > bandBottom) bandBottom = sorted[j].Bottom;
                    members.Add(sorted[j]);
                    j++;
                }

                members.Sort(CompareByLeft);
                int left = members[0].Left;
                int right = members[0].Right;
                for (int k = 1; k < members.Count; k++)
                {
                    SKRectI r = members[k];
                    if (r.Left <= right)
                    {
                        if (r.Right > right) right = r.Right;
                    }
                    else
                    {
                        _bands.Add(new SKRectI(left, bandTop, right, bandBottom));
                        left = r.Left;
                        right = r.Right;
                    }
                }
                _bands.Add(new SKRectI(left, bandTop, right, bandBottom));

                i = j;
            }
        }

        private static int CompareByTopThenLeft(SKRectI a, SKRectI b)
        {
            if (a.Top != b.Top) return a.Top < b.Top ? -1 : 1;
            if (a.Left != b.Left) return a.Left < b.Left ? -1 : 1;
            return 0;
        }

        private static int CompareByLeft(SKRectI a, SKRectI b)
        {
            if (a.Left != b.Left) return a.Left < b.Left ? -1 : 1;
            if (a.Right != b.Right) return a.Right < b.Right ? -1 : 1;
            return 0;
        }
    }
}
