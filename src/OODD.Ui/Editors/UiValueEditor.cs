// 编辑器基类：三个编辑器共同的骨架——焦点接入、文本引擎、画笔、值写回通知。
//
// 三条共性纪律：
//   1. 值写回必须过脏值闸门（缓冲区与上次提交值相同就不发事件），否则属性图里
//      每个中间态都会灌进对象图（探针阶段量过："0."、"-" 这类中间值）。
//   2. 绘制热路径不新建 SKPaint：每个编辑器一支常驻画笔，只改 Color。
//   3. 失焦即提交：焦点离开时把未决编辑结掉，否则用户改完直接点走就丢值。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Theme;

namespace OODD.Ui.Editors
{
    /// <summary>
    /// 全局文本引擎。宿主可以换成自己的实例；没指定时懒建一个共享实例，
    /// 免得编辑器因为拿不到引擎就静默不画字。
    ///
    /// 注意：共享实例不是线程安全的。两个窗口各跑各的 UI 线程时不要共用它——
    /// 内核默认让编辑器借根对象的引擎，绕开这一层共享。
    /// </summary>
    public static class UiTextServices
    {
        private static TextEngine? _current;

        /// <summary>当前文本引擎。</summary>
        public static TextEngine Current
        {
            get
            {
                if (_current == null) _current = new TextEngine();
                return _current;
            }
            set { _current = value; }
        }
    }

    /// <summary>可写回值的编辑器基类。</summary>
    public abstract class UiValueEditor : UiWidget, IUiFocusable, IDisposable
    {
        private readonly SKPaint _brush = new SKPaint();
        private TextEngine? _engine;
        private UiTheme _theme = UiTheme.Light();
        private bool _disposed;

        /// <summary>是否参与 Tab 序。</summary>
        public bool Focusable { get; set; } = true;

        /// <summary>是否可获焦。</summary>
        public bool CanFocus
        {
            get { return Focusable; }
        }

        /// <summary>当前主题快照。绘制时刷新，量算与命中测试在没有绘制时也能用。</summary>
        protected UiTheme Theme
        {
            get { return _theme; }
        }

        /// <summary>常驻画笔。颜色在每次绘制前改，热路径里不新建画笔。</summary>
        protected SKPaint Brush
        {
            get { return _brush; }
        }

        /// <summary>
        /// 文本引擎。优先借根对象的那个——契约里引擎的生命周期跟着根对象，
        /// 缓存也要跟着走，各编辑器各造一份等于缓存全失效。
        /// 还没挂进树时才退回共享实例（那层共享是跨线程的，只在没有根对象时兜底）。
        /// 宿主要指定别的引擎，直接设这个属性。
        /// </summary>
        public TextEngine Engine
        {
            get
            {
                if (_engine != null) return _engine;
                UiRoot? root = Context.Root;
                if (root != null) return root.Engine;
                return UiTextServices.Current;
            }
            set { _engine = value; }
        }

        /// <summary>值写回通知。已过脏值闸门，触发即代表值确实变了。</summary>
        public event Action<UiValueEditor>? ValueCommitted;

        /// <summary>获得焦点。</summary>
        public void FocusIn()
        {
            OnFocusIn();
        }

        /// <summary>失去焦点。此处应当提交或回滚未决编辑。</summary>
        public void FocusOut()
        {
            OnFocusOut();
        }

        /// <summary>获得焦点的钩子。</summary>
        protected virtual void OnFocusIn()
        {
        }

        /// <summary>失去焦点的钩子。默认实现由各编辑器补上"失焦即提交"。</summary>
        protected virtual void OnFocusOut()
        {
        }

        /// <summary>触发值写回通知。</summary>
        protected void RaiseValueCommitted()
        {
            Action<UiValueEditor>? handler = ValueCommitted;
            if (handler != null) handler(this);
        }

        /// <summary>把本帧主题记下来，供量算与命中测试使用。</summary>
        protected void SyncTheme(UiTheme theme)
        {
            _theme = theme;
        }

        /// <summary>
        /// 画"可展开值格"的外壳：静止态也有 1px 圆角外框，右端是一块带竖分隔线的
        /// 箭头按钮区。文本编辑器用同一套边框口径（见 TextEditor.Paint），所以下拉 /
        /// flags 格在没点开之前就能被认出是能展开的控件，而不是一行纯文本加个灰箭头。
        ///
        /// 旧主题颜色只取 GridLineColor / PanelColor / FocusColor / AccentColor；
        /// 现代主题改由设计令牌层按组件状态解析表面色与描边色。
        /// 截图探针的 V 形箭头三条判据都按 UnknownColor 取色，这里一个 UnknownColor
        /// 都不用，才不会给"角上零墨 / 墨量是 V 形"添墨把它们弄红。
        /// </summary>
        /// <param name="canvas">画布。</param>
        /// <param name="bounds">值格矩形。</param>
        /// <param name="theme">主题。</param>
        /// <param name="focused">是否处于焦点态。</param>
        /// <param name="popupOpen">本格的弹层是否正开着。</param>
        protected void PaintExpandableChrome(SKCanvas canvas, SKRect bounds, UiTheme theme,
                                             bool focused, bool popupOpen)
        {
            SKPaint brush = Brush;

            bool modern = theme.ModernChrome;
            float radius = modern ? theme.CornerRadius : 3f;

            // 组件状态：禁用压过一切，弹层展开 = active，其余 = normal。
            // 只有现代主题才走令牌解析；旧主题三条 V 形箭头判据按 UnknownColor 取色，
            // 这里一个 UnknownColor 都不用，取值也保持原样。
            UiComponentState state = !IsEnabled ? UiComponentState.Disabled
                : (popupOpen ? UiComponentState.Active : UiComponentState.Normal);
            UiStatePalette palette = UiDesignTokens.Resolve(theme, state);

            // 箭头按钮区的浅底先铺：正文与 V 形箭头随后由各编辑器画在它上面。
            // x 取整数，Fill 出来的那一列就是纯色，像素判据读得准。
            // HandyControl 风格：现代主题下按钮区用主色淡底，静止态也能看出"这里能点"。
            float dividerX = (float)Math.Round(bounds.Right - 18f);
            brush.Style = SKPaintStyle.Fill;
            brush.Color = modern
                ? (popupOpen ? theme.AccentColor : new SKColor(225, 240, 254))
                : theme.PanelColor;
            canvas.DrawRect(new SKRect(dividerX, bounds.Top + 1f, bounds.Right - 1f, bounds.Bottom - 1f), brush);

            // 竖分隔线：把右端切成一个"按钮"，静止态也看得出这里有得点。
            // 旧主题仍取 GridLineColor，V 形箭头三条判据按 UnknownColor 取色，互不串味。
            brush.Color = modern
                ? (popupOpen ? theme.AccentColor : theme.SectionAccentColor)
                : theme.GridLineColor;
            canvas.DrawRect(new SKRect(dividerX, bounds.Top + 1f, dividerX + 1f, bounds.Bottom - 1f), brush);

            // 整格外框：焦点用焦点色，弹层开着用强调色，静止态用浅描边。
            brush.Style = SKPaintStyle.Stroke;
            brush.StrokeWidth = focused && theme.CaretWidth > 0f ? theme.CaretWidth : 1f;
            brush.Color = focused ? theme.FocusColor
                : (popupOpen ? theme.AccentColor : (modern ? palette.Border : theme.GridLineColor));
            SKRect frame = new SKRect(bounds.Left + 0.5f, bounds.Top + 0.5f,
                                      bounds.Right - 0.5f, bounds.Bottom - 0.5f);
            canvas.DrawRoundRect(frame, radius, radius, brush);

            if (modern && focused)
            {
                // 焦点双层：实边框之外再套一圈半透明环，宽度与扩散取基础尺度令牌。
                brush.StrokeWidth = UiTokenScale.FocusRingWidth;
                brush.Color = theme.StateFocusRingColor;
                float spread = UiTokenScale.FocusRingSpread;
                SKRect ring = new SKRect(frame.Left - spread, frame.Top - spread,
                                         frame.Right + spread, frame.Bottom + spread);
                canvas.DrawRoundRect(ring, radius + spread, radius + spread, brush);
            }

            brush.Style = SKPaintStyle.Fill;
        }

        /// <summary>释放画笔等本编辑器持有的原生资源。</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>释放本编辑器持有的原生资源。</summary>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (disposing) _brush.Dispose();
        }
    }
}
