// 网格的行：标签格 + 值格。
//
// 三条口径：
//   1. 行高是常数。虚拟化按"行下标 × 行高"算位置，所以行高一旦不等，
//      滚动与命中的坐标就都算不准了——所以行自己不接受"不等高"这种排版。
//   2. 命中测试不往编辑器里钻。整行是一个命中单位：
//      点箭头是展开/折叠，点值格是编辑，点标签是选中。
//      指针事件由行转交给网格统一处理，编辑器的行为由网格转发给编辑器。
//   3. 展开箭头画在标签格里，缩进跟着层级走。
//      箭头的矩形在排版时算好并留在行上，命中测试直接用，不在命中路径上重算几何。
//
// 坐标口径：行、标签、编辑器的 Bounds 都在**内容坐标**里（内容坐标 = 表面坐标 + 滚动偏移）。
// 视口在绘制时把画布平移 -scrollOffset，所以内容坐标 y 在表面上就是 y - scrollOffset。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layout;

namespace OODD.PropertyGrid
{
    /// <summary>
    /// 行上的集合结构操作。网格在绑定行时按模型的真实能力算好，行自己只负责画与命中。
    /// <see cref="Add"/> 画在集合行与 null 子对象行上（常驻，主操作要一眼看得见）；
    /// <see cref="Remove"/>／<see cref="MoveUp"/>／<see cref="MoveDown"/> 画在元素行上，
    /// 只在这一行是当前行或正被指针对着时出现（几万行的列表不能每条都挂一串按钮）。
    /// </summary>
    [Flags]
    public enum PropertyGridRowAction
    {
        /// <summary>没有任何操作。</summary>
        None = 0,

        /// <summary>新增：集合行＝在末尾追加一个空白元素；null 子对象行＝就地构造实例。</summary>
        Add = 1,

        /// <summary>删除这一项（集合按下标删，字典按键删）。</summary>
        Remove = 2,

        /// <summary>上移一项。</summary>
        MoveUp = 4,

        /// <summary>下移一项。</summary>
        MoveDown = 8,

        /// <summary>新增键值对：字典容器行上的"＋"，点下去不是追加空白元素，
        /// 而是进"键名输入"态，回车才真正写入一个带默认值的键。</summary>
        AddKey = 16,
    }

    /// <summary>标签格：缩进 + 展开箭头 + 显示名。</summary>
    public sealed class PropertyGridLabelWidget : UiPaintableWidget
    {
        private readonly SKPath _triangle = new SKPath();
        private TextEngine? _engine;
        private string _text = string.Empty;
        private int _depth;
        private bool _isExpandable;
        private bool _isExpanded;
        private bool _isGroupHeader;
        private float _indentWidth = 16f;
        private float _arrowSize = 8f;
        private float _cellPadding = 4f;
        private float _fontSize = 14f;
        private SKRect _arrowBounds;

        /// <summary>显示文本。</summary>
        public string Text
        {
            get { return _text; }
            set { _text = value ?? string.Empty; }
        }

        /// <summary>层级深度。</summary>
        public int Depth
        {
            get { return _depth; }
            set { _depth = value < 0 ? 0 : value; }
        }

        /// <summary>是否有子节点（有则画箭头）。</summary>
        public bool IsExpandable
        {
            get { return _isExpandable; }
            set { _isExpandable = value; }
        }

        /// <summary>是否已展开（决定箭头朝向）。</summary>
        public bool IsExpanded
        {
            get { return _isExpanded; }
            set { _isExpanded = value; }
        }

        /// <summary>是否是分类标题行。</summary>
        public bool IsGroupHeader
        {
            get { return _isGroupHeader; }
            set { _isGroupHeader = value; }
        }

        /// <summary>每级缩进宽度。</summary>
        public float IndentWidth
        {
            get { return _indentWidth; }
            set { _indentWidth = value < 0f ? 0f : value; }
        }

        /// <summary>箭头边长。</summary>
        public float ArrowSize
        {
            get { return _arrowSize; }
            set { _arrowSize = value <= 0f ? 1f : value; }
        }

        /// <summary>内边距。</summary>
        public float CellPadding
        {
            get { return _cellPadding; }
            set { _cellPadding = value < 0f ? 0f : value; }
        }

        /// <summary>文本引擎。没给就用画布上下文里的引擎，再退到共享实例。</summary>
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

        /// <summary>箭头的矩形（内容坐标）。不是可展开行时为空。</summary>
        public SKRect ArrowBounds
        {
            get { return _arrowBounds; }
        }

        /// <summary>文本的左边界（内容坐标）。</summary>
        public float TextLeft { get; private set; }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            float indent = _depth * _indentWidth;
            float arrow = _isExpandable ? _arrowSize + _cellPadding : 0f;
            float text = Engine.Measure(_text, _fontSize);
            return new SKSize(indent + arrow + _cellPadding + text, 0f);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            float indent = _depth * _indentWidth;
            float x = finalRect.Left + indent + _cellPadding;
            if (_isExpandable)
            {
                float size = _arrowSize;
                float top = finalRect.Top + (finalRect.Height - size) * 0.5f;
                _arrowBounds = new SKRect(x, top, x + size, top + size);
                TextLeft = x + size + _cellPadding;
            }
            else
            {
                _arrowBounds = SKRect.Empty;
                TextLeft = x;
            }
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            if (!IsVisible) return;
            _fontSize = theme.ValueFontSize;

            if (_isExpandable)
            {
                SKRect arrow = _arrowBounds;
                _triangle.Reset();
                if (_isExpanded)
                {
                    // 展开：朝下的三角。
                    _triangle.MoveTo(arrow.Left, arrow.Top);
                    _triangle.LineTo(arrow.Right, arrow.Top);
                    _triangle.LineTo(arrow.Left + arrow.Width * 0.5f, arrow.Bottom);
                }
                else
                {
                    // 折叠：朝右的三角。
                    _triangle.MoveTo(arrow.Left, arrow.Top);
                    _triangle.LineTo(arrow.Right, arrow.Top + arrow.Height * 0.5f);
                    _triangle.LineTo(arrow.Left, arrow.Bottom);
                }

                _triangle.Close();
                StrokePaint.Style = SKPaintStyle.Fill;
                StrokePaint.Color = theme.LabelColor;
                canvas.DrawPath(_triangle, StrokePaint);
            }

            float baseline = Bounds.Top + (Bounds.Height + _fontSize * 0.7f) * 0.5f;
            StrokePaint.Style = SKPaintStyle.Fill;
            StrokePaint.Color = _isGroupHeader
                ? (theme.ModernChrome ? theme.SectionTitleColor : theme.AccentColor)
                : theme.LabelColor;
            Engine.Draw(canvas, _text, TextLeft, baseline, _fontSize, SKTextAlign.Left, StrokePaint);
        }

        /// <summary>释放本控件持有的原生资源（三角路径与常驻画笔）。</summary>
        public void Release()
        {
            _triangle.Dispose();
            Dispose();
        }
    }

    /// <summary>
    /// 网格的一行：标签格 + 值格。
    ///
    /// 它是 UiContainer 而不是叶子控件：编辑器必须是行的子节点，
    /// 这样内核才能沿父链找到弹层服务（下拉框要弹到表面上）、
    /// 才能把画布上下文下发到编辑器（编辑器要拿主题与文本引擎）。
    /// </summary>
    public sealed class PropertyGridRowWidget : UiContainer, IUiPointerHandler, IPopupAnchorHost, IDisposable
    {
        private readonly SKPaint _fill = new SKPaint();
        private readonly SKPaint _action = new SKPaint { IsAntialias = true };
        private readonly SKPaint _chrome = new SKPaint { IsAntialias = true };
        private bool _isActive;
        private bool _disposed;
        private UiWidget? _editor;

        private static readonly PropertyGridRowAction[] ActionOrder =
        {
            PropertyGridRowAction.Add,
            PropertyGridRowAction.AddKey,
            PropertyGridRowAction.MoveUp,
            PropertyGridRowAction.MoveDown,
            PropertyGridRowAction.Remove,
        };

        private SKRect _rectAdd;
        private SKRect _rectAddKey;
        private SKRect _rectMoveUp;
        private SKRect _rectMoveDown;
        private SKRect _rectRemove;

        /// <summary>构造一行。</summary>
        /// <param name="owner">所属网格。</param>
        public PropertyGridRowWidget(PropertyGridWidget owner)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _fill.IsAntialias = true;
            _fill.Style = SKPaintStyle.Fill;
            _chrome.Style = SKPaintStyle.Fill;
            Label = new PropertyGridLabelWidget();
            Add(Label);
        }

        /// <summary>所属网格。</summary>
        public PropertyGridWidget Owner { get; }

        /// <summary>标签格。</summary>
        public PropertyGridLabelWidget Label { get; }

        /// <summary>
        /// 值格里的编辑器。没有值的行（分类标题）为空。
        /// 换编辑器等于换子节点：父指针必须跟上，弹层才找得到宿主。
        /// </summary>
        public UiWidget? Editor
        {
            get { return _editor; }
            set
            {
                if (ReferenceEquals(_editor, value)) return;
                if (_editor != null) Remove(_editor);
                _editor = value;
                if (value != null) Add(value);
            }
        }

        /// <inheritdoc />
        public bool HasPopupAnchor
        {
            get
            {
                // 命中链终止在行控件上，输入层看不到值格编辑器；这个布尔是它
                // 判断"这一击落在另一个下拉格上"的唯一依据。只读/禁用的下拉
                // 不该被当成可切换的锚点（它的 OpenPopup 本来也不会成功）。
                var hosting = _editor as IPopupHostingEditor;
                return hosting != null && _editor != null && _editor.IsEnabled;
            }
        }

        /// <summary>当前投影里的这一行。</summary>
        public PropertyRow Row { get; set; } = null!;

        /// <summary>在投影里的下标。</summary>
        public int RowIndex { get; set; }

        /// <summary>标签列宽。</summary>
        public float LabelColumnWidth { get; set; } = 150f;

        /// <summary>这一格的值类型。转换写回时按它翻译。</summary>
        public Type? ValueType { get; set; }

        /// <summary>是否是当前选中行。</summary>
        public bool IsActive
        {
            get { return _isActive; }
            set { _isActive = value; }
        }

        /// <summary>结构操作按钮的边长（逻辑单位）。</summary>
        internal const float ActionButtonSize = 16f;

        /// <summary>
        /// 这一行能做的结构操作。由网格在绑定行时按模型的真实能力算好：
        /// 集合行给 <see cref="PropertyGridRowAction.Add"/>，元素行给删除与上下移，
        /// 只读集合与不可增删的集合（队列、哈希集）一律为 <see cref="PropertyGridRowAction.None"/>。
        /// </summary>
        public PropertyGridRowAction Actions { get; internal set; }

        /// <summary>某个结构操作按钮在这行上的矩形（内容坐标）。没有这一项时返回空矩形。</summary>
        /// <param name="action">操作。</param>
        public SKRect ActionBounds(PropertyGridRowAction action)
        {
            switch (action)
            {
                case PropertyGridRowAction.Add: return _rectAdd;
                case PropertyGridRowAction.AddKey: return _rectAddKey;
                case PropertyGridRowAction.MoveUp: return _rectMoveUp;
                case PropertyGridRowAction.MoveDown: return _rectMoveDown;
                case PropertyGridRowAction.Remove: return _rectRemove;
                default: return SKRect.Empty;
            }
        }

        /// <summary>
        /// 这个操作现在是否真的画出来了（也就是能不能点）。
        /// 绘制与命中都走这一条判据，避免出现"看不见但点得着"的暗区。
        /// </summary>
        internal bool IsActionShown(PropertyGridRowAction action)
        {
            if ((Actions & action) == 0) return false;
            // 两个"＋"按钮（集合追加 / 字典新增键）永远画出来也永远点得着：
            // 命中发生在认领活动行之前，不能要求"先变成活动行才点得到＋"。
            if (action == PropertyGridRowAction.Add || action == PropertyGridRowAction.AddKey) return true;
            return _isActive || Owner.HoverRowIndex == RowIndex;
        }

        /// <summary>内容坐标落在哪个按钮上（没有则 None）。调用方负责先把表面坐标换算成内容坐标。</summary>
        /// <param name="contentPoint">内容坐标。</param>
        internal PropertyGridRowAction ActionAtContent(SKPoint contentPoint)
        {
            for (int i = 0; i < ActionOrder.Length; i++)
            {
                PropertyGridRowAction action = ActionOrder[i];
                if (!IsActionShown(action)) continue;
                if (ActionBounds(action).Contains(contentPoint)) return action;
            }

            return PropertyGridRowAction.None;
        }

        /// <inheritdoc />
        public override UiWidget? HitChild(SKPoint point)
        {
            return this;
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return new SKSize(available.Width, 0f);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;

            // 按钮带先排：它从值列右边切走一条，值列的下限判据要把它算进去，
            // 否则窄面板上"值列不被压没"只在没有按钮的行上成立。
            float laneWidth = ArrangeActionButtons(finalRect);

            float labelWidth = LabelColumnWidth;
            float ceiling = finalRect.Width - laneWidth - Owner.Options.MinimumValueColumnWidth;
            if (labelWidth > ceiling) labelWidth = ceiling;
            if (labelWidth > finalRect.Width) labelWidth = finalRect.Width;
            if (labelWidth < 0f) labelWidth = 0f;

            Label.Arrange(new SKRect(finalRect.Left, finalRect.Top, finalRect.Left + labelWidth, finalRect.Bottom));

            float valueLeft = finalRect.Left + labelWidth;
            if (_editor != null)
            {
                // 值格让出右侧那条按钮带：按钮压着文字画，谁都读不清。
                _editor.Arrange(new SKRect(valueLeft, finalRect.Top, finalRect.Right - laneWidth, finalRect.Bottom));
            }
        }

        /// <summary>
        /// 按 <see cref="Actions"/> 里已有的位排布按钮带，返回占用的宽度。
        /// 宽度只跟"能做哪些操作"有关，跟"现在看得见几个"无关——按钮带在悬停时不能变宽变窄，
        /// 否则鼠标一进这一行，值格就跟着左右跳。
        /// </summary>
        private float ArrangeActionButtons(SKRect row)
        {
            _rectAdd = SKRect.Empty;
            _rectAddKey = SKRect.Empty;
            _rectMoveUp = SKRect.Empty;
            _rectMoveDown = SKRect.Empty;
            _rectRemove = SKRect.Empty;

            if (Actions == PropertyGridRowAction.None) return 0f;

            float size = ActionButtonSize;
            float gap = 2f;
            float top = row.Top + (row.Height - size) * 0.5f;
            float right = row.Right - 2f;
            int slots = 0;

            // 从右往左填：显示顺序是「＋ ＋ ↑ ↓ －」，反着遍历正好让删除贴最右边。
            for (int i = ActionOrder.Length - 1; i >= 0; i--)
            {
                PropertyGridRowAction action = ActionOrder[i];
                if ((Actions & action) == 0) continue;

                float left = right - size;
                var rect = new SKRect(left, top, right, top + size);
                switch (action)
                {
                    case PropertyGridRowAction.Add: _rectAdd = rect; break;
                    case PropertyGridRowAction.AddKey: _rectAddKey = rect; break;
                    case PropertyGridRowAction.MoveUp: _rectMoveUp = rect; break;
                    case PropertyGridRowAction.MoveDown: _rectMoveDown = rect; break;
                    case PropertyGridRowAction.Remove: _rectRemove = rect; break;
                }

                right = left - gap;
                slots++;
            }

            if (slots == 0) return 0f;
            return size * slots + gap * (slots - 1) + 4f;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            bool isGroupHeader = Row != null && Row.IsGroupHeader;
            bool card = theme.ModernChrome && !isGroupHeader;

            SKColor baseColor = _isActive ? theme.SelectionColor
                : (Owner.HoverRowIndex == RowIndex ? theme.RowHoverColor
                : ((RowIndex & 1) == 1 ? theme.RowStripeColor : theme.PanelColor));

            if (card)
            {
                // HandyControl 整行卡片：主体底色仍是 RowBackground() 能反推的三种取样色，
                // 只在上下左右各留 1px 缝 + 圆角 + 极淡描边，把"一行=一张卡"做出来。
                // 取样区从 Bounds.Top+2 / Bottom-2 起，避开 1px 缝与圆角，判据口径不变。
                SKRect chip = new SKRect(Bounds.Left + 1f, Bounds.Top + 1f,
                                         Bounds.Right - 1f, Bounds.Bottom - 1f);
                float radius = theme.CornerRadius > 2f ? 4f : theme.CornerRadius;
                _fill.Color = baseColor;
                canvas.DrawRoundRect(chip, radius, radius, _fill);
                _chrome.Style = SKPaintStyle.Stroke;
                _chrome.StrokeWidth = 1f;
                // 卡片描边用比行分隔线更深一档的灰蓝，HandyControl 卡片的边界要看得见。
                _chrome.Color = new SKColor(203, 213, 225);
                canvas.DrawRoundRect(chip, radius, radius, _chrome);
                _chrome.Style = SKPaintStyle.Fill;
            }
            else
            {
                _fill.Color = baseColor;
                canvas.DrawRect(Bounds, _fill);
            }


            if (theme.ModernChrome && isGroupHeader)
            {
                // 分类标题：近白底 + 最左 3px 强调竖条 + 浅灰胶囊 + 深蓝黑标题。
                // 竖条占 Left..Left+3，标签文字从 Left+4 起（见 Arrange/TextLeft），互不覆盖。
                _chrome.Style = SKPaintStyle.Fill;
                _chrome.Color = theme.GroupHeaderBgColor;
                canvas.DrawRect(Bounds, _chrome);

                SKRect chip = new SKRect(Bounds.Left + 6f, Bounds.Top + 3f,
                                         Bounds.Left + Math.Max(8f, LabelColumnWidth - 8f), Bounds.Bottom - 3f);
                _chrome.Color = theme.GroupHeaderChipColor;
                canvas.DrawRoundRect(chip, theme.CornerRadius, theme.CornerRadius, _chrome);
                // 卡片描边：HandyControl 的分组标题像一张有边界的淡色卡片，不是一块糊上去的色斑。
                _chrome.Style = SKPaintStyle.Stroke;
                _chrome.StrokeWidth = 1f;
                _chrome.Color = theme.SectionAccentColor;
                canvas.DrawRoundRect(chip, theme.CornerRadius, theme.CornerRadius, _chrome);
                _chrome.Style = SKPaintStyle.Fill;

                _chrome.Color = theme.SectionAccentColor;
                canvas.DrawRect(new SKRect(Bounds.Left, Bounds.Top + 3f,
                                           Bounds.Left + 3f, Bounds.Bottom - 3f), _chrome);
            }

            // 交给容器基类：它会先把画布上下文写给标签与编辑器，再逐个绘制。
            // 标签与编辑器的上下文来自这一层父指针，文本引擎与主题因此一致。
            base.Paint(canvas, theme);

            if (theme.ModernChrome && !isGroupHeader
                && (_isActive || Owner.HoverRowIndex == RowIndex))
            {
                // 选中/悬停行左侧 2px 指示条：整行底色仍由上面三种取样色决定，
                // 这里只多一条状态色，不碰 RowBackground() 反推的底色。
                _chrome.Style = SKPaintStyle.Fill;
                _chrome.Color = _isActive ? theme.SectionAccentColor : theme.BorderStrongColor;
                canvas.DrawRect(new SKRect(Bounds.Left + 2f, Bounds.Top + 2f,
                                           Bounds.Left + 4f, Bounds.Bottom - 2f), _chrome);
            }

            if (theme.ModernChrome && !isGroupHeader)
            {
                // 行间只留一条极淡底线；不画到行外，避免污染"末行之下空白带零墨"。
                _chrome.Style = SKPaintStyle.Stroke;
                _chrome.StrokeWidth = 1f;
                _chrome.Color = theme.RowSeparatorColor;
                canvas.DrawLine(Bounds.Left + 8f, Bounds.Bottom - 0.5f,
                                Bounds.Right - 8f, Bounds.Bottom - 0.5f, _chrome);
                _chrome.Style = SKPaintStyle.Fill;
            }

            PaintActionButtons(canvas, theme);
        }

        /// <summary>
        /// 画结构操作按钮。全部用矢量笔画，不走字体：
        /// ↑↓ 这类箭头字形在打包字体里不保证有，画成豆腐块比没有按钮更糟。
        /// </summary>
        private void PaintActionButtons(SKCanvas canvas, UiTheme theme)
        {
            for (int i = 0; i < ActionOrder.Length; i++)
            {
                PropertyGridRowAction action = ActionOrder[i];
                if (!IsActionShown(action)) continue;

                SKRect rect = ActionBounds(action);
                if (rect.Width <= 0f || rect.Height <= 0f) continue;

                float cx = rect.MidX;
                float cy = rect.MidY;
                _action.Style = SKPaintStyle.Stroke;
                _action.StrokeWidth = 1.4f;
                _action.StrokeCap = SKStrokeCap.Round;
                // 两个"＋"都画主题色：集合追加与字典新增键都代表"加东西"。
                _action.Color = (action == PropertyGridRowAction.Add || action == PropertyGridRowAction.AddKey)
                    ? theme.AccentColor
                    : theme.LabelColor;

                switch (action)
                {
                    case PropertyGridRowAction.Add:
                    case PropertyGridRowAction.AddKey:
                        canvas.DrawLine(rect.Left + 3f, cy, rect.Right - 3f, cy, _action);
                        canvas.DrawLine(cx, rect.Top + 3f, cx, rect.Bottom - 3f, _action);
                        break;
                    case PropertyGridRowAction.Remove:
                        canvas.DrawLine(rect.Left + 3f, cy, rect.Right - 3f, cy, _action);
                        break;
                    case PropertyGridRowAction.MoveUp:
                        canvas.DrawLine(cx - 4f, cy + 3f, cx, cy - 3f, _action);
                        canvas.DrawLine(cx, cy - 3f, cx + 4f, cy + 3f, _action);
                        break;
                    case PropertyGridRowAction.MoveDown:
                        canvas.DrawLine(cx - 4f, cy - 3f, cx, cy + 3f, _action);
                        canvas.DrawLine(cx, cy + 3f, cx + 4f, cy - 3f, _action);
                        break;
                }
            }
        }

        /// <inheritdoc />
        public bool OnPointerDown(PointerPoint point)
        {
            return Owner.HandleRowPointerDown(this, point);
        }

        /// <inheritdoc />
        public bool OnPointerMove(PointerPoint point)
        {
            Owner.HoverRowIndex = RowIndex;
            Owner.IsSplitterHovered = false;
            IUiPointerHandler? handler = Editor as IUiPointerHandler;
            return handler != null && handler.OnPointerMove(point);
        }

        /// <inheritdoc />
        public bool OnPointerUp(PointerPoint point)
        {
            IUiPointerHandler? handler = Editor as IUiPointerHandler;
            return handler != null && handler.OnPointerUp(point);
        }

        /// <inheritdoc />
        public void OnPointerCaptureLost()
        {
            IUiPointerHandler? handler = Editor as IUiPointerHandler;
            if (handler != null) handler.OnPointerCaptureLost();
        }

        /// <summary>释放本行持有的原生资源（标签、编辑器、常驻画笔）。</summary>
        public void Release()
        {
            if (_disposed) return;
            _disposed = true;

            UiWidget? editor = _editor;
            _editor = null;
            if (editor != null)
            {
                Remove(editor);
                IDisposable? disposable = editor as IDisposable;
                if (disposable != null) disposable.Dispose();
            }

            Label.Release();
            _fill.Dispose();
            _chrome.Dispose();
            Clear();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Release();
        }
    }

    /// <summary>
    /// 行容器：把物化出来的行按内容坐标摆好。
    ///
    /// 它是 UiContainer 而不是 UiWidget：行必须是容器的子节点，
    /// 这样父指针才连得上（内核的焦点环沿父链找可获焦控件），
    /// 画布上下文也由容器在绘制前下发。
    /// </summary>
    internal sealed class PropertyGridRowArea : UiContainer, IUiPointerHandler
    {
        private readonly PropertyGridWidget _owner;

        internal PropertyGridRowArea(PropertyGridWidget owner)
        {
            _owner = owner;
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return new SKSize(available.Width, available.Height);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            _owner.ArrangeRows(finalRect);
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            // 交给容器基类：它会先把画布上下文写给每一行，再逐行绘制。
            base.Paint(canvas, theme);
        }

        /// <inheritdoc />
        public override UiWidget? HitChild(SKPoint point)
        {
            return _owner.HitRows(point);
        }

        /// <summary>指针在行区空白处移动：清掉悬停（没有落在具体行上）。</summary>
        public bool OnPointerMove(PointerPoint point)
        {
            _owner.HoverRowIndex = -1;
            _owner.IsSplitterHovered = false;
            return false;
        }

        public bool OnPointerDown(PointerPoint point) => false;
        public bool OnPointerUp(PointerPoint point) => false;
        public void OnPointerCaptureLost() { }
    }
}
