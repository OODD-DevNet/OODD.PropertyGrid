// flags（位组合）枚举编辑器：多选。
//
// 它修的是交接文档 5.1 里标着"❌ 行为错误"的那一条：
// 原先用普通下拉处理所有枚举，而下拉的语义是**整值替换**——
// 选一项就把整个值换成那一项。flags 上这等于"勾一个位把别的位全抹掉"。
// 第二个缺陷：显示用 Enum.GetName，组合值不是任何已定义的成员名，返回 null，
// 于是 flags 组合值在格子里显示成空白。
//
// 三条口径：
//   1. 勾选是**位运算**：勾一位只动那一位，其余位原样保留。
//      取消勾选同理——只去掉那一位，不是清零。
//   2. 组合成员（ReadWrite = Read | Write）按"全齐才算勾上"处理：
//      勾它就是把它的每一位都置上，已经全齐再勾一次就是全部清掉。
//   3. 脏值闸门：值没变不发事件（与其它编辑器同一条纪律）。
//
// 显示文本用 .NET flags 的同一套口径：大值优先拆，拆不掉的余数按数字补在后面。
// 弹层候选项带 "[x] / [ ]" 前缀——重量层由宿主按 Items 自己画，
// 前缀是纯文本，于是七条腿一个字都不用改就能画出勾选标记。

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;
using OODD.Ui.Controls;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Layer;

namespace OODD.Ui.Editors
{
    /// <summary>位组合（flags）枚举编辑器：多位可同时勾选。</summary>
    public sealed class FlagsEnumEditor : UiValueEditor, IUiKeyHandler, IUiPointerHandler,
        IPopupHostingEditor, IUiValueChannel
    {
        /// <summary>一个可勾选的成员。</summary>
        private sealed class FlagsMember
        {
            internal FlagsMember(string name, long bits)
            {
                Name = name;
                Bits = bits;
            }

            internal string Name { get; }

            internal long Bits { get; }
        }

        private readonly Type _enumType;
        private readonly List<FlagsMember> _members = new List<FlagsMember>();
        private readonly List<FlagsMember> _ordered = new List<FlagsMember>();
        private readonly List<string> _items = new List<string>();
        private long _bits;
        private string _displayText = "0";
        private IPopupService? _popupService;
        private bool _popupOpen;

        /// <summary>构造编辑器。</summary>
        /// <param name="enumType">带 FlagsAttribute 的枚举类型。</param>
        public FlagsEnumEditor(Type enumType)
        {
            _enumType = enumType ?? throw new ArgumentNullException(nameof(enumType));
            if (!enumType.IsEnum) throw new ArgumentException("只有枚举类型才有位组合。", nameof(enumType));

            foreach (string name in Enum.GetNames(enumType))
            {
                object? parsed = Enum.Parse(enumType, name);
                long bits = parsed == null ? 0L : Convert.ToInt64(parsed, CultureInfo.InvariantCulture);
                _members.Add(new FlagsMember(name, bits));
            }

            // 大值优先拆：大值在前，小组合会被它吃掉，这正是 .NET flags 的口径。
            _ordered.AddRange(_members);
            _ordered.Sort((a, b) => a.Bits.CompareTo(b.Bits));

            RefreshItems();
        }

        /// <summary>枚举类型。</summary>
        public Type EnumType
        {
            get { return _enumType; }
        }

        /// <summary>可勾选的成员（按声明顺序）。</summary>
        public IReadOnlyList<string> MemberNames
        {
            get
            {
                List<string> names = new List<string>(_members.Count);
                for (int i = 0; i < _members.Count; i++) names.Add(_members[i].Name);
                return names;
            }
        }

        /// <summary>当前位值。</summary>
        public long Bits
        {
            get { return _bits; }
        }

        /// <summary>当前值（枚举实例）。</summary>
        public object? EnumValue
        {
            get { return Enum.ToObject(_enumType, _bits); }
        }

        /// <summary>候选文本。带 "[x] / [ ]" 勾选前缀；宿主按它画重量层。</summary>
        public IReadOnlyList<string> Items
        {
            get { return _items; }
        }

        /// <summary>
        /// 锚点格子下标。随弹层请求发给宿主；没有锚点时为 -1。
        /// </summary>
        public int OwnerCellIndex { get; set; } = -1;

        /// <summary>弹层服务。为空时点击不会打开弹层。</summary>
        public IPopupService? PopupService
        {
            get { return _popupService; }
            set { _popupService = value; }
        }

        /// <summary>单项高度（逻辑单位）。</summary>
        public float ItemHeight { get; set; } = 20f;

        /// <summary>
        /// 弹层当前是否打开。由弹层管理器的四条关闭路径共同维护（见
        /// <see cref="IPopupDismissAware"/>）——以前它开过一次就永远返回 true，值不可信。
        /// </summary>
        public bool IsPopupOpen
        {
            get { return _popupOpen; }
        }

        /// <summary>值写回宿主。已过脏值闸门，触发即代表值确实变了。</summary>
        public event Action<object?>? ValueChanged;

        /// <summary>勾选态变了。宿主靠它重画弹层。</summary>
        public event Action? StateChanged;

        /// <summary>当前显示文本（"Read, Write"）。</summary>
        public string DisplayText
        {
            get { return _displayText; }
        }

        /// <summary>
        /// 外部刷新。把模型里的值重新显示到编辑器上，不触发写回事件。
        /// </summary>
        /// <param name="value">模型里的值。</param>
        /// <param name="displayText">模型值格式化后的文本（值不可用时的兜底来源）。</param>
        public void ShowValue(object? value, string displayText)
        {
            long bits = _bits;
            if (value != null && _enumType.IsInstanceOfType(value))
            {
                bits = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
            else if (!string.IsNullOrEmpty(displayText))
            {
                bits = ParseBits(displayText);
            }

            if (bits == _bits) return;

            _bits = bits;
            _displayText = FormatBits(bits);
            RefreshItems();
            RaiseStateChanged();
        }

        /// <summary>
        /// 切换某一位的勾选态。位运算：只动这一位，其余位原样保留。
        /// </summary>
        /// <param name="index">成员下标（0 起）。</param>
        /// <returns>切换成功 true；下标越界或编辑器不可用时 false。</returns>
        public bool Toggle(int index)
        {
            if (!IsEnabled) return false;
            if (index < 0 || index >= _members.Count) return false;

            FlagsMember member = _members[index];
            if (member.Bits == 0) return false;

            // 组合成员按"全齐才算勾上"处理：全齐就整体清掉，否则整体置上。
            long next = (_bits & member.Bits) == member.Bits
                ? (_bits & ~member.Bits)
                : (_bits | member.Bits);

            if (next == _bits) return false;   // 脏值闸门

            _bits = next;
            _displayText = FormatBits(_bits);
            RefreshItems();

            Action<object?>? handler = ValueChanged;
            if (handler != null) handler(EnumValue);
            RaiseValueCommitted();
            RaiseStateChanged();
            return true;
        }

        /// <summary>某一位当前是不是勾上了。</summary>
        /// <param name="index">成员下标（0 起）。</param>
        /// <returns>勾上了 true。</returns>
        public bool IsChecked(int index)
        {
            if (index < 0 || index >= _members.Count) return false;
            long bits = _members[index].Bits;
            if (bits == 0) return false;
            return (_bits & bits) == bits;
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            float height = ItemHeight;
            if (height < 16f) height = 16f;
            float width = available.Width < 160f ? available.Width : 160f;
            return new SKSize(width, height);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            SyncTheme(theme);
            SKRect bounds = Bounds;
            TextEngine engine = Engine;
            float fontSize = theme.ValueFontSize;
            float baseline = bounds.Top + (bounds.Height + fontSize * 0.7f) * 0.5f;

            // 与下拉编辑器同一套外壳：静止态也看得出是个能展开的控件。
            PaintExpandableChrome(canvas, bounds, theme, IsFocused, IsPopupOpen);

            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = IsEnabled ? theme.ValueColor : theme.UnknownColor;
            engine.Draw(canvas, _displayText, bounds.Left + 4f, baseline, fontSize, SKTextAlign.Left, Brush);

            // 下拉箭头：朝下的 V 形两笔，与 DropdownEditor 同一套形状，用户不会以为换了个控件。
            // 不分配对象（没有 SKPath），稳态每帧零新增托管分配。
            SKRect arrow = new SKRect(bounds.Right - 16f, bounds.Top + 4f, bounds.Right - 4f, bounds.Bottom - 4f);
            Brush.Color = IsFocused ? theme.AccentColor
                : (theme.ModernChrome ? theme.SectionAccentColor : theme.UnknownColor);
            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1.5f;
            float tipX = (arrow.Left + arrow.Right) * 0.5f;
            float tipY = arrow.Bottom - 3f;
            float armY = arrow.Top + 4f;
            canvas.DrawLine(arrow.Left + 2f, armY, tipX, tipY, Brush);
            canvas.DrawLine(tipX, tipY, arrow.Right - 2f, armY, Brush);
            Brush.Style = SKPaintStyle.Fill;
        }

        // ---------- 输入 ----------

        /// <inheritdoc />
        public bool OnKey(KeyInfo key)
        {
            switch (key.Action)
            {
                case KeyAction.Enter:
                case UiEditKey.Action:
                    return OpenPopup();
                default:
                    return false;
            }
        }

        /// <inheritdoc />
        public bool OnPointerDown(PointerPoint point)
        {
            OpenPopup();
            return true;
        }

        /// <inheritdoc />
        public bool OnPointerMove(PointerPoint point)
        {
            return false;
        }

        /// <inheritdoc />
        public bool OnPointerUp(PointerPoint point)
        {
            return false;
        }

        /// <summary>捕获丢失：弹层不靠指针捕获维持，丢弃即可。</summary>
        public void OnPointerCaptureLost()
        {
        }

        // ---------- 弹层 ----------

        /// <summary>打开勾选弹层。走 L6 弹层请求，锚点指向本格。</summary>
        public bool OpenPopup()
        {
            IPopupService? service = _popupService;
            if (service == null) return false;
            if (_members.Count == 0) return false;

            SKRect content = ComputeContentBounds();
            SKRect surface = UiSurfaceMapping.ToSurface(content, this);
            FlagsPopupContent popup = new FlagsPopupContent(this, content, surface);
            _popupOpen = service.Show(popup);
            return _popupOpen;
        }

        /// <summary>弹层矩形（树坐标）：挂在本格下方。</summary>
        private SKRect ComputeContentBounds()
        {
            SKRect bounds = Bounds;
            float height = _members.Count * ItemHeight;
            return new SKRect(bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom + height);
        }

        // ---------- 文本 ----------

        /// <summary>
        /// 按 .NET flags 的口径拼显示文本：大值优先拆，拆不掉的余数按数字补。
        ///
        /// 两条不能错的细节：
        ///   1. 拆的时候从大值往下走（组合成员先被吃掉），但**输出按值升序**——
        ///      "Read, Write" 而不是 "Write, Read"。这一条与模型层的
        ///      PropertyValueConverter.Format（走 IFormattable）必须一致，
        ///      否则复制出来的文本与格子里的显示对不上。
        ///   2. 值为 0 的成员（None）不参与拆解，否则结果里会多出一个 "None"。
        /// </summary>
        private string FormatBits(long bits)
        {
            if (bits == 0) return "0";

            List<string> names = new List<string>();
            long remaining = bits;
            for (int i = _ordered.Count - 1; i >= 0; i--)
            {
                FlagsMember member = _ordered[i];
                if (member.Bits == 0) continue;
                if ((remaining & member.Bits) == member.Bits)
                {
                    names.Add(member.Name);
                    remaining &= ~member.Bits;
                }
            }

            names.Reverse();

            if (remaining != 0) names.Add(remaining.ToString(CultureInfo.InvariantCulture));
            return string.Join(", ", names);
        }

        /// <summary>从文本反解位值（"Read, Write"）。解析不出来就返回 0。</summary>
        private long ParseBits(string text)
        {
            long bits = 0;
            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                for (int m = 0; m < _members.Count; m++)
                {
                    if (!string.Equals(_members[m].Name, part, StringComparison.OrdinalIgnoreCase)) continue;
                    bits |= _members[m].Bits;
                    break;
                }
            }

            return bits;
        }

        /// <summary>重建候选项文本（带勾选前缀）。</summary>
        private void RefreshItems()
        {
            _items.Clear();
            for (int i = 0; i < _members.Count; i++)
            {
                FlagsMember member = _members[i];
                bool isChecked = member.Bits != 0 && (_bits & member.Bits) == member.Bits;
                _items.Add((isChecked ? "[x] " : "[ ] ") + member.Name);
            }
        }

        /// <summary>广播勾选态变化。</summary>
        private void RaiseStateChanged()
        {
            Action? handler = StateChanged;
            if (handler != null) handler();
        }

        // ---------- 弹层内容 ----------

        /// <summary>
        /// flags 弹层的内容。轻量层由内核画，重量层由宿主按 Items 自己画。
        ///
        /// Items 是**活列表**：编辑器改勾选态时原地改这份列表，
        /// 重量层那边下一次重画就能看到新状态，不必重新开一次弹层。
        /// </summary>
        private sealed class FlagsPopupContent : IPopupCheckListContent, IPopupDismissAware
        {
            private readonly FlagsEnumEditor _owner;
            private readonly SKRect _contentBounds;
            private readonly SKRect _surfaceBounds;

            internal FlagsPopupContent(FlagsEnumEditor owner, SKRect contentBounds, SKRect surfaceBounds)
            {
                _owner = owner;
                _contentBounds = contentBounds;
                _surfaceBounds = surfaceBounds;
            }

            /// <summary>
            /// 弹层被收掉：把 owner 那个"我开着弹层"的标记抹掉。
            /// flags 是复选列表，"勾完保持打开"那条路根本不会走到这里（管理器不收层就不通知）。
            /// </summary>
            public void OnPopupDismissed()
            {
                _owner._popupOpen = false;
            }

            public IReadOnlyList<string> Items
            {
                get { return _owner._items; }
            }

            /// <summary>复选列表没有"唯一选中项"，一律 -1。</summary>
            public int SelectedIndex
            {
                get { return -1; }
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

            /// <summary>勾完一位不收层：用户还要接着勾下一位。</summary>
            public bool KeepOpenAfterSelect
            {
                get { return true; }
            }

            public event Action? StateChanged
            {
                add { _owner.StateChanged += value; }
                remove { _owner.StateChanged -= value; }
            }

            public bool IsItemChecked(int index)
            {
                return _owner.IsChecked(index);
            }

            public bool ToggleItem(int index)
            {
                return _owner.Toggle(index);
            }

            /// <summary>
            /// 契约里的 SelectItem 在复选列表上就是"切换这一位"。
            /// 宿主那条路（重量层点选）走的就是它——语义必须和 ToggleItem 一致，
            /// 否则轻量层勾一位、重量层勾一位，行为会不一样。
            /// </summary>
            public bool SelectItem(int index)
            {
                return _owner.Toggle(index);
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                SKRect box = _contentBounds;
                float radius = theme.ModernChrome ? theme.CornerRadius : 4f;

                // 软投影 + 圆角底，与下拉弹层、内联文本框风格统一。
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

                    // 内容按圆角裁剪。
                    canvas.Save();
                    canvas.ClipRoundRect(rounded, antialias: true);
                    TextEngine engine = _owner.Engine;
                    float fontSize = theme.ValueFontSize;
                    float itemHeight = _owner.ItemHeight;
                    for (int i = 0; i < _owner._members.Count; i++)
                    {
                        SKRect row = new SKRect(box.Left, box.Top + i * itemHeight, box.Right, box.Top + (i + 1) * itemHeight);
                        engine.Draw(canvas, _owner._items[i], row.Left + 6f, row.Top + fontSize + 2f,
                            fontSize, SKTextAlign.Left, paints.Value);
                    }
                    canvas.Restore();
                }
            }
        }
    }
}
