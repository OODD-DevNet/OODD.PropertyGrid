// 字体编辑器：族名 / 字号 / 样式 三个字段。
//
// 派生 MultiFieldEditor：每个字段复用 TextCell 的缓冲、插入符与选区状态机，
// 提交时按 ", " 拼成三段文本，与 PropertyValueConverter 完全同口径。
// 内核不认识 FontSpec（OODD.Ui 不引用属性模型层），它只认这段文本——
// 这与 VectorEditor 不认识 Vector2D 是同一条分层纪律。
//
// 样式只有四种规范名，字号必须 > 0，族名不能为空也不能带逗号（否则三段会被拆成四段）。
// 校验失败走 MultiFieldEditor 的既有出口：回滚字段 + ValidationFailed 报错 + 不写回模型。
//
// 族名字段右缘带下拉按钮：候选来自 FontFamilyCatalog（SKFontManager 枚举，
// 几百条装不下一个不滚动的弹层），弹层是窗口化列表（IPopupWindowedListContent）——
// 可见窗口 12 条 + 滚轮滚窗口 + 命中映射走内容自己的几何。挑族只换第 0 段，
// 字号与样式两段原样保留，提交走 MultiFieldEditor 既有校验与脏值闸门。
//
// ⚠️ 下面 TryParseStyleLocal 必须与属性模型层 FontSpec.TryParseStyle **逐字一致**：
// 两边各自解析同一段文本，一旦漂移，界面上放行而模型层拒收（或反过来），
// 表现就是"值莫名其妙弹回去"。FontEditorTests 里有一条交叉验证钉住这点。

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;
using OODD.Ui.Controls;
using OODD.Ui.Layer;

namespace OODD.Ui.Editors
{
    /// <summary>字体编辑器：族名 / 字号 / 样式，族名带下拉候选。</summary>
    public sealed class FontEditor : MultiFieldEditor, IPopupHostingEditor
    {
        /// <summary>可见窗口条数：弹层高度按它算，几百个族名也不撑爆表面。</summary>
        public const int VisibleItemCount = 12;

        private bool _popupOpen;

        /// <summary>构造字体编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="displayText">当前值格式化后的 "族名, 字号, 样式" 文本。</param>
        public FontEditor(string label, string displayText)
            : base()
        {
            AddField("字体", "sans-serif", false);
            AddField("字号", "12", true);
            AddField("样式", "Regular", false);
            ShowValue(null, displayText);
        }

        /// <summary>允许的样式名（与 FontSpec.TryParseStyle 同口径）。</summary>
        public static readonly string[] Styles = { "Regular", "Bold", "Italic", "Bold Italic" };

        // ---------- 弹层接线（IPopupHostingEditor） ----------

        /// <summary>弹层服务。为空时点击不会打开下拉。</summary>
        public IPopupService? PopupService { get; set; }

        /// <summary>锚点格子下标，随弹层请求发给宿主。</summary>
        public int OwnerCellIndex { get; set; } = -1;

        /// <summary>弹层单项高度（逻辑单位）。</summary>
        public float ItemHeight { get; set; } = 20f;

        /// <summary>下拉当前是否打开。四条关闭路径都会经 OnPopupDismissed 抹掉它。</summary>
        public bool IsPopupOpen
        {
            get { return _popupOpen; }
        }

        /// <summary>族名字段右缘的下拉按钮矩形（命中与绘制同一份几何）。</summary>
        public SKRect FamilyButtonBounds
        {
            get { return FamilyButtonRect(); }
        }

        private SKRect FamilyButtonRect()
        {
            SKRect field = FieldRect(0);
            if (field.Width <= 0f || field.Height <= 0f) return SKRect.Empty;
            return new SKRect(field.Right - 14f, field.Top + 2f, field.Right - 2f, field.Bottom - 2f);
        }

        // ---------- 输入 ----------

        /// <summary>按钮命中开下拉，其余交给多字段的命中/光标逻辑。</summary>
        protected override bool OnPointerDownCore(PointerPoint point)
        {
            SKRect button = FamilyButtonRect();
            if (button.Width > 0f && button.Contains(new SKPoint(point.X, point.Y)) && IsEnabled && !IsReadOnly)
            {
                OpenPopup();
                return true;
            }

            return base.OnPointerDownCore(point);
        }

        /// <summary>打开族名下拉。走 L6 弹层请求，锚点指向本格。</summary>
        public bool OpenPopup()
        {
            IPopupService? service = PopupService;
            if (service == null) return false;
            if (IsReadOnly || !IsEnabled) return false;

            IReadOnlyList<string> families = FontFamilyCatalog.Families;
            if (families.Count == 0) return false;

            SKRect content = ComputeContentBounds();
            SKRect surface = UiSurfaceMapping.ToSurface(content, this);
            _popupOpen = service.Show(new FontFamilyPopupContent(this, families, content, surface));
            return _popupOpen;
        }

        /// <summary>Ctrl+Down 开族名下拉（键盘开层路径）；弹层开着时方向键归弹层，其余交给多字段。</summary>
        public override bool OnKey(KeyInfo key)
        {
            if (key.Action == KeyAction.Down && key.Control && !IsReadOnly && IsEnabled)
            {
                if (_popupOpen) return true;
                if (OpenPopup()) return true;
            }
            return base.OnKey(key);
        }

        /// <summary>弹层矩形（树坐标）：挂在本行下方，宽度跟编辑器走，高度是窗口条数 × 行高。</summary>
        private SKRect ComputeContentBounds()
        {
            int count = FontFamilyCatalog.Families.Count;
            int visible = count < VisibleItemCount ? count : VisibleItemCount;
            float width = Bounds.Width > 160f ? Bounds.Width : 160f;
            float height = visible * ItemHeight;
            return new SKRect(Bounds.Left, Bounds.Bottom, Bounds.Left + width, Bounds.Bottom + height);
        }

        /// <summary>挑一个族名：只换第 0 段，字号与样式原样保留，走既有校验与脏值闸门。</summary>
        internal bool PickFamily(string family)
        {
            if (IsReadOnly || !IsEnabled) return false;
            if (string.IsNullOrEmpty(family)) return false;

            BeginEdit();
            if (!IsEditing) return false;
            SetFieldText(0, family);
            CommitEdit();
            return true;
        }

        /// <summary>提交前校验三段文本。</summary>
        /// <param name="combined">三个字段拼起来的文本。</param>
        /// <returns>合法 true；非法时已调 Reject 带上说明。</returns>
        protected override bool ValidateCommit(string combined)
        {
            // 基类守住"字号字段必须真是数值"——IsNumber 的消费者就在那里。
            if (!base.ValidateCommit(combined)) return false;

            string[] parts = SplitComma(combined);
            if (parts.Length != 3)
            {
                Reject("字体需要「族名, 字号, 样式」三段；族名里不能带逗号。");
                return false;
            }

            if (parts[0].Length == 0)
            {
                Reject("字体族名不能为空。");
                return false;
            }

            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
            {
                Reject("字号不是合法数值：\"" + parts[1] + "\"。");
                return false;
            }

            if (size <= 0d || double.IsNaN(size) || double.IsInfinity(size))
            {
                Reject("字号必须大于 0（当前 " + parts[1] + "）。");
                return false;
            }

            bool bold, italic;
            if (!TryParseStyleLocal(parts[2], out bold, out italic))
            {
                Reject("样式只能是 Regular / Bold / Italic / Bold Italic，收到 \"" + parts[2] + "\"。");
                return false;
            }

            return true;
        }

        /// <summary>内核侧的样式解析（不得引用属性模型层）。</summary>
        /// <param name="text">样式文本。</param>
        /// <param name="bold">粗体。</param>
        /// <param name="italic">斜体。</param>
        /// <returns>合法 true。</returns>
        public static bool TryParseStyleLocal(string? text, out bool bold, out bool italic)
        {
            bold = false;
            italic = false;
            if (text == null) return false;

            string t = text.Trim();
            if (string.Equals(t, "Regular", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(t, "Bold", StringComparison.OrdinalIgnoreCase)) { bold = true; return true; }
            if (string.Equals(t, "Italic", StringComparison.OrdinalIgnoreCase)) { italic = true; return true; }
            if (string.Equals(t, "Bold Italic", StringComparison.OrdinalIgnoreCase)
                || string.Equals(t, "Italic Bold", StringComparison.OrdinalIgnoreCase))
            {
                bold = true;
                italic = true;
                return true;
            }

            return false;
        }

        // ---------- 绘制 ----------

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            base.Paint(canvas, theme);
            if (IsEnabled && !IsReadOnly) DrawFamilyButton(canvas, theme);
        }

        /// <summary>族名字段右缘的下拉按钮：不透明小片 + 朝下 V 形，与下拉编辑器的箭头同款。</summary>
        private void DrawFamilyButton(SKCanvas canvas, UiTheme theme)
        {
            SKRect button = FamilyButtonRect();
            if (button.Width <= 0f) return;

            // 不透明小片：族名很长时文本会伸到按钮底下，先垫底色再画箭头，
            // 不然两笔斜线叠在字上是乱纹。（DateTimeEditor 有 ValueInsetRight 让位；
            // 多字段的字段宽由文本实时排出来，没有让位口，这里用垫片兜住。）
            using (var chip = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.PopupBgColor })
            {
                canvas.DrawRoundRect(button, 3f, 3f, chip);
            }

            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1.5f;
            Brush.Color = theme.ModernChrome ? theme.SectionAccentColor : theme.UnknownColor;
            float tipX = (button.Left + button.Right) * 0.5f;
            float tipY = button.Bottom - 4f;
            float armY = button.Top + 5f;
            canvas.DrawLine(button.Left + 4f, armY, tipX, tipY, Brush);
            canvas.DrawLine(tipX, tipY, button.Right - 4f, armY, Brush);
            Brush.Style = SKPaintStyle.Fill;
        }

        // ---------- 弹层内容 ----------

        /// <summary>
        /// 族名弹层内容：窗口化列表。轻量层与重量层共用同一份 PaintContent，
        /// 滚动与命中都按窗口映射，几百个族名不会把弹层撑成一条通天瀑。
        /// 键盘高亮挪动时窗口跟着滚（高亮出窗即把窗口滚到它），Enter 经 PickFamily 落值。
        /// </summary>
        private sealed class FontFamilyPopupContent : IPopupWindowedListContent, IPopupDismissAware, IPopupMutableContent, IPopupKeyboardContent
        {
            private readonly FontEditor _owner;
            private readonly IReadOnlyList<string> _items;
            private readonly SKRect _contentBounds;
            private readonly SKRect _surfaceBounds;
            private readonly int _selectedIndex;
            private int _firstVisible;
            private int _highlight;

            internal FontFamilyPopupContent(FontEditor owner, IReadOnlyList<string> items,
                SKRect contentBounds, SKRect surfaceBounds)
            {
                _owner = owner;
                _items = items;
                _contentBounds = contentBounds;
                _surfaceBounds = surfaceBounds;
                _selectedIndex = FontFamilyCatalog.IndexOf(owner.GetFieldText(0).Trim());

                // 开层就把当前族名滚进窗口（离顶 3 行处），用户立刻看见自己停在哪个族上。
                int maxFirst = _items.Count - VisibleItemCount;
                if (maxFirst < 0) maxFirst = 0;
                _firstVisible = _selectedIndex - 3;
                if (_firstVisible < 0) _firstVisible = 0;
                if (_firstVisible > maxFirst) _firstVisible = maxFirst;
                _highlight = _selectedIndex >= 0 ? _selectedIndex : _firstVisible;
            }

            /// <summary>滚动/翻页后弹层要重画。WinForms 独立弹窗靠这条通知 Invalidate。</summary>
            public event Action? Changed;

            /// <summary>弹层被收掉（点外面 / ESC / 滚轮 / 选完收层）。抹掉 owner 的"我开着"标记。</summary>
            public void OnPopupDismissed()
            {
                _owner._popupOpen = false;
            }

            public IReadOnlyList<string> Items
            {
                get { return _items; }
            }

            public int SelectedIndex
            {
                get { return _selectedIndex; }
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

            public int VisibleItemCount
            {
                get { return FontEditor.VisibleItemCount; }
            }

            public int FirstVisibleIndex
            {
                get { return _firstVisible; }
            }

            public bool WheelScroll(float delta)
            {
                // 滚轮口径与 UiViewport 一致：±120 一档，内部除回来。
                int lines = (int)Math.Round(delta / 120f);
                if (lines == 0 && delta != 0f) lines = delta > 0f ? 1 : -1;

                int maxFirst = _items.Count - VisibleItemCount;
                if (maxFirst < 0) maxFirst = 0;
                int next = _firstVisible - lines;
                if (next < 0) next = 0;
                if (next > maxFirst) next = maxFirst;

                if (next != _firstVisible)
                {
                    _firstVisible = next;
                    Action? handler = Changed;
                    if (handler != null) handler();
                }

                // 到头也消费：滚到底继续滚不该把弹层关掉。
                return true;
            }

            public bool SelectVisibleAt(SKPoint point)
            {
                SKRect rect = _surfaceBounds;
                if (!rect.Contains(point)) return false;

                float itemHeight = ItemHeight;
                if (itemHeight <= 0f) return false;
                int row = (int)((point.Y - rect.Top) / itemHeight);
                int visible = _items.Count - _firstVisible;
                if (visible > VisibleItemCount) visible = VisibleItemCount;
                if (row < 0 || row >= visible) return false;

                return _owner.PickFamily(_items[_firstVisible + row]);
            }

            public bool SelectItem(int index)
            {
                if (index < 0 || index >= _items.Count) return false;
                return _owner.PickFamily(_items[index]);
            }

            // ---------- 键盘（IPopupKeyboardContent） ----------

            public int HighlightedIndex
            {
                get { return _highlight; }
            }

            public bool Move(int delta)
            {
                int count = _items.Count;
                if (count == 0) return false;
                int next = _highlight + delta;
                if (next < 0) next = 0;
                if (next > count - 1) next = count - 1;
                if (next != _highlight)
                {
                    _highlight = next;
                    KeepHighlightVisible();
                    Action? handler = Changed;
                    if (handler != null) handler();
                }
                // 到头没动也算消费：弹层开着时方向键不该漏给焦点导航。
                return true;
            }

            public bool Confirm()
            {
                if (_highlight < 0 || _highlight >= _items.Count) return false;
                return _owner.PickFamily(_items[_highlight]);
            }

            /// <summary>高亮出窗就把窗口滚到它：不滚的话键盘挪几步就挪出弹层可见区，画了也看不见。</summary>
            private void KeepHighlightVisible()
            {
                int maxFirst = _items.Count - VisibleItemCount;
                if (maxFirst < 0) maxFirst = 0;
                if (_highlight < _firstVisible) _firstVisible = _highlight;
                if (_highlight >= _firstVisible + VisibleItemCount) _firstVisible = _highlight - VisibleItemCount + 1;
                if (_firstVisible < 0) _firstVisible = 0;
                if (_firstVisible > maxFirst) _firstVisible = maxFirst;
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                SKRect box = _contentBounds;
                float radius = theme.ModernChrome ? theme.CornerRadius : 4f;

                // 软投影 + 圆角底，与下拉/日历弹层的壳同一款。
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

                    TextEngine engine = _owner.Engine;
                    float fontSize = theme.ValueFontSize;
                    float itemHeight = ItemHeight;

                    int visible = _items.Count - _firstVisible;
                    if (visible > VisibleItemCount) visible = VisibleItemCount;
                    for (int row = 0; row < visible; row++)
                    {
                        int index = _firstVisible + row;
                        SKRect line = new SKRect(box.Left, box.Top + row * itemHeight, box.Right, box.Top + (row + 1) * itemHeight);
                        // 画键盘高亮行（初始与选中行重合）：方向键挪高亮、窗口跟随，已提交族名不动。
                        // Modern 下主题蓝实心+白字；Light 下保持 paints.Fill+paints.Value 零回归。
                        bool highlighted = index == _highlight;
                        if (highlighted)
                        {
                            if (theme.ModernChrome)
                            {
                                using (var hl = new SKPaint { Style = SKPaintStyle.Fill, Color = theme.AccentColor })
                                    canvas.DrawRect(line, hl);
                            }
                            else
                            {
                                canvas.DrawRect(line, paints.Fill);
                            }
                        }
                        SKPaint textPaint = highlighted && theme.ModernChrome
                            ? new SKPaint { Color = SKColors.White, IsAntialias = true }
                            : paints.Value;
                        try
                        {
                            engine.Draw(canvas, _items[index], line.Left + 6f, line.Top + fontSize + 2f,
                                fontSize, SKTextAlign.Left, textPaint);
                        }
                        finally
                        {
                            if (!ReferenceEquals(textPaint, paints.Value)) textPaint.Dispose();
                        }
                    }

                    // 滚动条小片：只当候选真的装不下时才画——看得见"下面还有"，
                    // 也让滚轮有可拖动的心智；装得下的弹层画它就是无消费者的装饰。
                    int count = _items.Count;
                    if (count > VisibleItemCount)
                    {
                        float trackTop = box.Top + 2f;
                        float trackHeight = box.Height - 4f;
                        float thumbHeight = trackHeight * VisibleItemCount / count;
                        if (thumbHeight < 8f) thumbHeight = 8f;
                        float maxFirst = count - VisibleItemCount;
                        float scrollable = trackHeight - thumbHeight;
                        float thumbTop = trackTop + (maxFirst > 0 ? scrollable * _firstVisible / maxFirst : 0f);
                        var thumb = new SKRect(box.Right - 5f, thumbTop, box.Right - 2f, thumbTop + thumbHeight);
                        canvas.DrawRect(thumb, paints.Accent);
                    }

                    canvas.Restore();
                }
            }
        }
    }
}
