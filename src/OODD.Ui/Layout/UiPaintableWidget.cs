// 带常驻画笔的布局控件基类。
//
// 绘制热路径不许每帧 new SKPaint：属性表格一屏几十行、每行若干条线，
// 每帧新建画笔等于每帧几十个原生句柄 churn。
// 画笔随控件活着，控件 Dispose 时一起释放——宁可让控件显式拥有资源，
// 也不要让 GC 去猜原生句柄什么时候该没。

using System;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Layout
{
    /// <summary>自带常驻画笔的控件基类。</summary>
    public abstract class UiPaintableWidget : UiWidget, IDisposable
    {
        private readonly SKPaint _stroke = new SKPaint();
        private bool _disposed;

        /// <summary>构造控件。画笔默认开抗锯齿：细线、三角箭头、圆角框都需要平滑边缘。</summary>
        protected UiPaintableWidget()
        {
            _stroke.IsAntialias = true;
            _stroke.Style = SKPaintStyle.Stroke;
            _stroke.StrokeWidth = 1f;
        }

        /// <summary>常驻描边画笔。只在本控件的绘制里用，不许存到别处。</summary>
        protected SKPaint StrokePaint
        {
            get { return _stroke; }
        }

        /// <summary>释放常驻画笔。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stroke.Dispose();
        }
    }
}
