// 颜色编辑器：色块 + 十六进制 + Alpha。
//
// 它补的是交接文档 5.1 里那一行「颜色 ⚠️ 文本可写 #AARRGGBB」——
// 文本能写只是最薄的一层：用户要挑颜色时得自己查 RGB 数值，
// 要调透明度时得知道 alpha 放在十六进制的前两位。
//
// 派生自 TextEditor，沿用既定的"单字段编辑器一律派生 TextEditor"规矩：
// 打字的那部分（插入符、选区、IME、脏值闸门、失焦即提交）只有一份实现。
// 颜色编辑器改的是"显示成什么样"与"提交前怎么收拾文本"。
//
// 四条口径：
//   1. **色块就是颜色本身**。色块用 SKColor 直接填，不做混合、不做近似——
//      屏幕上那一块像素必须等于模型里的颜色值，不等于就是画错了。
//      这是本编辑器唯一可以机检的正对照：取像素，比对数值。
//   2. **Hex 双向**。文本可打字（用户直接写 #AARRGGBB），
//      挑颜色也会把 Hex 文本改写（用户看得见挑到的是哪个值）。
//      两条路最后落到同一个规范形式，界面上不出现两种写法。
//   3. **Alpha 单独可调**。拖 Alpha 条只动 Alpha 通道，RGB 三个通道原样保留。
//      拖到 0 与拖到 255 之间走，其余通道一点不碰。
//   4. **脏值闸门**。值没变不发事件（与其它编辑器同一条纪律）。
//
// 调色板：16 个基本色 + 灰阶。灰阶那一行是给人调"深浅"用的，
// 纯色饱和度已经封顶，深浅调不回来。

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;
using OODD.Ui.Controls;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Text;

namespace OODD.Ui.Editors
{
    /// <summary>颜色编辑器：色块 + Hex 文本 + Alpha 通道 + 拾色器弹层。</summary>
    public class ColorEditor : TextEditor, IPopupHostingEditor
    {
        /// <summary>调色板：16 个基本色。</summary>
        private static readonly SKColor[] Palette =
        {
            new SKColor(0, 0, 0), new SKColor(128, 128, 128),
            new SKColor(192, 192, 192), new SKColor(255, 255, 255),
            new SKColor(128, 0, 0), new SKColor(255, 0, 0),
            new SKColor(128, 64, 0), new SKColor(255, 128, 0),
            new SKColor(128, 128, 0), new SKColor(255, 255, 0),
            new SKColor(0, 128, 0), new SKColor(0, 255, 0),
            new SKColor(0, 128, 128), new SKColor(0, 255, 255),
            new SKColor(0, 0, 128), new SKColor(0, 0, 255),
        };

        /// <summary>灰阶：8 级。</summary>
        private static readonly SKColor[] Grays =
        {
            new SKColor(0, 0, 0), new SKColor(36, 36, 36),
            new SKColor(73, 73, 73), new SKColor(109, 109, 109),
            new SKColor(146, 146, 146), new SKColor(182, 182, 182),
            new SKColor(219, 219, 219), new SKColor(255, 255, 255),
        };

        private SKColor _color = SKColor.Empty;
        private byte _alpha = 255;

        // 调色板展开后的实际色块（基本色 + 灰阶），供绘制与命中测试共用。
        private readonly List<SKColor> _swatches = new List<SKColor>();

        // Alpha 条的几何。绘制与命中测试必须用同一份，否则看得见的条点不中。
        private SKRect _alphaBar = SKRect.Empty;
        private bool _draggingAlpha;

        // 拾色器弹层：调色板网格的布局常量。绘制与命中测试共用 GetPaletteCellRect，
        // 两边各算一份必然错位（画出来的格点不中是最常见的症状）。
        /// <summary>调色板网格列数（24 色 → 8 列 × 3 行）。</summary>
        public const int PaletteColumns = 8;
        private const float PalettePadding = 6f;
        private const float PaletteGap = 2f;

        // 弹层状态。PopupService 由网格在指针按下/传播引擎时挂上（IPopupHostingEditor 既有接线）。
        private IPopupService? _popupService;
        private bool _popupOpen;

        // 色块的 Hex 文本（重量层宿主按它画竖直列表，与轻量层网格挑的是同一份色）。
        private readonly List<string> _swatchHex = new List<string>();

        /// <summary>构造颜色编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本（"#AARRGGBB" 或等价写法）。</param>
        public ColorEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            RebuildSwatches();
            ParseHex(initialValue, out SKColor parsed, out byte alpha);
            _color = parsed;
            _alpha = alpha;
            AlignValue = SKTextAlign.Left;
        }

        /// <summary>当前颜色（RGB 三通道 + Alpha 分开存）。</summary>
        public SKColor Color
        {
            get { return new SKColor(_color.Red, _color.Green, _color.Blue, _alpha); }
        }

        /// <summary>当前 Alpha 通道（0–255）。</summary>
        public byte Alpha
        {
            get { return _alpha; }
        }

        /// <summary>调色板色块（基本色 + 灰阶）。</summary>
        public IReadOnlyList<SKColor> Swatches
        {
            get { return _swatches; }
        }

        /// <summary>Alpha 条的矩形（树坐标）。绘制与命中测试同源。</summary>
        public SKRect AlphaBarBounds
        {
            get { return _alphaBar; }
        }

        /// <summary>色块的矩形（树坐标）。</summary>
        public SKRect SwatchBounds
        {
            get { return SwatchRect(); }
        }

        // ---------- 拾色器弹层 ----------

        /// <summary>弹层服务。为空时点色块不会打开弹层。由网格挂上。</summary>
        public IPopupService? PopupService
        {
            get { return _popupService; }
            set { _popupService = value; }
        }

        /// <summary>锚点格子下标。随弹层请求发给宿主；没有锚点时为 -1。</summary>
        public int OwnerCellIndex { get; set; } = -1;

        /// <summary>重量层竖直列表的行高（逻辑单位）。轻量层网格不用它，宿主画 Hex 列表用。</summary>
        public float ItemHeight { get; set; } = 20f;

        /// <summary>弹层当前是否打开。由管理器的四条关闭路径经 OnPopupDismissed 复位。</summary>
        public bool IsPopupOpen
        {
            get { return _popupOpen; }
        }

        /// <summary>
        /// 打开拾色器弹层。走 L6 弹层请求，锚点指向本格。
        /// 只读/禁用格不开层——与 SetColor/PickSwatch 同一条只读纪律。
        /// </summary>
        /// <returns>弹层确实打开了 true。</returns>
        public bool OpenPopup()
        {
            IPopupService? service = _popupService;
            if (service == null) return false;
            if (!IsEnabled || IsReadOnly) return false;
            if (_swatches.Count == 0) return false;

            SKRect content = ComputePaletteBounds();
            SKRect surface = UiSurfaceMapping.ToSurface(content, this);
            ColorPopupContent popup = new ColorPopupContent(this, content, surface);
            _popupOpen = service.Show(popup);
            return _popupOpen;
        }

        /// <summary>弹层矩形（树坐标）：挂在本格下方，高度按调色板行数算。</summary>
        private SKRect ComputePaletteBounds()
        {
            SKRect bounds = Bounds;
            float height = GetPaletteHeight(bounds.Width);
            return new SKRect(bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom + height);
        }

        /// <summary>给定弹层宽度时的网格高度：行数 × 格高 + 上下留白 + 行缝。</summary>
        /// <param name="width">弹层内容宽度（逻辑单位）。</param>
        public float GetPaletteHeight(float width)
        {
            float cell = PaletteCellSize(width);
            int rows = (_swatches.Count + PaletteColumns - 1) / PaletteColumns;
            return 2f * PalettePadding + rows * cell + (rows - 1) * PaletteGap;
        }

        /// <summary>
        /// 弹层里第 index 号色块的矩形。**绘制与命中测试共用这一份**：
        /// 轻量层绘制传 ContentBounds（树坐标），命中传 SurfaceBounds（表面坐标），
        /// 格宽只跟宽度有关、两个空间一致，于是画出来的格与点得中的格同源。
        /// </summary>
        /// <param name="index">色块下标（0 起）。</param>
        /// <param name="contentBounds">弹层内容矩形（与点同一坐标空间）。</param>
        public SKRect GetPaletteCellRect(int index, SKRect contentBounds)
        {
            float cell = PaletteCellSize(contentBounds.Width);
            int col = index % PaletteColumns;
            int row = index / PaletteColumns;
            float left = contentBounds.Left + PalettePadding + col * (cell + PaletteGap);
            float top = contentBounds.Top + PalettePadding + row * (cell + PaletteGap);
            return new SKRect(left, top, left + cell, top + cell);
        }

        /// <summary>格宽：宽度扣掉留白与列缝后均分；过窄时夹到 4px，绘制与高度共用同一夹值。</summary>
        private static float PaletteCellSize(float width)
        {
            float inner = width - 2f * PalettePadding - (PaletteColumns - 1) * PaletteGap;
            float cell = inner / PaletteColumns;
            return cell < 4f ? 4f : cell;
        }

        /// <summary>当前颜色在调色板里的下标（按 RGB 比对）；不在表里返回 -1。</summary>
        private int CurrentSwatchIndex()
        {
            for (int i = 0; i < _swatches.Count; i++)
            {
                if (_swatches[i].Red == _color.Red && _swatches[i].Green == _color.Green
                    && _swatches[i].Blue == _color.Blue)
                {
                    return i;
                }
            }
            return -1;
        }

        // ---------- 取值 ----------

        /// <summary>
        /// 外部刷新：把模型里的颜色摆到编辑器上。
        /// 模型给的是字符串（"#AARRGGBB"）——模型层不认识 SKColor，
        /// 它只认十六进制文本，这条路是两边唯一都能说清的话。
        /// </summary>
        /// <param name="value">模型里的值，可能为 null。</param>
        /// <param name="displayText">模型值格式化后的文本。</param>
        public override void ShowValue(object? value, string displayText)
        {
            string text = displayText ?? string.Empty;
            if (!ParseHex(text, out SKColor parsed, out byte alpha)) return;
            if (parsed.Red == _color.Red && parsed.Green == _color.Green
                && parsed.Blue == _color.Blue && alpha == _alpha) return;

            _color = parsed;
            _alpha = alpha;
            SetBuffer(FormatHex());
        }

        /// <summary>当前显示文本（"#AARRGGBB"）。</summary>
        public string HexText
        {
            get { return FormatHex(); }
        }

        // ---------- 颜色操作 ----------

        /// <summary>
        /// 设颜色（不含 Alpha）。挑调色板上的色块走这条路。
        /// Alpha 保持不变——挑一个红色不该把用户的透明度悄悄抹掉。
        /// </summary>
        /// <param name="color">新颜色（Alpha 通道被忽略）。</param>
        /// <returns>颜色确实变了 true。</returns>
        public bool SetColor(SKColor color)
        {
            // 只读格拒一切改动：色块不许挑、Alpha 不许拖。
            // 只查 IsEnabled 不够——编辑器可能没被禁用但仍是只读的。
            if (!IsEnabled || IsReadOnly) return false;
            if (color.Red == _color.Red && color.Green == _color.Green && color.Blue == _color.Blue)
            {
                return false;
            }
            _color = new SKColor(color.Red, color.Green, color.Blue);
            ApplyChange();
            return true;
        }

        /// <summary>
        /// 设 Alpha。**只动 Alpha 通道**，RGB 三通道原样保留。
        /// 这是"Alpha 单独可调"的实现处——拖条与打字都走它。
        /// </summary>
        /// <param name="alpha">新 Alpha（0–255，越界钳制）。</param>
        /// <returns>Alpha 确实变了 true。</returns>
        public bool SetAlpha(int alpha)
        {
            if (!IsEnabled || IsReadOnly) return false;
            int clamped = alpha < 0 ? 0 : (alpha > 255 ? 255 : alpha);
            byte next = (byte)clamped;
            if (next == _alpha) return false;
            _alpha = next;
            ApplyChange();
            return true;
        }

        /// <summary>
        /// Alpha 条上按下：立刻按位置设定 Alpha 并开始拖动。
        /// </summary>
        /// <param name="point">指针位置（树坐标）。</param>
        /// <returns>点在 Alpha 条上 true。</returns>
        public bool BeginAlphaDrag(PointerPoint point)
        {
            if (!IsEnabled) return false;
            if (!_alphaBar.Contains(point.X, point.Y)) return false;
            _draggingAlpha = true;
            ApplyAlphaFromPoint(point.X);
            return true;
        }

        /// <summary>Alpha 条拖动中：按位置更新 Alpha。</summary>
        /// <param name="point">指针位置（树坐标）。</param>
        /// <returns>正在拖动 true。</returns>
        public bool ContinueAlphaDrag(PointerPoint point)
        {
            if (!_draggingAlpha) return false;
            ApplyAlphaFromPoint(point.X);
            return true;
        }

        /// <summary>Alpha 拖动结束。</summary>
        public void EndAlphaDrag()
        {
            _draggingAlpha = false;
        }

        /// <summary>点调色板上的第几号色块。</summary>
        /// <param name="index">色块下标（0 起）。</param>
        /// <returns>点中了 true。</returns>
        public bool PickSwatch(int index)
        {
            if (!IsEnabled) return false;
            if (index < 0 || index >= _swatches.Count) return false;
            return SetColor(_swatches[index]);
        }

        /// <summary>色块几何（树坐标）。绘制与命中测试同源。</summary>
        private SKRect SwatchRect()
        {
            SKRect bounds = Bounds;
            float size = bounds.Height - 8f;
            if (size > 14f) size = 14f;
            if (size < 8f) size = 8f;
            float top = bounds.Top + (bounds.Height - size) * 0.5f;
            return new SKRect(bounds.Left + 4f, top, bounds.Left + 4f + size, top + size);
        }

        /// <summary>Alpha 条几何（树坐标）。</summary>
        private SKRect AlphaBarRect()
        {
            SKRect bounds = Bounds;
            float width = 6f;
            float height = bounds.Height - 8f;
            if (height < 8f) height = 8f;
            float top = bounds.Top + (bounds.Height - height) * 0.5f;
            return new SKRect(bounds.Right - width - 4f, top, bounds.Right - 4f, top + height);
        }

        /// <summary>按指针横坐标算 Alpha。</summary>
        private void ApplyAlphaFromPoint(float x)
        {
            SKRect bar = _alphaBar;
            if (bar.Width <= 0f) return;
            float ratio = (x - bar.Left) / bar.Width;
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            SetAlpha((int)Math.Round(ratio * 255f));
        }

        /// <summary>
        /// 颜色变了：刷新 Hex 文本并提交。
        ///
        /// 写回的是规范形式的 Hex 文本——模型层把它转成颜色值，
        /// 中间这一层不出现第二种表示。
        /// </summary>
        private void ApplyChange()
        {
            SetBuffer(FormatHex());
            CommitValue();
        }

        // ---------- 输入 ----------

        /// <inheritdoc />
        public override bool OnPointerDown(PointerPoint point)
        {
            // Alpha 条优先：它压在最右边，文本区不与它重叠。
            if (BeginAlphaDrag(point)) return true;

            // 点左侧色块＝打开拾色器弹层，不是开始打字。色块在最左、Alpha 条在最右，
            // 两者与正文都不重叠；只读/禁用格不开层（OpenPopup 自己守）。
            if (SwatchRect().Contains(point.X, point.Y))
            {
                OpenPopup();
                return true;
            }

            return base.OnPointerDown(point);
        }

        /// <inheritdoc />
        public override bool OnPointerMove(PointerPoint point)
        {
            if (ContinueAlphaDrag(point)) return true;
            return base.OnPointerMove(point);
        }

        /// <inheritdoc />
        public override bool OnPointerUp(PointerPoint point)
        {
            if (_draggingAlpha)
            {
                EndAlphaDrag();
                return true;
            }
            return base.OnPointerUp(point);
        }

        /// <inheritdoc />
        public override void OnPointerCaptureLost()
        {
            EndAlphaDrag();
            base.OnPointerCaptureLost();
        }

        /// <inheritdoc />
        public override bool OnTextInput(string text)
        {
            // 颜色文本只收十六进制字符与 "#"：颜色名不收——
            // "red" 在不同运行时上的解析结果不一样（见模型层的实测记录）。
            if (!IsAcceptable(text)) return false;
            return base.OnTextInput(text);
        }

        /// <inheritdoc />
        public override bool OnComposition(string composing, int start, int length)
        {
            if (!IsAcceptable(composing)) return false;
            return base.OnComposition(composing, start, length);
        }

        /// <inheritdoc />
        public override bool OnCompositionCompleted(string text)
        {
            if (!IsAcceptable(text)) return false;
            return base.OnCompositionCompleted(text);
        }

        /// <summary>这个字符能不能进缓冲区。只收 "#" 与十六进制数字与 a–f。</summary>
        private static bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '#') continue;
                if (c >= '0' && c <= '9') continue;
                if (c >= 'a' && c <= 'f') continue;
                if (c >= 'A' && c <= 'F') continue;
                return false;
            }
            return true;
        }

        // ---------- 提交 ----------

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            // 解析不了就原样交出去：模型层的转换器会拒绝它，网格把错误显示出来。
            // 编辑器不自己吞错误——吞了的话用户看不到"这个值没写进去"。
            if (!ParseHex(text, out SKColor parsed, out byte alpha)) return text;

            _color = parsed;
            _alpha = alpha;
            return FormatHex();
        }

        // ---------- 收拾 ----------

        /// <summary>规范形式："#AARRGGBB"，十六进制小写，alpha 在最前。</summary>
        private string FormatHex()
        {
            return "#" + Hex(_alpha) + Hex(_color.Red) + Hex(_color.Green) + Hex(_color.Blue);
        }

        private static string Hex(byte value)
        {
            return value.ToString("x2", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 解析十六进制颜色。接受 "#AARRGGBB" / "#RRGGBB" / "#RGB"（可带 "#"）。
        /// 口径与模型层的 PropertyValueConverter 一致——两边必须一样，
        /// 否则编辑器里显示的颜色与模型里存的对不上。
        /// </summary>
        /// <param name="text">待解析文本。</param>
        /// <param name="color">解析出的颜色。</param>
        /// <param name="alpha">解析出的 Alpha。</param>
        /// <returns>解析成功 true。</returns>
        public static bool ParseHex(string text, out SKColor color, out byte alpha)
        {
            color = SKColor.Empty;
            alpha = 255;
            if (string.IsNullOrEmpty(text)) return false;

            string s = text.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);

            byte r, g, b;
            if (s.Length == 8)
            {
                // "#AARRGGBB"：alpha 在最前，与 SKColor.ToString() 同口径。
                if (!TryByte(s, 0, out alpha)) return false;
                if (!TryByte(s, 2, out r)) return false;
                if (!TryByte(s, 4, out g)) return false;
                if (!TryByte(s, 6, out b)) return false;
            }
            else if (s.Length == 6)
            {
                if (!TryByte(s, 0, out r)) return false;
                if (!TryByte(s, 2, out g)) return false;
                if (!TryByte(s, 4, out b)) return false;
                alpha = 255;
            }
            else if (s.Length == 3)
            {
                byte r3, g3, b3;
                if (!TryDigit(s[0], out r3)) return false;
                if (!TryDigit(s[1], out g3)) return false;
                if (!TryDigit(s[2], out b3)) return false;
                r = (byte)((r3 << 4) | r3);
                g = (byte)((g3 << 4) | g3);
                b = (byte)((b3 << 4) | b3);
                alpha = 255;
            }
            else
            {
                return false;
            }

            color = new SKColor(r, g, b);
            return true;
        }

        private static bool TryByte(string text, int offset, out byte value)
        {
            value = 0;
            if (offset + 1 >= text.Length) return false;
            if (!TryDigit(text[offset], out byte hi)) return false;
            if (!TryDigit(text[offset + 1], out byte lo)) return false;
            value = (byte)((hi << 4) | lo);
            return true;
        }

        private static bool TryDigit(char c, out byte value)
        {
            value = 0;
            if (c >= '0' && c <= '9') { value = (byte)(c - '0'); return true; }
            if (c >= 'a' && c <= 'f') { value = (byte)(c - 'a' + 10); return true; }
            if (c >= 'A' && c <= 'F') { value = (byte)(c - 'A' + 10); return true; }
            return false;
        }

        /// <summary>重建调色板色块表。</summary>
        private void RebuildSwatches()
        {
            _swatches.Clear();
            _swatchHex.Clear();
            for (int i = 0; i < Palette.Length; i++) _swatches.Add(Palette[i]);
            for (int i = 0; i < Grays.Length; i++) _swatches.Add(Grays[i]);
            for (int i = 0; i < _swatches.Count; i++)
            {
                SKColor c = _swatches[i];
                _swatchHex.Add("#ff" + Hex(c.Red) + Hex(c.Green) + Hex(c.Blue));
            }
        }

        // ---------- 绘制 ----------

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            // 色块与 Alpha 条的宽度只跟行高有关，先按新矩形算出来再交给基类排文本：
            // 文本左边界需要 ValueInsetLeft，而基类 Arrange 才是定它的那一处。
            Bounds = finalRect;
            ValueInsetLeft = SwatchRect().Width + 4f;
            ValueInsetRight = AlphaBarRect().Width + 4f;
            base.Arrange(finalRect);
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            // 色块与 Alpha 条的几何先算好：绘制与命中测试共用同一份，
            // 各自算必然错位（画出来的条点不中是最常见的症状）。
            SKRect swatch = SwatchRect();
            _alphaBar = AlphaBarRect();

            // 文本已在 Arrange 里让开左色块与右 Alpha 条（ValueInsetLeft/Right），
            // 这里只把装饰画进让出来的两条带里，不再叠在正文上。
            base.Paint(canvas, theme);

            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = new SKColor(_color.Red, _color.Green, _color.Blue, _alpha);
            canvas.DrawRect(swatch, Brush);

            // 色块描边：与底色区分开，否则深色块在深色主题上就"消失"了。
            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1f;
            Brush.Color = theme.GridLineColor;
            canvas.DrawRect(new SKRect(swatch.Left + 0.5f, swatch.Top + 0.5f,
                swatch.Right - 0.5f, swatch.Bottom - 0.5f), Brush);

            // Alpha 条：底槽 + 已填充部分。
            SKRect bar = _alphaBar;
            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = theme.SelectionColor;
            canvas.DrawRect(bar, Brush);

            float filled = bar.Width * (_alpha / 255f);
            Brush.Color = new SKColor(_color.Red, _color.Green, _color.Blue, 255);
            canvas.DrawRect(new SKRect(bar.Left, bar.Top, bar.Left + filled, bar.Bottom), Brush);

            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1f;
            Brush.Color = theme.GridLineColor;
            canvas.DrawRect(new SKRect(bar.Left + 0.5f, bar.Top + 0.5f,
                bar.Right - 0.5f, bar.Bottom - 0.5f), Brush);
        }

        // ---------- 弹层内容 ----------

        /// <summary>
        /// 拾色器弹层内容。轻量层与 WinForms 重量层都由内核 PaintContent 画成色块网格（二维命中）；
        /// 其余六腿重量层由宿主按 Items（Hex 文本）画成竖直列表（下标命中）——三路挑的是同一份色，
        /// 最后都落到 PickSwatch。六腿不必改，WinForms 命中改走二维（见交接文档 0.25）。
        /// </summary>
        private sealed class ColorPopupContent : IPopupGridContent, IPopupDismissAware
        {
            private readonly ColorEditor _owner;
            private readonly SKRect _contentBounds;
            private readonly SKRect _surfaceBounds;

            internal ColorPopupContent(ColorEditor owner, SKRect contentBounds, SKRect surfaceBounds)
            {
                _owner = owner;
                _contentBounds = contentBounds;
                _surfaceBounds = surfaceBounds;
            }

            /// <summary>弹层被收掉（点外面 / ESC / 滚轮 / 选完收层）：抹掉"我开着弹层"的标记。</summary>
            public void OnPopupDismissed()
            {
                _owner._popupOpen = false;
            }

            public IReadOnlyList<string> Items
            {
                get { return _owner._swatchHex; }
            }

            public int SelectedIndex
            {
                get { return _owner.CurrentSwatchIndex(); }
            }

            public int OwnerCellIndex
            {
                get { return _owner.OwnerCellIndex; }
            }

            public object? Payload
            {
                get { return _owner; }
            }

            public float ItemHeight
            {
                get { return _owner.ItemHeight; }
            }

            public SKRect ContentBounds
            {
                get { return _contentBounds; }
            }

            public SKRect SurfaceBounds
            {
                get { return _surfaceBounds; }
            }

            /// <summary>重量层宿主点选第 index 项：与轻量层挑同一格色。</summary>
            public bool SelectItem(int index)
            {
                return _owner.PickSwatch(index);
            }

            /// <summary>轻量层二维命中：点中哪格挑哪格。命中几何与绘制同源（GetPaletteCellRect）。</summary>
            public bool SelectAtPoint(SKPoint surfacePoint)
            {
                for (int i = 0; i < _owner._swatches.Count; i++)
                {
                    SKRect cell = _owner.GetPaletteCellRect(i, _surfaceBounds);
                    if (cell.Contains(surfacePoint.X, surfacePoint.Y))
                    {
                        // 挑色可能因脏值闸门返回 false（点的就是当前色），但点中了一格就该收层——
                        // 返回 true 表示"命中了一格"，与值变没变无关。
                        _owner.PickSwatch(i);
                        return true;
                    }
                }
                return false;
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                SKRect box = _contentBounds;
                float radius = theme.ModernChrome ? theme.CornerRadius : 4f;

                // 软投影 + 圆角底，与下拉弹层、flags 勾选弹层风格统一。
                using (var shadow = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.ModernChrome ? theme.ElevationShadowColor : new SKColor(0, 0, 0, 36) })
                {
                    canvas.DrawRoundRect(new SKRect(box.Left + 1f, box.Top + 2f, box.Right + 1f, box.Bottom + 2f), radius + 1f, radius + 1f, shadow);
                }

                using (var bg = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.PopupBgColor })
                using (var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = theme.ModernChrome ? theme.ToolbarBorderColor : theme.GridLineColor })
                {
                    var rounded = new SKRoundRect(box, radius, radius);
                    canvas.DrawRoundRect(rounded, bg);
                    canvas.DrawRoundRect(rounded, border);

                    canvas.Save();
                    canvas.ClipRoundRect(rounded, antialias: true);

                    // 色块用编辑器共享画笔填，不每格 new 一支（弹层虽是 transient，也没必要抖 GC）。
                    SKPaint brush = _owner.Brush;
                    brush.IsAntialias = true;
                    int selected = _owner.CurrentSwatchIndex();
                    for (int i = 0; i < _owner._swatches.Count; i++)
                    {
                        SKRect cell = _owner.GetPaletteCellRect(i, box);

                        // 色块就是颜色本身：直接填 SKColor，不混合不近似（与内联色块同一条纪律）。
                        brush.Style = SKPaintStyle.Fill;
                        brush.Color = _owner._swatches[i];
                        canvas.DrawRect(cell, brush);

                        brush.Style = SKPaintStyle.Stroke;
                        brush.StrokeWidth = 1f;
                        brush.Color = theme.GridLineColor;
                        canvas.DrawRect(new SKRect(cell.Left + 0.5f, cell.Top + 0.5f,
                            cell.Right - 0.5f, cell.Bottom - 0.5f), brush);

                        // 当前色描一圈强调色：用户看得出弹层里哪一格是现在选中的。
                        if (i == selected)
                        {
                            brush.StrokeWidth = 2f;
                            brush.Color = theme.AccentColor;
                            canvas.DrawRect(new SKRect(cell.Left + 1f, cell.Top + 1f,
                                cell.Right - 1f, cell.Bottom - 1f), brush);
                        }
                    }

                    canvas.Restore();
                }
            }
        }
    }
}
