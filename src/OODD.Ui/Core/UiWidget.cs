// 控件树基类与树容器。
//
// 这份文件是"内核的公共词汇表"：三条实现腿（表面/帧/布局、输入/弹层/编辑器、属性模型）
// 都建在它上面。它的类型一律声明为 partial——任何腿都可以在**自己目录下**新建
// `*.Ext.cs` 追加成员，不必改这份文件，从而避免并行开发时互相覆盖。
//
// 约定：几何一律用逻辑单位（宿主 DIP / pt，96dpi 基准），设备像素只在两处出现：
// 帧开始时的画布缩放，和交给宿主的脏矩形 / 候选窗矩形。

using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OODD.Ui.Core
{
    /// <summary>
    /// 参与布局与绘制的节点基类。
    /// </summary>
    public abstract partial class UiWidget
    {
        /// <summary>逻辑坐标下的布局结果，由 <see cref="Arrange"/> 写入。</summary>
        public SKRect Bounds { get; protected internal set; }

        /// <summary>父节点。由树容器维护，控件自己不写。</summary>
        public UiWidget? Parent { get; internal set; }

        /// <summary>是否可见。不可见节点不参与命中，也不绘制。</summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>是否可用。不可用节点灰化显示，且不响应指针。</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>是否持有焦点。</summary>
        public bool IsFocused { get; internal set; }

        /// <summary>标识。供宿主、测试与自动化按名字定位节点。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// 本帧的绘制上下文。由根对象在绘制前写入，容器向下传递。
        /// 控件要用到文本引擎（测量与绘制缓存）、常驻画笔、DPI 比例时从这里取，
        /// 不要自己再建一份引擎——每控件一份缓存等于缓存全失效。
        /// </summary>
        public UiPaintContext Context { get; internal set; } = UiPaintContext.Empty;

        /// <summary>量算期望尺寸。available 是父给的约束。</summary>
        public abstract SKSize Measure(SKSize available);

        /// <summary>确定最终位置与尺寸。</summary>
        public abstract void Arrange(SKRect finalRect);

        /// <summary>绘制。坐标一律逻辑单位。</summary>
        public abstract void Paint(SKCanvas canvas, UiTheme theme);

        /// <summary>命中测试。默认用 <see cref="Bounds"/>；子节点优先由容器覆写。</summary>
        public virtual bool HitTest(SKPoint point)
        {
            return IsVisible && IsEnabled && Bounds.Contains(point);
        }

        /// <summary>子节点。容器覆写，叶子节点保持空。</summary>
        public virtual IEnumerable<UiWidget> Children
        {
            get { yield break; }
        }

        /// <summary>命中点落在哪个子节点上（最深的那个）。容器覆写。</summary>
        public virtual UiWidget? HitChild(SKPoint point)
        {
            return null;
        }

        /// <summary>沿父链向上找祖先。</summary>
        public UiWidget? FindAncestor<T>() where T : UiWidget
        {
            UiWidget? node = Parent;
            while (node != null)
            {
                if (node is T typed) return typed;
                node = node.Parent;
            }
            return null;
        }
    }

    /// <summary>
    /// 控件树容器：负责子节点集合、布局与绘制转发、命中测试自顶向下。
    /// </summary>
    public abstract partial class UiContainer : UiWidget
    {
        private readonly List<UiWidget> _children = new List<UiWidget>();

        /// <summary>子节点集合（按绘制顺序，后加的画在上面）。</summary>
        public IList<UiWidget> Items
        {
            get { return _children; }
        }

        public override IEnumerable<UiWidget> Children
        {
            get { return _children; }
        }

        /// <summary>加入子节点。</summary>
        public void Add(UiWidget child)
        {
            if (child == null) throw new ArgumentNullException(nameof(child));
            child.Parent = this;
            _children.Add(child);
        }

        /// <summary>移除子节点。</summary>
        public bool Remove(UiWidget child)
        {
            if (child == null) return false;
            bool removed = _children.Remove(child);
            if (removed) child.Parent = null;
            return removed;
        }

        /// <summary>清空子节点。</summary>
        public void Clear()
        {
            foreach (UiWidget child in _children) child.Parent = null;
            _children.Clear();
        }

        public override UiWidget? HitChild(SKPoint point)
        {
            // 后加的画在上面，命中也要后加的优先。
            for (int i = _children.Count - 1; i >= 0; i--)
            {
                UiWidget child = _children[i];
                if (!child.HitTest(point)) continue;
                UiWidget? deeper = child.HitChild(point);
                return deeper ?? child;
            }
            return null;
        }

        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            for (int i = 0; i < _children.Count; i++)
            {
                UiWidget child = _children[i];
                if (!child.IsVisible) continue;
                child.Context = Context;
                child.Paint(canvas, theme);
            }
        }
    }

    /// <summary>
    /// 一帧的绘制上下文：文本引擎、常驻画笔、主题、DPI 比例、根对象。
    /// </summary>
    public sealed class UiPaintContext
    {
        /// <summary>空上下文。控件在还没被根对象绘制过之前拿到的是它。</summary>
        public static readonly UiPaintContext Empty = new UiPaintContext(null!, null!, default, 1f, null!);

        /// <summary>文本引擎（测量与绘制缓存）。</summary>
        public TextEngine Engine { get; }

        /// <summary>常驻画笔。</summary>
        public UiPaints Paints { get; }

        /// <summary>主题令牌。</summary>
        public UiTheme Theme { get; }

        /// <summary>设备像素 / 逻辑单位。</summary>
        public float ScaleFactor { get; }

        /// <summary>根对象。</summary>
        public UiRoot Root { get; }

        /// <summary>构造上下文。</summary>
        public UiPaintContext(TextEngine engine, UiPaints paints, UiTheme theme, float scaleFactor, UiRoot root)
        {
            Engine = engine;
            Paints = paints;
            Theme = theme;
            ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f;
            Root = root;
        }

        /// <summary>逻辑矩形 → 设备像素矩形。DPI 换算在核心里只有这一处。</summary>
        public SKRectI ToDevice(SKRect logical)
        {
            return new SKRectI(
                (int)Math.Round(logical.Left * ScaleFactor),
                (int)Math.Round(logical.Top * ScaleFactor),
                (int)Math.Round(logical.Right * ScaleFactor),
                (int)Math.Round(logical.Bottom * ScaleFactor));
        }
    }

    /// <summary>
    /// 面板：铺满父给的矩形，子节点按各自的 Bounds 画。
    /// 属性网格的根与各类容器用它。
    /// </summary>
    public class UiPanel : UiContainer
    {
        /// <summary>子节点是否自动纵向排布。为 false 时子节点自行安排 Bounds。</summary>
        public bool AutoStack { get; set; }

        /// <summary>自动排布时的行间距。</summary>
        public float RowGap { get; set; }

        public override SKSize Measure(SKSize available)
        {
            float width = 0f;
            float height = 0f;
            IList<UiWidget> items = Items;
            for (int i = 0; i < items.Count; i++)
            {
                UiWidget child = items[i];
                if (!child.IsVisible) continue;
                SKSize childSize = child.Measure(available);
                width = Math.Max(width, childSize.Width);
                height += childSize.Height;
            }
            if (AutoStack && items.Count > 1) height += RowGap * (items.Count - 1);
            return new SKSize(width, height);
        }

        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            if (!AutoStack)
            {
                for (int i = 0; i < Items.Count; i++)
                {
                    UiWidget child = Items[i];
                    if (!child.IsVisible) continue;
                    SKSize childSize = child.Measure(finalRect.Size);
                    child.Arrange(new SKRect(child.Bounds.Left, child.Bounds.Top,
                        child.Bounds.Left + childSize.Width, child.Bounds.Top + childSize.Height));
                }
                return;
            }

            float y = finalRect.Top;
            for (int i = 0; i < Items.Count; i++)
            {
                UiWidget child = Items[i];
                if (!child.IsVisible) continue;
                SKSize childSize = child.Measure(finalRect.Size);
                child.Arrange(new SKRect(finalRect.Left, y, finalRect.Right, y + childSize.Height));
                y += childSize.Height + RowGap;
            }
        }
    }

    /// <summary>
    /// 纵向行序列容器：属性网格的基本排布单元。
    /// 每行自己量算自己，行高可以不等——内核不做"所有行等高"的假设，
    /// 因为下拉、复选、颜色这些单元格的天然高度并不相同。
    /// </summary>
    internal class UiStack : UiContainer
    {
        /// <summary>行间距（逻辑单位）。</summary>
        public float RowGap { get; set; }

        /// <summary>额外内边距。</summary>
        public SKRect Padding { get; set; }

        public override SKSize Measure(SKSize available)
        {
            float width = 0f;
            float height = 0f;
            IList<UiWidget> items = Items;
            for (int i = 0; i < items.Count; i++)
            {
                UiWidget child = items[i];
                if (!child.IsVisible) continue;
                SKSize childSize = child.Measure(available);
                width = Math.Max(width, childSize.Width);
                height += childSize.Height;
            }
            if (items.Count > 1) height += RowGap * (items.Count - 1);
            return new SKSize(width + Padding.Left + Padding.Right, height + Padding.Top + Padding.Bottom);
        }

        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            float y = finalRect.Top + Padding.Top;
            IList<UiWidget> items = Items;
            for (int i = 0; i < items.Count; i++)
            {
                UiWidget child = items[i];
                if (!child.IsVisible) continue;
                SKSize childSize = child.Measure(finalRect.Size);
                float rowHeight = finalRect.Height <= 0f ? childSize.Height : Math.Min(childSize.Height, finalRect.Height);
                child.Arrange(new SKRect(finalRect.Left + Padding.Left, y, finalRect.Right - Padding.Right, y + rowHeight));
                y += rowHeight + RowGap;
            }
        }
    }
}
