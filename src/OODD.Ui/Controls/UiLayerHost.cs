// 弹层宿主控件：把轻量层画在树里的一个固定位置上。
//
// 轻量层为什么会被裁：它画在视口的绘制上下文里，视口的裁切照样作用在它身上。
// 这不是缺陷，是轻量层的定义——它没有独立表面，父容器裁切它就是应有之义。
// 需要不被裁就得走重量层（宿主另开一块表面）。
//
// 重量层不由这个控件画：宿主在自己的表面上画，内核只发请求。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Layer;

namespace OODD.Ui.Controls
{
    /// <summary>轻量层的绘制宿主。</summary>
    public sealed class UiLayerHost : UiContainer, IDisposable
    {
        private readonly UiPaints _paints = new UiPaints();
        private bool _disposed;

        /// <summary>构造层宿主。</summary>
        public UiLayerHost()
        {
        }

        /// <summary>构造层宿主并挂上弹层管理器。</summary>
        public UiLayerHost(PopupLayerManager manager)
        {
            Manager = manager;
        }

        /// <summary>弹层管理器。为空时这个控件什么都不画。</summary>
        public PopupLayerManager? Manager { get; set; }

        /// <summary>
        /// 层宿主不参与命中：它只是块画布，铺满视口却不该把下面的格子的点击吃掉。
        /// </summary>
        public override bool HitTest(SKPoint point)
        {
            return false;
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return available;
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            base.Paint(canvas, theme);

            PopupLayerManager? manager = Manager;
            if (manager == null || !manager.IsOpen) return;
            if (manager.Mode != PopupMode.Lightweight) return;

            _paints.Apply(theme);
            manager.PaintLightweight(canvas, theme, _paints);
        }

        /// <summary>释放画笔。</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>释放画笔。</summary>
        private void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (disposing) _paints.Dispose();
        }
    }
}
