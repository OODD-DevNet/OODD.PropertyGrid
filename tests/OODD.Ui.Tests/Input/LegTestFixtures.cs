// C 腿测试的公共装置：离屏宿主、弹层宿主替身、可控布局容器、探针控件、像素取证。
//
// 三条纪律贯穿全部测试：
//   1. 期望值现场量取：矩形、像素数、事件次数都在断言当下从被测对象上读，
//      不写死记忆里的数字。
//   2. 零结果断言必须配正对照：说"这里没有墨"的地方，同一块表面上必须另有一条"这里有墨"。
//   3. 非白阈值不得超过 247——抗锯齿边缘会差一两个通道，阈值再高就把浅色底当成了墨。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;

namespace OODD.Ui.Tests.Input
{
    /// <summary>弹层宿主替身：可拒绝重量层，并记录每一次请求与收起。</summary>
    public sealed class FakePopupHost : IPopupLayerHost
    {
        private readonly List<PopupRequest> _requests = new List<PopupRequest>();

        /// <summary>是否接受重量层。false 时内核必须降级到轻量层。</summary>
        public bool AcceptHeavy { get; set; } = true;

        /// <summary>收到的请求数。</summary>
        public int ShowCount { get; private set; }

        /// <summary>被要求收起的次数。</summary>
        public int HideCount { get; private set; }

        /// <summary>历史请求。</summary>
        public IReadOnlyList<PopupRequest> Requests { get { return _requests; } }

        /// <summary>最近一次请求。</summary>
        public PopupRequest? LastRequest { get; private set; }

        /// <inheritdoc />
        public bool TryShowPopup(PopupRequest request)
        {
            ShowCount++;
            _requests.Add(request);
            LastRequest = request;
            return AcceptHeavy;
        }

        /// <inheritdoc />
        public void HidePopup()
        {
            HideCount++;
        }

        /// <summary>
        /// 重量层画在宿主自己的表面上，父容器的裁切管不着它。
        /// 这里按请求里的逻辑矩形铺一块底，用来证明"重量层的墨出现在裁切之外"。
        /// </summary>
        /// <param name="canvas">宿主画布。</param>
        public void PaintOverlay(SKCanvas canvas)
        {
            PopupRequest? request = LastRequest;
            if (request == null) return;
            using SKPaint paint = new SKPaint { Color = new SKColor(200, 40, 40) };
            canvas.DrawRect(request.Value.LogicalRect, paint);
        }
    }

    /// <summary>
    /// 输入法桥替身：把内核发往宿主的每一次组合通知都记下来。
    /// 真宿主（WPF/WinUI…）在这里做的事是摆候选窗、跟随插入符——替身只记账，
    /// "通知了几次、发了什么"恰好就是内核组合协议的全部可观察面。
    /// </summary>
    public sealed class FakeTextInputSource : ITextInputSource
    {
        /// <summary>StartComposition 次数。同一格连续组合应只发一次。</summary>
        public int StartCount { get; private set; }

        /// <summary>UpdateComposition 次数。</summary>
        public int UpdateCount { get; private set; }

        /// <summary>EndComposition 次数。</summary>
        public int EndCount { get; private set; }

        /// <summary>最近一笔组合串。</summary>
        public string? LastComposing { get; private set; }

        /// <summary>最近一次组合内的插入符偏移。</summary>
        public int LastCaretOffset { get; private set; }

        /// <summary>最近一次结束时的提交文本。</summary>
        public string? LastCommitted { get; private set; }

        /// <summary>SetCaretDeviceRect 次数：候选窗定位请求。</summary>
        public int CaretRectCount { get; private set; }

        /// <inheritdoc />
        public bool IsComposing { get; private set; }

        /// <inheritdoc />
        public string CompositionText { get { return LastComposing ?? string.Empty; } }

        /// <inheritdoc />
        public void StartComposition()
        {
            StartCount++;
            IsComposing = true;
        }

        /// <inheritdoc />
        public void UpdateComposition(string composing, int caretOffset)
        {
            UpdateCount++;
            LastComposing = composing;
            LastCaretOffset = caretOffset;
        }

        /// <inheritdoc />
        public void EndComposition(string? committedText)
        {
            EndCount++;
            LastCommitted = committedText;
            IsComposing = false;
        }

        /// <inheritdoc />
        public void SetCaretDeviceRect(SKRect deviceRect)
        {
            CaretRectCount++;
        }
    }

    /// <summary>C 腿的离屏测试宿主。</summary>
    public sealed class LegTestHost : IUiHost, IDisposable
    {
        private readonly SKSurface _surface;
        private readonly FakePopupHost _popupHost = new FakePopupHost();
        private bool _disposed;

        /// <summary>构造测试宿主。</summary>
        /// <param name="pixelWidth">设备像素宽。</param>
        /// <param name="pixelHeight">设备像素高。</param>
        /// <param name="scaleFactor">设备像素 / 逻辑单位。</param>
        public LegTestHost(int pixelWidth = 200, int pixelHeight = 200, float scaleFactor = 1f)
        {
            PixelSize = new SKSizeI(pixelWidth, pixelHeight);
            ScaleFactor = scaleFactor;
            _surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
        }

        /// <summary>弹层宿主替身。</summary>
        public FakePopupHost Popups { get { return _popupHost; } }

        /// <inheritdoc />
        public SKCanvas Canvas { get { return _surface.Canvas; } }

        /// <inheritdoc />
        public SKSizeI PixelSize { get; set; }

        /// <inheritdoc />
        public float ScaleFactor { get; set; }

        /// <inheritdoc />
        public void Invalidate(SKRectI dirtyPixelRect)
        {
        }

        /// <inheritdoc />
        public void RequestRepaint()
        {
        }

        /// <inheritdoc />
        public void SetCursor(UiCursor cursor)
        {
        }

        /// <summary>输入法桥替身。默认 null＝宿主没有输入法能力；组合用例挂上替身再跑。</summary>
        public FakeTextInputSource? TextBridge { get; set; }

        /// <inheritdoc />
        public ITextInputSource? TextInput { get { return TextBridge; } }

        IPopupLayerHost? IUiHost.PopupHost { get { return _popupHost; } }

        /// <summary>
        /// 渲染一帧。宿主先按缩放系数缩放画布再交给内核——内核自己不缩放，
        /// 缩放只在这一处发生，测试才量得到"换算了几次"。
        /// </summary>
        /// <param name="root">内核根对象。</param>
        public void Render(UiRoot root)
        {
            float scale = ScaleFactor > 0f ? ScaleFactor : 1f;
            _surface.Canvas.Save();
            _surface.Canvas.Scale(scale);
            root.Render();
            _surface.Canvas.Restore();
            _surface.Flush();
        }

        /// <summary>把画布上的内容刷进像素缓冲。</summary>
        public void Flush()
        {
            _surface.Flush();
        }

        /// <summary>取像素视图（不复制）。</summary>
        public SKPixmap? PeekPixels()
        {
            _surface.Flush();
            return _surface.PeekPixels();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
        }
    }

    /// <summary>像素取证：数一块区域里的"非白"像素。</summary>
    public static class InkProbe
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int NonWhiteThreshold = 247;

        /// <summary>逻辑矩形 → 设备矩形。</summary>
        /// <param name="logical">逻辑矩形。</param>
        /// <param name="scale">缩放系数。</param>
        public static SKRectI ToDevice(SKRect logical, float scale)
        {
            if (scale <= 0f) scale = 1f;
            return new SKRectI(
                (int)Math.Round(logical.Left * scale),
                (int)Math.Round(logical.Top * scale),
                (int)Math.Round(logical.Right * scale),
                (int)Math.Round(logical.Bottom * scale));
        }

        /// <summary>数一块逻辑区域里的非白像素数。</summary>
        /// <param name="host">宿主。</param>
        /// <param name="logical">逻辑矩形。</param>
        public static int Count(LegTestHost host, SKRect logical)
        {
            return CountRaw(host, ToDevice(logical, host.ScaleFactor), NonWhiteThreshold);
        }

        /// <summary>数一块设备区域里的非白像素数。</summary>
        /// <param name="host">宿主。</param>
        /// <param name="rect">设备矩形。</param>
        /// <param name="threshold">非白阈值，不得高于 <see cref="NonWhiteThreshold"/>。</param>
        public static int CountRaw(LegTestHost host, SKRectI rect, int threshold)
        {
            if (threshold > NonWhiteThreshold)
                throw new ArgumentOutOfRangeException(nameof(threshold), "非白阈值不得高于 " + NonWhiteThreshold);
            SKPixmap? pixmap = host.PeekPixels();
            if (pixmap == null) return 0;
            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= threshold || c.Green <= threshold || c.Blue <= threshold) count++;
                }
            }
            return count;
        }
    }

    /// <summary>按显式矩形排布子节点的容器。测试用它把控件摆到确定的位置。</summary>
    public sealed class TestStack : UiContainer
    {
        private readonly List<SKRect> _rects = new List<SKRect>();

        /// <summary>加入子节点并指定它的绝对矩形。</summary>
        /// <param name="child">子节点。</param>
        /// <param name="rect">绝对矩形。</param>
        public void AddAt(UiWidget child, SKRect rect)
        {
            Add(child);
            _rects.Add(rect);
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
            int count = Items.Count < _rects.Count ? Items.Count : _rects.Count;
            for (int i = 0; i < count; i++) Items[i].Arrange(_rects[i]);
        }
    }

    /// <summary>焦点探针：只报焦点进出，不参与任何键鼠处理。</summary>
    public sealed class FocusProbe : UiWidget, IUiFocusable
    {
        /// <summary>是否可获焦。</summary>
        public bool CanFocus { get; set; } = true;

        /// <summary>获得焦点的次数。</summary>
        public int FocusInCount { get; private set; }

        /// <summary>失去焦点的次数。</summary>
        public int FocusOutCount { get; private set; }

        /// <inheritdoc />
        public void FocusIn()
        {
            FocusInCount++;
        }

        /// <inheritdoc />
        public void FocusOut()
        {
            FocusOutCount++;
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return new SKSize(10f, 10f);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
        }
    }

    /// <summary>指针探针：记录指针事件与"未决操作"状态。</summary>
    public sealed class PointerProbe : UiWidget, IUiPointerHandler
    {
        /// <summary>未决操作：按下建立，抬起或捕获丢失撤销。</summary>
        public bool Pending { get; private set; }

        /// <summary>捕获丢失的次数。</summary>
        public int CaptureLostCount { get; private set; }

        /// <summary>按下次数。</summary>
        public int DownCount { get; private set; }

        /// <summary>移动次数。</summary>
        public int MoveCount { get; private set; }

        /// <summary>抬起次数。</summary>
        public int UpCount { get; private set; }

        /// <inheritdoc />
        public bool OnPointerDown(PointerPoint point)
        {
            DownCount++;
            Pending = true;
            return true;
        }

        /// <inheritdoc />
        public bool OnPointerMove(PointerPoint point)
        {
            MoveCount++;
            return true;
        }

        /// <inheritdoc />
        public bool OnPointerUp(PointerPoint point)
        {
            UpCount++;
            Pending = false;
            return true;
        }

        /// <inheritdoc />
        public void OnPointerCaptureLost()
        {
            CaptureLostCount++;
            Pending = false;
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return new SKSize(10f, 10f);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
        }
    }

    /// <summary>滚轮探针：孩子不消费时由它接住。</summary>
    public sealed class WheelProbe : UiContainer, IUiWheelHandler
    {
        /// <summary>接到的滚轮次数。</summary>
        public int WheelCount { get; private set; }

        /// <summary>是否消费。为 false 时继续往上一层传。</summary>
        public bool Accept { get; set; } = true;

        /// <inheritdoc />
        public bool OnWheel(float delta, SKPoint point)
        {
            if (!Accept) return false;
            WheelCount++;
            return true;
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
            for (int i = 0; i < Items.Count; i++) Items[i].Arrange(finalRect);
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            base.Paint(canvas, theme);
        }
    }

    /// <summary>一棵最小控件树：根面板 → 布局栈 → 测试自己往上摆的控件。</summary>
    public sealed class TestScene : IDisposable
    {
        private readonly List<IDisposable> _tracked = new List<IDisposable>();
        private bool _disposed;

        /// <summary>构造场景。</summary>
        /// <param name="host">测试宿主。</param>
        public TestScene(LegTestHost host)
        {
            Host = host;
            Root = new UiRoot(host);
            Handler = new UiEventHandler(Root);
            Root.Events = Handler;
            Stack = new TestStack();
            Root.Root.Add(Stack);
        }

        /// <summary>测试宿主。</summary>
        public LegTestHost Host { get; }

        /// <summary>内核根对象。</summary>
        public UiRoot Root { get; }

        /// <summary>事件处理器。</summary>
        public UiEventHandler Handler { get; }

        /// <summary>布局栈。测试把控件摆到它的子节点上。</summary>
        public TestStack Stack { get; }

        /// <summary>排好版并渲染一帧。</summary>
        public void Layout()
        {
            Host.Render(Root);
        }

        /// <summary>
        /// 把一个持原生资源的控件登记到场景上。
        /// 控件得活到场景销毁为止——提前释放画笔，下一帧就会画在已释放的对象上。
        /// </summary>
        /// <param name="disposable">要跟着场景一起释放的东西。</param>
        public void Track(IDisposable disposable)
        {
            _tracked.Add(disposable);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _tracked.Count; i++) _tracked[i].Dispose();
            Root.Dispose();
            Host.Dispose();
        }
    }
}
