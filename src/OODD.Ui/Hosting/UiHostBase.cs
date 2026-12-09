// 宿主适配基座：七条宿主腿共用的那部分接线。
//
// 为什么要有它：表面、输入换算、IME 桥、弹层请求、帧泵这几件事在七个宿主上
// 逻辑完全一样，只有"怎么拿到画布"和"怎么把事件翻译过来"不同。
// 这部分一散开就是七份实现，七份实现一定会漂——漂出来的表现是
// "WPF 上能按 Ctrl+C，Eto 上不能"，而这种差异最难查。
// 基座把这些共性收在一处，宿主腿只剩真正不同的那几行。
//
// 坐标口径（全工程只在这里出现一次乘除）：
//   - 内核一律用逻辑单位（96dpi 基准）绘制；
//   - 宿主交给基座的画布若**没有**预乘缩放，基座替它乘一次（canvas.Scale）；
//     宿主若已经把缩放预乘进 CTM（Avalonia 腿实测如此），基座绝不再乘一次；
//   - 宿主给的指针坐标必须是逻辑坐标（DIP/pt），基座不再换算；
//   - 设备像素矩形（脏区、候选窗位置、弹层位置）由内核产出，基座不再换算。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosting
{
    /// <summary>
    /// 宿主适配基座。宿主腿继承它，只需实现"拿画布"与"翻事件"这几件事。
    /// </summary>
    public abstract class UiHostBase : IUiHost, ITextInputSource, IPopupLayerHost, IUiClipboard, IDisposable
    {
        private bool _disposed;
        private bool _composing;
        private string _compositionText = string.Empty;
        private UiThemeController? _themeController;

        /// <summary>构造基座：内核根对象与输入处理器在这里接好。</summary>
        protected UiHostBase()
        {
            Root = new UiRoot(this);
            Events = new UiEventHandler(Root);
            Root.Events = Events;
        }

        /// <summary>内核根对象。宿主把它当控件树的根。</summary>
        public UiRoot Root { get; }

        /// <summary>输入处理器。宿主把归一化事件交给它。</summary>
        public UiEventHandler Events { get; }

        // ---------- IUiHost ----------

        /// <summary>本帧画布。由 <see cref="RenderFrame"/> 在渲染期间设置。</summary>
        public SKCanvas Canvas { get; private set; } = null!;

        /// <summary>宿主表面的设备像素尺寸。</summary>
        public SKSizeI PixelSize { get; private set; }

        /// <summary>设备像素 / 逻辑单位。</summary>
        public float ScaleFactor { get; private set; } = 1f;

        /// <summary>请求重绘。参数是设备像素矩形；全零表示整面重绘。</summary>
        public void Invalidate(SKRectI dirtyPixelRect)
        {
            OnInvalidate(dirtyPixelRect);
        }

        /// <summary>
        /// 请宿主"安排一次重绘"。只唤醒绘制回调，不带脏区——交互发生后必须由它触发那次绘制。
        /// 与"报告脏区"那条通道是两条独立的路：这一条不报脏区，也不计入帧尾的脏区报告。
        /// </summary>
        public void RequestRepaint()
        {
            OnRequestRepaint();
        }

        /// <summary>设置光标。</summary>
        public void SetCursor(UiCursor cursor)
        {
            OnSetCursor(cursor);
        }

        /// <summary>IME 桥。基座自己实现，宿主腿只填组合状态。</summary>
        public ITextInputSource? TextInput
        {
            get { return this; }
        }

        /// <summary>重量层宿主。宿主不支持重量层时返回 null，内核自动降级到轻量层。</summary>
        public IPopupLayerHost? PopupHost
        {
            get { return SupportsHeavyPopup ? this : null; }
        }

        /// <summary>宿主是否支持重量层弹层。默认不支持（轻量层会被裁切，是已知限制）。</summary>
        protected virtual bool SupportsHeavyPopup
        {
            get { return false; }
        }

        // ---------- 宿主腿要实现的钩子 ----------

        /// <summary>宿主把内核的重绘请求转成框架自己的刷新调用。</summary>
        /// <param name="dirtyPixelRect">设备像素脏矩形。</param>
        protected abstract void OnInvalidate(SKRectI dirtyPixelRect);

        /// <summary>
        /// 内核"安排一次重绘"的出口（kick 专用通道）。默认只发 <see cref="RepaintRequested"/> 事件，
        /// 由各宿主壳层订阅后唤醒自己的绘制回调；它与"报告脏区"那条通道互不干扰。
        /// </summary>
        protected virtual void OnRequestRepaint()
        {
            RepaintRequested?.Invoke();
        }

        /// <summary>
        /// 内核请宿主"安排一次重绘"的信号（不带脏区）。壳层订阅它去唤醒绘制回调；
        /// 它与"报告脏区"那条通道分离，避免把"唤醒"误记成"脏区报告"。
        /// </summary>
        public event Action? RepaintRequested;

        /// <summary>宿主设置光标。</summary>
        /// <param name="cursor">光标。</param>
        protected abstract void OnSetCursor(UiCursor cursor);

        /// <summary>宿主开一块独立表面（重量层弹层）。返回 false 表示不支持。</summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>是否开成了。</returns>
        protected virtual bool OnShowPopup(PopupRequest request)
        {
            return false;
        }

        /// <summary>宿主关闭重量层。</summary>
        protected virtual void OnHidePopup()
        {
        }

        /// <summary>宿主开始一次输入法组合。</summary>
        protected abstract void OnStartComposition();

        /// <summary>宿主把组合串交给平台输入法。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        protected abstract void OnUpdateComposition(string composing, int caretOffset);

        /// <summary>宿主结束组合。</summary>
        /// <param name="committedText">上屏文本；空表示取消。</param>
        protected abstract void OnEndComposition(string? committedText);

        /// <summary>宿主摆放输入法候选窗。矩形是设备像素。</summary>
        /// <param name="deviceRect">插入符位置（设备像素）。</param>
        protected abstract void OnCaretDeviceRect(SKRect deviceRect);

        /// <summary>宿主读剪贴板。</summary>
        /// <returns>剪贴板文本。</returns>
        protected virtual string OnClipboardGet()
        {
            return string.Empty;
        }

        /// <summary>宿主写剪贴板。</summary>
        /// <param name="text">文本。</param>
        protected virtual void OnClipboardSet(string text)
        {
        }

        /// <summary>
        /// 宿主的画布是否已经把缩放预乘进 CTM。
        /// Avalonia 腿是 true（框架自己做的），其余腿是 false（基座替它乘）。
        /// </summary>
        protected virtual bool CanvasPreScaled
        {
            get { return false; }
        }

        // ---------- 渲染 ----------

        /// <summary>
        /// 渲染一帧。宿主在自己的绘制回调里调它。
        /// </summary>
        /// <param name="canvas">本帧画布（设备像素）。</param>
        /// <param name="deviceSize">表面设备像素尺寸。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void RenderFrame(SKCanvas canvas, SKSizeI deviceSize, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            if (_disposed) return;

            Canvas = canvas;
            PixelSize = deviceSize;
            if (scale > 0f) ScaleFactor = scale;

            canvas.Save();
            try
            {
                // 逻辑→设备的唯一一次缩放。宿主已经预乘过的腿绝不能再乘一次。
                if (!CanvasPreScaled) canvas.Scale(ScaleFactor);
                Root.Render();
            }
            finally
            {
                canvas.Restore();
            }
        }

        /// <summary>推进动画时钟。宿主在自己的定时器里调它。</summary>
        /// <param name="elapsedMs">距上次推进经过的毫秒数。</param>
        /// <returns>这一帧是否有可见变化。</returns>
        public bool Tick(double elapsedMs)
        {
            return Root.Tick(elapsedMs);
        }

        /// <summary>请求整面重绘。</summary>
        public void RequestFrame()
        {
            Root.RequestFrame();
        }

        /// <summary>
        /// 切到现代浅色外观。样例宿主统一从这里进；默认主题仍是 <see cref="UiTheme.Light()"/>，
        /// 因此既有截图门禁、旧调用方与宿主深浅色切换都不受影响。
        /// </summary>
        public void UseModernTheme()
        {
            Root.Theme = UiTheme.Modern();
            Root.Paints.Apply(Root.Theme);
            Root.RequestFrame();
        }

        /// <summary>
        /// 跟随宿主报告的系统深浅色。宿主 B 层用平台 API 实现
        /// <see cref="IHostThemeProvider"/>（读系统深色 + 订阅平台事件），交给这里完成握手：
        /// provider 当前状态立刻生效，之后 provider 每次变化 → 控制器换主题 → 推给
        /// <see cref="Root"/> 并请求一帧。
        /// </summary>
        /// <remarks>
        /// <para>默认<b>不</b>启用（默认主题仍是 <see cref="UiTheme.Light()"/>，既有截图
        /// 门禁与旧调用方不受影响）。与 <see cref="UseModernTheme"/> 互斥、后调者生效：
        /// 先跟随系统再切现代预设，下次 provider 变化会把主题覆盖回浅/深两档——
        /// 若要回现代预设，重新调 <see cref="UseModernTheme"/> 即可。</para>
        /// <para>握手是纯 A 层胶水（无框架 API），可在内核测试里用替身 provider 无头断言；
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。</para>
        /// </remarks>
        /// <param name="provider">宿主主题提供者。传 null 抛参数异常。</param>
        public void FollowSystemTheme(IHostThemeProvider provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (_disposed) return;
            if (_themeController == null)
            {
                _themeController = new UiThemeController();
                _themeController.ThemeChanged += OnFollowedThemeChanged;
            }

            _themeController.SyncFrom(provider);
            _themeController.ApplyTo(Root);
        }

        private void OnFollowedThemeChanged(UiTheme theme)
        {
            if (_themeController == null || _disposed) return;
            _themeController.ApplyTo(Root);
        }

        // ---------- 输入 ----------

        /// <summary>指针按下。坐标必须是逻辑坐标。</summary>
        /// <param name="point">指针位置。</param>
        public void PointerDown(PointerPoint point)
        {
            Root.OnPointerDown(point);
        }

        /// <summary>指针移动。</summary>
        /// <param name="point">指针位置。</param>
        public void PointerMove(PointerPoint point)
        {
            Root.OnPointerMove(point);
        }

        /// <summary>指针抬起。</summary>
        /// <param name="point">指针位置。</param>
        public void PointerUp(PointerPoint point)
        {
            Root.OnPointerUp(point);
        }

        /// <summary>滚轮。delta 为正表示向上滚。</summary>
        /// <param name="point">指针位置。</param>
        /// <param name="delta">滚动量。</param>
        public void PointerWheel(PointerPoint point, float delta)
        {
            Root.OnPointerWheel(point, delta);
        }

        /// <summary>按键按下。</summary>
        /// <param name="key">按键。</param>
        public void KeyDown(KeyInfo key)
        {
            Root.OnKeyDown(key);
        }

        /// <summary>按键抬起。</summary>
        /// <param name="key">按键。</param>
        public void KeyUp(KeyInfo key)
        {
            Root.OnKeyUp(key);
        }

        /// <summary>指针捕获丢失（宿主失焦、窗口隐藏或宿主自己撤销了捕获）。</summary>
        public void CaptureLost()
        {
            Events.OnCaptureLost();
        }

        // ---------- IME 桥（内核 → 宿主） ----------

        /// <summary>是否处于组合中。</summary>
        public bool IsComposing
        {
            get { return _composing; }
        }

        /// <summary>当前组合串。</summary>
        public string CompositionText
        {
            get { return _compositionText; }
        }

        /// <summary>请求开始组合。</summary>
        public void StartComposition()
        {
            _composing = true;
            OnStartComposition();
        }

        /// <summary>更新组合串。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        public void UpdateComposition(string composing, int caretOffset)
        {
            _compositionText = composing ?? string.Empty;
            _composing = true;
            OnUpdateComposition(_compositionText, caretOffset);
        }

        /// <summary>结束组合。</summary>
        /// <param name="committedText">上屏文本；空表示取消。</param>
        public void EndComposition(string? committedText)
        {
            _composing = false;
            _compositionText = string.Empty;
            OnEndComposition(committedText);
        }

        /// <summary>告知候选窗该出现在哪（设备像素）。</summary>
        /// <param name="deviceRect">插入符位置。</param>
        public void SetCaretDeviceRect(SKRect deviceRect)
        {
            OnCaretDeviceRect(deviceRect);
        }

        // ---------- IME 桥（宿主 → 内核） ----------

        /// <summary>宿主报告一段正文（不经输入法组合的直接输入：英文、数字、符号）。</summary>
        /// <param name="text">正文。</param>
        public void ReportTextInput(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Root.OnTextInput(new TextInputEvent(text));
        }

        /// <summary>宿主报告组合串变化（拼音未上屏）。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        public void ReportComposition(string composing, int caretOffset)
        {
            string s = composing ?? string.Empty;
            _composing = true;
            _compositionText = s;
            Root.OnComposition(new TextCompositionEvent(s, 0, s.Length));
        }

        /// <summary>宿主报告组合提交（输入法上屏）。</summary>
        /// <param name="text">上屏文本。</param>
        public void ReportCompositionCompleted(string text)
        {
            _composing = false;
            _compositionText = string.Empty;
            Root.OnCompositionCompleted(text ?? string.Empty);
        }

        // ---------- 弹层 ----------

        /// <summary>请求打开重量层。</summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>是否开成了。</returns>
        public bool TryShowPopup(PopupRequest request)
        {
            return SupportsHeavyPopup && OnShowPopup(request);
        }

        /// <summary>关闭重量层。</summary>
        public void HidePopup()
        {
            OnHidePopup();
        }

        // ---------- 剪贴板 ----------

        /// <summary>读剪贴板。</summary>
        /// <returns>剪贴板文本。</returns>
        public string GetClipboardText()
        {
            return OnClipboardGet() ?? string.Empty;
        }

        /// <summary>写剪贴板。</summary>
        /// <param name="text">文本。</param>
        public void SetClipboardText(string text)
        {
            OnClipboardSet(text ?? string.Empty);
        }

        // ---------- 生命周期 ----------

        /// <summary>释放内核持有的原生资源。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            // 终态也要收**内核**弹层状态：只 HidePopup() 关掉宿主窗口是不够的——
            // 内核会残留 IsOpen=true，编辑器（如 ColorPopupContent）也收不到
            // OnPopupDismissed，_popupOpen 标记永远复位不了。刚开层就 Dispose 时
            // 尤其明显：CaptureLost() 的那一次失焦豁免会把它一并放过。
            // Popups.Close() 内部会经 IPopupLayerHost.HidePopup() 把宿主窗口关掉，
            // 是幂等的；下面那次 HidePopup() 保留原语义（没开层也给宿主一次收窗机会）。
            Events.Popups.Close();
            HidePopup();
            if (_themeController != null)
            {
                _themeController.Dispose();
                _themeController = null;
            }
            Root.Dispose();
        }
    }
}
