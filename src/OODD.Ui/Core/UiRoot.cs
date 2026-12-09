// 内核根对象：宿主唯一需要认识的东西。
//
// 宿主侧用法（三行）：
//     var root = new UiRoot(host);
//     root.Root.Add(myWidget);
//     root.Render();                 // 宿主在绘制事件里调
// 之后宿主只管把指针/键盘/IME 事件转成归一化输入丢给 root，别的什么都不用知道。
//
// 坐标口径：内核一律用逻辑单位（宿主 DIP/pt，96dpi 基准）绘制，
// 宿主交给内核的画布**已经**按 ScaleFactor 缩放过（各腿实测如此：
// WPF 腿自己 canvas.Scale，Avalonia 腿由框架把缩放预乘进 CTM）。
// 内核只在需要设备像素矩形（脏矩形、IME 候选窗定位、弹层定位）时才乘一次 ScaleFactor，
// 所以"DPI 只换算一次"这条纪律在内核里成立。
//
// 这份文件是 partial：B 腿（表面/帧/布局）在自己的目录里追加 partial 片段补帧调度，
// C 腿（输入/弹层/编辑器）通过 IUiEventHandler 接入输入。

using System;
using SkiaSharp;

namespace OODD.Ui.Core
{
    /// <summary>
    /// 事件处理契约。宿主把归一化事件交给内核，内核再交给这个处理者。
    /// 内核不认识任何控件类型，所以事件怎么落到控件上是这条接口的事。
    /// </summary>
    public interface IUiEventHandler
    {
        /// <summary>指针按下。</summary>
        void OnPointerDown(PointerPoint point);

        /// <summary>指针移动（拖动中）。</summary>
        void OnPointerMove(PointerPoint point);

        /// <summary>指针抬起。</summary>
        void OnPointerUp(PointerPoint point);

        /// <summary>滚轮。delta 为正表示向上滚。</summary>
        void OnPointerWheel(PointerPoint point, float delta);

        /// <summary>按键按下。</summary>
        void OnKeyDown(KeyInfo key);

        /// <summary>按键抬起。</summary>
        void OnKeyUp(KeyInfo key);

        /// <summary>文本输入（IME 提交后的正文，或直接键入的字符）。</summary>
        void OnTextInput(TextInputEvent text);

        /// <summary>组合串更新（拼音未上屏）。</summary>
        void OnComposition(TextCompositionEvent composition);

        /// <summary>组合结束并提交。</summary>
        void OnCompositionCompleted(string text);
    }

    /// <summary>
    /// 内核根对象。
    /// </summary>
    public sealed partial class UiRoot : IDisposable
    {
        private bool _disposed;

        /// <summary>宿主契约。</summary>
        public IUiHost Host { get; }

        /// <summary>主题令牌。宿主切亮暗时改这里，下一帧生效。</summary>
        public UiTheme Theme { get; set; }

        /// <summary>文本引擎（测量与绘制缓存）。生命周期与根对象一致。</summary>
        public TextEngine Engine { get; }

        /// <summary>常驻画笔。绘制热路径不新建 SKPaint。</summary>
        public UiPaints Paints { get; }

        /// <summary>控件树根。</summary>
        public UiPanel Root { get; }

        /// <summary>事件处理者。输入腿装配；为 null 时内核忽略输入事件。</summary>
        public IUiEventHandler? Events { get; set; }

        /// <summary>
        /// 请求重绘的回调。帧腿装配：它把脏矩形合并后通知宿主。
        /// 控件改了自己的内容就调它；没装配时是 no-op（单元测试里不装配也跑得起来）。
        /// </summary>
        public Action<SKRectI>? RenderRequested { get; set; }

        /// <summary>当前持有焦点的控件。焦点状态只有这一处，避免多处各记一份。</summary>
        public UiWidget? FocusedWidget { get; private set; }

        /// <summary>是否处于焦点状态。</summary>
        public bool HasFocus
        {
            get { return FocusedWidget != null; }
        }

        /// <summary>构造根对象。</summary>
        public UiRoot(IUiHost host)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Theme = UiTheme.Light();
            Engine = new TextEngine();
            Paints = new UiPaints();
            Root = new UiPanel();
        }

        /// <summary>
        /// 设置焦点。传 null 表示清空焦点。
        /// 焦点控件必须实现 <see cref="IUiFocusable"/>，否则它收不到焦点事件，也就无法提交编辑。
        /// </summary>
        public void SetFocus(UiWidget? widget)
        {
            if (ReferenceEquals(FocusedWidget, widget)) return;
            if (FocusedWidget is IUiFocusable old) old.FocusOut();
            if (FocusedWidget != null) FocusedWidget.IsFocused = false;
            FocusedWidget = widget;
            if (widget is IUiFocusable now) now.FocusIn();
            if (widget != null) widget.IsFocused = true;
            OnFocusChanged();
        }

        /// <summary>焦点变化。帧腿可以补 partial 片段来触发重绘。</summary>
        partial void OnFocusChanged();

        /// <summary>指针按下。</summary>
        public void OnPointerDown(PointerPoint point)
        {
            Events?.OnPointerDown(point);
        }

        /// <summary>指针移动。</summary>
        public void OnPointerMove(PointerPoint point)
        {
            Events?.OnPointerMove(point);
        }

        /// <summary>指针抬起。</summary>
        public void OnPointerUp(PointerPoint point)
        {
            Events?.OnPointerUp(point);
        }

        /// <summary>滚轮。</summary>
        public void OnPointerWheel(PointerPoint point, float delta)
        {
            Events?.OnPointerWheel(point, delta);
        }

        /// <summary>按键按下。</summary>
        public void OnKeyDown(KeyInfo key)
        {
            Events?.OnKeyDown(key);
        }

        /// <summary>按键抬起。</summary>
        public void OnKeyUp(KeyInfo key)
        {
            Events?.OnKeyUp(key);
        }

        /// <summary>文本输入。</summary>
        public void OnTextInput(TextInputEvent text)
        {
            Events?.OnTextInput(text);
        }

        /// <summary>组合串更新。</summary>
        public void OnComposition(TextCompositionEvent composition)
        {
            Events?.OnComposition(composition);
        }

        /// <summary>组合结束并提交。</summary>
        public void OnCompositionCompleted(string text)
        {
            Events?.OnCompositionCompleted(text);
        }

        /// <summary>逻辑矩形 → 设备像素矩形。DPI 换算在核心里只有这一处。</summary>
        public SKRectI ToDeviceRect(SKRect logical)
        {
            float scale = Host.ScaleFactor > 0f ? Host.ScaleFactor : 1f;
            return new SKRectI(
                (int)Math.Round(logical.Left * scale),
                (int)Math.Round(logical.Top * scale),
                (int)Math.Round(logical.Right * scale),
                (int)Math.Round(logical.Bottom * scale));
        }

        /// <summary>请求重画某个控件。控件改了内容后调它。</summary>
        public void RequestWidgetRepaint(UiWidget widget)
        {
            if (widget == null) return;
            RenderRequested?.Invoke(ToDeviceRect(widget.Bounds));
        }

        /// <summary>
        /// 渲染一帧。宿主在绘制事件里调它。
        /// </summary>
        public void Render()
        {
            if (_disposed) return;

            OnBeforeFrame();

            SKCanvas canvas = Host.Canvas;
            SKSizeI pixelSize = Host.PixelSize;
            float scale = Host.ScaleFactor;
            if (scale <= 0f) scale = 1f;

            float logicalWidth = pixelSize.Width / scale;
            float logicalHeight = pixelSize.Height / scale;

            canvas.Save();
            canvas.Clear(Theme.PanelColor);

            SKRect surface = new SKRect(0f, 0f, logicalWidth, logicalHeight);
            Root.Measure(surface.Size);
            Root.Arrange(surface);
            Paints.Apply(Theme);
            Root.Context = new UiPaintContext(Engine, Paints, Theme, scale, this);
            Root.Paint(canvas, Theme);
            canvas.Restore();

            OnAfterFrame();
        }

        /// <summary>帧开始前。帧腿补 partial 片段实现。</summary>
        partial void OnBeforeFrame();

        /// <summary>帧结束后。帧腿补 partial 片段实现（推进时钟、算脏矩形）。</summary>
        partial void OnAfterFrame();

        /// <summary>释放内核持有的原生资源。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Engine.Dispose();
            Paints.Dispose();
        }
    }
}
