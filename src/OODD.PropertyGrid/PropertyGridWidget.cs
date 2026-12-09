// 属性网格本体：把属性模型（路径、描述符、行投影、撤销）与自绘内核（控件树、视口、
// 三个编辑器、输入路由）接起来的那一层。
//
// 这个控件是**与宿主无关**的：宿主只做三件事——
//   1. new 一个属性模型会话（或者把已有的会话交给它）；
//   2. 把本控件挂进自己的控件树；
//   3. 把归一化输入转发给内核（内核再路由到这里）。
// 控件不认识 WPF / Avalonia / MAUI / Eto / Uno / WinForms / WinUI 里的任何一个类型。
//
// 六条设计口径：
//   1. 虚拟化落在"物化行控件"这一层：行投影给出一维行数组，
//      网格只把可见窗口 ± 预取带里的行变成控件，行数一万也是几十个控件。
//   2. 编辑器实例按行键复用：重算投影时同一行（同一路径、同一分类标题）的行控件不重建，
//      正在编辑的那一格因此不会被换掉（换了，正在输入的字就没了）。
//   3. 写回一律经会话：编辑器给什么，网格都先翻译成属性类型，
//      再交给 session.SetValue；失败时把错误显示出来，并把显示回滚成模型里的真值。
//   4. 键盘只有一个焦点：网格自己是那个焦点控件，编辑器的输入由网格转发。
//      这样 ↑↓ 走的是"选中行"，而不是内核焦点环在控件之间乱跳。
//   5. 通知合并之后才重算投影：后台线程改值 → 排空通知 → 一次重算，
//      滚动位置与正在编辑的单元格都保住。
//   6. 错误不吞：setter 抛异常时对象值没变，界面必须把这件事说出来。
//
// 坐标口径：视口在绘制时把画布平移 -scrollOffset，因此
//   表面坐标 y = 内容坐标 y - scrollOffset。
// 行、标签、编辑器的 Bounds 都在内容坐标里；命中测试由内核的视口把表面坐标换到内容坐标。

using System;
using System.Collections.Generic;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.PropertyGrid.Editors;
using OODD.Ui;
using OODD.Ui.Controls;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Layout;
using OODD.Ui.Theme;

namespace OODD.PropertyGrid
{
    /// <summary>网格能执行的命令。宿主把 Ctrl+Z / Ctrl+Y 之类的组合映射到它们。</summary>
    public enum PropertyGridCommand
    {
        /// <summary>什么都不做。</summary>
        None = 0,

        /// <summary>撤销一步。</summary>
        Undo = 1,

        /// <summary>重做一步。</summary>
        Redo = 2,

        /// <summary>把焦点移到搜索框。</summary>
        FocusSearch = 3,

        /// <summary>清空搜索词。</summary>
        ClearSearch = 4,

        /// <summary>在当前行新增：集合末尾追加一项，或就地构造 null 子对象。</summary>
        AddItem = 5,

        /// <summary>删除当前这一项（集合按下标删、字典按键删）。</summary>
        RemoveItem = 6,

        /// <summary>当前这一项上移一格。</summary>
        MoveItemUp = 7,

        /// <summary>当前这一项下移一格。</summary>
        MoveItemDown = 8,
    }

    /// <summary>属性网格控件。与宿主无关。</summary>
    public sealed class PropertyGridWidget : UiContainer, IUiKeyHandler, IUiTextInputHandler, IUiPointerHandler, IUiPointerLeave, IUiFocusable, IUiCaretRectProvider, IDisposable
    {
        private PropertyModelSession _session;
        private readonly PropertyGridOptions _options;
        private readonly TextEditor _searchEditor;
        private readonly UiViewport _viewport;
        private readonly PropertyGridRowArea _rowArea;
        private readonly UiColumnSplitter _splitter;
        private readonly PropertyGridStatusPanel _statusPanel;
        private readonly UiEditorRegistry _editors = UiEditorRegistry.CreateDefault();

        private readonly Dictionary<RowKey, PropertyGridRowWidget> _materialized =
            new Dictionary<RowKey, PropertyGridRowWidget>();
        private readonly List<PropertyGridRowWidget> _materializedOrder = new List<PropertyGridRowWidget>();

        private IReadOnlyList<PropertyRow> _rows = Array.Empty<PropertyRow>();
        private VirtualWindow _window = VirtualScroll.Compute(0, 24f, 0f, 0f, 0);
        private int _activeRowIndex = -1;
        private int _hoverRowIndex = -1;
        private PropertyGridRowWidget? _editingRow;
        private PropertyPath? _pendingAddKeyPath;

        // 多态项类型选择：元素类型是抽象/接口的集合，＋点下去先挑类型再造元素。
        private PropertyPath? _pendingAddItemPath;
        private PropertyRow? _pendingAddItemRow;
        private RowTarget _pendingAddItemTarget;

        // 应用作者登记过的多态候选，按元素类型记在网格上（SetRoot 重建会话时重放）。
        private readonly Dictionary<Type, Type[]> _creatableItemTypes = new Dictionary<Type, Type[]>();
        private TextEditor? _keyEditor;
        private string? _statusText;
        private bool _pendingReprojection;
        private bool _searchPaneActive;

        // 并发修改提示：编辑行被外部改值时置位，Esc 取消据此清提示。
        private bool _editingRowExternallyChanged;
        // 网格最后一次成功写入的路径与值。通知是合流延迟的，写回期间置旗标挡不住回波，
        // 靠「通知值 == 最后写入值」把自有写回的回波与真正的外部修改分开。
        private PropertyPath? _lastWrittenPath;
        private object? _lastWrittenValue;
        private bool _disposed;
        private TextEngine? _engine;
        private IPopupService? _popupService;
        private SKTextAlign? _valueTextAlign;
        private SKRect _alignButtonsRect = SKRect.Empty;
        // 分段控件的悬停项下标（-1=无）。与 HoverRowIndex 一样由指针移动驱动，
        // 只有 ModernChrome 分支读它，旧主题零影响。
        private int _hoverAlignButton = -1;

        /// <summary>构造网格。</summary>
        /// <param name="session">属性模型会话。</param>
        public PropertyGridWidget(PropertyModelSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _options = new PropertyGridOptions();

            _searchEditor = new TextEditor(string.Empty, string.Empty);
            _searchEditor.Focusable = false;
            _searchEditor.ValueChanged += OnSearchTextCommitted;

            _rowArea = new PropertyGridRowArea(this);
            _viewport = new UiViewport();
            _viewport.RowHeight = _options.RowHeight;
            _viewport.Add(_rowArea);

            _splitter = new UiColumnSplitter();
            _splitter.MinimumColumnWidth = _options.MinimumLabelColumnWidth;
            _splitter.ColumnWidth = _options.LabelColumnWidth;
            _splitter.WidthChanged += OnSplitterWidthChanged;

            _statusPanel = new PropertyGridStatusPanel();

            Add(_searchEditor);
            Add(_viewport);
            Add(_splitter);
            Add(_statusPanel);

            _session.Tree.PathChanged += OnTreePathChanged;

            ReProject();
        }

        /// <summary>构造网格并自建会话。</summary>
        /// <param name="root">根对象。</param>
        public PropertyGridWidget(object root)
            : this(new PropertyModelSession(root))
        {
        }

        /// <summary>属性模型会话。</summary>
        public PropertyModelSession Session
        {
            get { return _session; }
        }

        /// <summary>网格参数。改完要调 <see cref="Refresh"/> 才生效。</summary>
        public PropertyGridOptions Options
        {
            get { return _options; }
        }

        /// <summary>
        /// 登记多态集合的可造候选类型（透传给会话的 <see cref="PropertyModelOptions.RegisterCreatableItemTypes"/>）。
        /// 元素类型是抽象类/接口的集合，＋按钮点下去弹类型选择层，候选就来自这里；
        /// 不登记则这个集合没有＋（与具体元素类型集合的行为同源：能造什么由候选表说了算）。
        /// 登记记在网格自己身上，<see cref="SetRoot"/> 重建会话时自动重放——
        /// 换个根对象不该把应用作者声明过的候选丢掉。
        /// </summary>
        /// <param name="elementType">抽象或接口的元素类型。</param>
        /// <param name="itemTypes">候选的具体类型，按弹层展示顺序。</param>
        public void RegisterCreatableItemTypes(Type elementType, params Type[] itemTypes)
        {
            _creatableItemTypes[elementType] = itemTypes;
            _session.Options.RegisterCreatableItemTypes(elementType, itemTypes);
        }

        /// <summary>把网格上登记过的候选重放进当前会话（SetRoot 重建会话后调用）。</summary>
        private void ReplayCreatableItemTypes()
        {
            foreach (KeyValuePair<Type, Type[]> entry in _creatableItemTypes)
            {
                _session.Options.RegisterCreatableItemTypes(entry.Key, entry.Value);
            }
        }

        /// <summary>当前行投影（折叠、搜索、分类之后的一维行）。</summary>
        public IReadOnlyList<PropertyRow> Rows
        {
            get { return _rows; }
        }

        /// <summary>滚动视口。宿主可以用它调滚轮步长之类的参数。</summary>
        public UiViewport Viewport
        {
            get { return _viewport; }
        }

        /// <summary>搜索框。宿主可以拿它改外观。</summary>
        public TextEditor SearchEditor
        {
            get { return _searchEditor; }
        }

        /// <summary>
        /// 编辑器注册表。默认带上数值编辑器；
        /// 宿主与外部应用可以在这里注册自己的编辑器（按值类型或按描述符指定的编辑器类型）。
        /// </summary>
        public UiEditorRegistry Editors
        {
            get { return _editors; }
        }

        /// <summary>列分割条。</summary>
        public UiColumnSplitter Splitter
        {
            get { return _splitter; }
        }

        /// <summary>当前物化出来的行控件数。虚拟化的验收口径就是它。</summary>
        public int MaterializedRowCount
        {
            get { return _materializedOrder.Count; }
        }

        /// <summary>当前虚拟化窗口。</summary>
        public VirtualWindow Window
        {
            get { return _window; }
        }

        /// <summary>当前选中行在投影里的下标。-1 表示没有选中。</summary>
        public int ActiveRowIndex
        {
            get { return _activeRowIndex; }
            set { SetActiveRow(value); }
        }

        /// <summary>当前悬停行在投影里的下标。-1 表示没有悬停。仅供悬停高亮使用。</summary>
        internal int HoverRowIndex
        {
            get { return _hoverRowIndex; }
            set { _hoverRowIndex = value < 0 ? -1 : value; }
        }

        /// <summary>列分隔条是否被指针悬停（宿主在指针移动时更新，供其绘制分级）。</summary>
        internal bool IsSplitterHovered
        {
            get { return _splitter.IsHovered; }
            set { _splitter.IsHovered = value; }
        }

        /// <summary>当前选中行。</summary>
        public PropertyRow? ActiveRow
        {
            get
            {
                if (_activeRowIndex < 0 || _activeRowIndex >= _rows.Count) return null;
                return _rows[_activeRowIndex];
            }
        }

        /// <summary>当前是否处于编辑态。</summary>
        public bool IsEditing
        {
            get { return _editingRow != null; }
        }

        /// <summary>最近一次写回失败的说明。没有失败时为 null。</summary>
        public string? StatusText
        {
            get { return _statusText; }
        }

        /// <summary>当前是否有错误。</summary>
        public bool HasError
        {
            get { return _statusText != null; }
        }

        /// <summary>当前选中行的描述文本。</summary>
        public string DescriptionText
        {
            get
            {
                PropertyRow? row = ActiveRow;
                if (row == null) return string.Empty;
                return row.Node.Descriptor?.Description ?? string.Empty;
            }
        }

        /// <summary>搜索文本。改它等于改 <c>session.Rows.Options.SearchText</c>。</summary>
        public string SearchText
        {
            get { return _session.Rows.Options.SearchText ?? string.Empty; }
            set { SetSearchText(value ?? string.Empty); }
        }

        /// <summary>是否按分类分组。</summary>
        public bool GroupByCategory
        {
            get { return _options.GroupByCategory; }
            set
            {
                if (_options.GroupByCategory == value) return;
                _options.GroupByCategory = value;
                _session.Rows.Options.Mode = value ? RowFlattenMode.Category : RowFlattenMode.Flat;
                _session.Rows.Invalidate();
                ReProject();
            }
        }

        /// <summary>滚动偏移。</summary>
        public float ScrollOffset
        {
            get { return _viewport.ScrollOffset; }
            set { ScrollTo(value); }
        }

        // ---------- 公开操作 ----------

        /// <summary>
        /// 切换根对象：用新根重建属性模型会话，并重置展开与选中状态。
        /// 同一个网格可以在不重建宿主控件的前提下查看不同的对象（例如切换示例）。
        /// </summary>
        /// <param name="root">新根对象。</param>
        public void SetRoot(object root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (_editingRow != null)
            {
                CommitPendingEdit();
                _editingRow = null;
            }

            // 换根＝全新状态：旧模型的冲突提示与「最后写入」记录都不能残留到新模型上。
            ClearError();
            _editingRowExternallyChanged = false;
            _lastWrittenPath = null;
            _lastWrittenValue = null;

            _session.Tree.PathChanged -= OnTreePathChanged;
            _session = new PropertyModelSession(root);
            ReplayCreatableItemTypes();
            _session.Tree.PathChanged += OnTreePathChanged;
            _activeRowIndex = -1;
            ReProject();
        }

        /// <summary>重算行投影并重建物化窗口。</summary>
        public void Refresh()
        {
            _session.Rows.Invalidate();
            ReProject();
        }

        /// <summary>
        /// 排空后台通知，然后重算一次行投影。
        /// 通知合并的收口点：后台线程只投递，渲染线程在这里统一处理。
        /// </summary>
        /// <returns>本次排空的通知条数。</returns>
        public int DrainNotifications()
        {
            int count = _session.Tree.DrainNotifications();
            if (_pendingReprojection)
            {
                _pendingReprojection = false;
                ReProject();
            }

            return count;
        }

        /// <summary>执行一条网格命令。</summary>
        /// <param name="command">命令。</param>
        /// <returns>命令是否真的执行了。</returns>
        public bool ExecuteCommand(PropertyGridCommand command)
        {
            switch (command)
            {
                case PropertyGridCommand.Undo:
                    return Undo();
                case PropertyGridCommand.Redo:
                    return Redo();
                case PropertyGridCommand.FocusSearch:
                    CommitPendingEdit();
                    CloseKeyEditing();
                    _searchPaneActive = true;
                    return _options.ShowSearchBox;
                case PropertyGridCommand.ClearSearch:
                    SetSearchText(string.Empty);
                    _searchPaneActive = false;
                    return true;
                case PropertyGridCommand.AddItem:
                    return AddItem();
                case PropertyGridCommand.RemoveItem:
                    return RemoveItem();
                case PropertyGridCommand.MoveItemUp:
                    return MoveItemUp();
                case PropertyGridCommand.MoveItemDown:
                    return MoveItemDown();
                default:
                    return false;
            }
        }

        /// <summary>撤销一步。</summary>
        public bool Undo()
        {
            bool result = _session.Undo();
            if (result)
            {
                ReProject();
                RefreshRowValues(false);
            }

            return result;
        }

        /// <summary>重做一步。</summary>
        public bool Redo()
        {
            bool result = _session.Redo();
            if (result)
            {
                ReProject();
                RefreshRowValues(false);
            }

            return result;
        }

        /// <summary>设置某个路径的展开状态并重算投影。</summary>
        /// <param name="path">路径。</param>
        /// <param name="expanded">是否展开。</param>
        public void SetExpanded(PropertyPath path, bool expanded)
        {
            if (path == null) return;
            _session.Tree.SetExpanded(path, expanded);
            _session.Rows.Invalidate();
            ReProject();
        }

        /// <summary>切换某个路径的展开状态。</summary>
        /// <param name="path">路径。</param>
        public void ToggleExpanded(PropertyPath path)
        {
            if (path == null) return;
            SetExpanded(path, !_session.Tree.IsExpanded(path));
        }

        /// <summary>
        /// 揭示指定路径：逐级展开祖先（<see cref="PropertyNodeTree.ExpandTo"/>），重算投影，
        /// 把该行设为当前行并滚进视口。外部定位器、错误跳转、搜索命中落点都走这一条，
        /// 不必各自拼"展开几个祖先 + 滚多少行"。路径在树里不存在时返回 false，界面原样不动。
        /// </summary>
        public bool Reveal(PropertyPath path)
        {
            if (path == null || path.IsRoot) return false;
            // 惰性树：折叠着的对象子节点还没造出来，Find 找不到不代表路径不存在。
            // MaterializePath 沿路补造（不改展开状态），补不出来才是真的不存在。
            if (_session.Tree.MaterializePath(path) == null) return false;

            _session.Tree.ExpandTo(path);
            _session.Rows.Invalidate();
            ReProject();

            int found = -1;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!_rows[i].IsGroupHeader && _rows[i].Path.Equals(path))
                {
                    found = i;
                    break;
                }
            }

            if (found < 0) return false;
            SetActiveRow(found);
            return true;
        }

        /// <summary>滚到指定偏移。</summary>
        /// <param name="offset">滚动偏移（逻辑单位）。</param>
        public void ScrollTo(float offset)
        {
            _viewport.ScrollOffset = offset;
            UpdateVirtualWindow(false);
        }

        /// <summary>取某条路径上的值格编辑器。没有物化出来时返回 null。</summary>
        /// <param name="path">路径。</param>
        public UiWidget? GetEditor(PropertyPath path)
        {
            if (path == null) return null;
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget widget = _materializedOrder[i];
                if (widget.Row.IsGroupHeader) continue;
                if (widget.Row.Path.Equals(path)) return widget.Editor;
            }

            return null;
        }

        /// <summary>取某一行上的值格编辑器。</summary>
        /// <param name="rowIndex">投影里的行下标。</param>
        public UiWidget? GetEditor(int rowIndex)
        {
            PropertyGridRowWidget? widget = RowWidgetAt(rowIndex);
            return widget == null ? null : widget.Editor;
        }

        /// <summary>取某一行的行控件。没物化出来时返回 null。</summary>
        /// <param name="rowIndex">投影里的行下标。</param>
        public PropertyGridRowWidget? RowWidgetAt(int rowIndex)
        {
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget widget = _materializedOrder[i];
                if (widget.RowIndex == rowIndex) return widget;
            }

            return null;
        }

        // ---------- 焦点 ----------

        /// <summary>是否参与 Tab 序。</summary>
        public bool CanFocus
        {
            get { return true; }
        }

        /// <summary>获得焦点。</summary>
        public void FocusIn()
        {
        }

        /// <summary>失去焦点。未提交的编辑在这里结掉——改完直接点走不能丢值。</summary>
        public void FocusOut()
        {
            // 正在挑元素类型时失去焦点：先收弹层（Close 会走 OnPopupDismissed 清掉挑型态），
            // 不收的话重量层宿主上那块 OS 弹出窗口会悬在失焦的控件旁边。
            if (_pendingAddItemPath != null)
            {
                ResolvePopupService()?.Close();
            }

            // 正在挑键名时失去焦点：先按"失焦即提交"把键写进去；写不进去（空键名 / 重复 / 类型错）
            // 就取消，别让 _pendingAddKeyPath / _keyEditor 悬在半路，下一次按键找不到落点。
            if (_pendingAddKeyPath != null)
            {
                CommitAddKey();
                if (_pendingAddKeyPath != null) CancelAddKey();
                return;
            }

            CommitPendingEdit();
        }

        // ---------- 剪贴板 ----------

        /// <summary>
        /// 剪贴板出口。为 null 时向宿主要——七条宿主腿的 <c>UiHostBase</c> 都实现
        /// <see cref="IUiClipboard"/>。测试与没有剪贴板权限的环境可以直接注入一份假件。
        /// </summary>
        public IUiClipboard? Clipboard { get; set; }

        private IUiClipboard? ResolveClipboard()
        {
            if (Clipboard != null) return Clipboard;
            UiRoot? root = Context.Root;
            return root == null ? null : root.Host as IUiClipboard;
        }

        /// <summary>
        /// 原生路径选择器出口。为 null 时向宿主要（实现了
        /// <see cref="IUiPathPickerService"/> 的腿才拿得到）。
        /// 没有选择器的腿上，路径编辑器不会画浏览按钮——不画假按钮是硬纪律。
        /// 测试与无 GUI 环境可以直接注入一份假件。
        /// </summary>
        private IUiPathPickerService? _pathPicker;

        /// <summary>
        /// 原生路径选择器出口。为 null 时向宿主要（实现了
        /// <see cref="IUiPathPickerService"/> 的腿才拿得到）。
        /// 没有选择器的腿上，路径编辑器不会画浏览按钮——不画假按钮是硬纪律。
        /// 测试与无 GUI 环境可以直接注入一份假件。
        ///
        /// 这里**不做**"改值就遍历已物化行同步"：编辑器拿到的是
        /// <see cref="ResolvePathPicker"/> 这个委托，按钮判定时才解析，
        /// 所以运行时换选择器对已经造好的格子同样生效，也不用在渲染路径上多一遍遍历。
        /// </summary>
        public IUiPathPickerService? PathPicker
        {
            get { return _pathPicker; }
            set { _pathPicker = value; }
        }

        private IUiPathPickerService? ResolvePathPicker()
        {
            if (_pathPicker != null) return _pathPicker;
            UiRoot? root = Context.Root;
            return root == null ? null : root.Host as IUiPathPickerService;
        }

        /// <summary>
        /// 异步路径选择器出口（Avalonia / WinUI / Uno / MAUI 那四条只能异步完成的腿）。
        /// 与 <see cref="PathPicker"/> 同一套纪律：没有服务就不画按钮，测试可直接注入假件。
        /// </summary>
        public IUiAsyncPathPickerService? AsyncPathPicker { get; set; }

        private IUiAsyncPathPickerService? ResolveAsyncPathPicker()
        {
            if (AsyncPathPicker != null) return AsyncPathPicker;
            UiRoot? root = Context.Root;
            return root == null ? null : root.Host as IUiAsyncPathPickerService;
        }

        /// <summary>当前活动格的可复制文本。没有选中时返回空串。</summary>
        /// <returns>显示文本。</returns>
        public string ActiveValueText()
        {
            PropertyGridRowWidget? widget = ActiveRowWidget;
            return widget == null ? string.Empty : CurrentValueText(widget);
        }

        /// <summary>
        /// 复制当前活动格的值。没有选中行、分组标题、或拿不到剪贴板时都不产生文本
        /// ——这是 U7 的第一条负对照（"无选中时复制不产生文本"）。
        /// </summary>
        /// <returns>是否真的写了一块文本。</returns>
        public bool CopySelection()
        {
            PropertyGridRowWidget? widget = ActiveRowWidget;
            if (widget == null || widget.Row.IsGroupHeader) return false;
            IUiClipboard? clipboard = ResolveClipboard();
            if (clipboard == null) return false;

            string text = CurrentValueText(widget);
            if (text.Length == 0) return false;
            clipboard.SetClipboardText(text);
            return true;
        }

        /// <summary>
        /// 剪切：先复制，再把该属性复位成目标类型的默认值（string 是空串、数值是 0、
        /// 布尔是 false、几何类型是 "0, 0"）。属性网格里没有"删除一个属性"这回事，
        /// 所以"取走"只能落成一次明确的写入；没有可用默认值的类型（如 Uri）不支持剪切。
        /// </summary>
        /// <returns>是否复制并成功复位。</returns>
        public bool CutSelection()
        {
            if (!CopySelection()) return false;
            PropertyGridRowWidget? widget = ActiveRowWidget;
            if (widget == null) return false;
            Type? type = widget.ValueType;
            if (type == null) return false;

            object? defaultValue;
            try
            {
                Type raw = Nullable.GetUnderlyingType(type) ?? type;
                defaultValue = raw.IsValueType ? Activator.CreateInstance(raw) : null;
            }
            catch (Exception)
            {
                return false;
            }

            string reset = defaultValue == null ? string.Empty : PropertyValueConverter.Format(defaultValue);
            PropertyPath path = widget.Row.Path;
            OnEditorValueChanged(path, reset);
            if (HasError) return false;
            RefreshRowValue(path, true);
            return true;
        }

        /// <summary>
        /// 粘贴。正在编辑的格把文本喂给编辑器（不即时提交，与逐字输入同口径）；
        /// 没有编辑的格直接走 <see cref="OnEditorValueChanged"/> 的同一套转换与错误显示——
        /// 旧路径把剪贴板文本塞进 ImeText，非编辑态会被网格丢掉，表现为"Ctrl+V 没反应"。
        /// </summary>
        /// <returns>是否真的处理了一段文本。</returns>
        public bool PasteFromClipboard()
        {
            PropertyGridRowWidget? widget = ActiveRowWidget;
            if (widget == null || widget.Row.IsGroupHeader) return false;
            IUiClipboard? clipboard = ResolveClipboard();
            if (clipboard == null) return false;

            string text = clipboard.GetClipboardText() ?? string.Empty;
            if (text.Length == 0) return false;

            var inline = widget.Editor as IUiInlineEditor;
            if (inline != null && inline.IsEditing) return inline.OnTextInput(text);

            PropertyPath path = widget.Row.Path;
            OnEditorValueChanged(path, text);
            if (HasError) return false;

            // 这次写回没经过编辑器的缓冲区，格子还停在旧文本（多值格更明显：
            // 两根都写完了还显示 "<多值>"）。显式把这一格拉回模型真值。
            RefreshRowValue(path, true);
            return true;
        }

        private string CurrentValueText(PropertyGridRowWidget widget)
        {
            UiWidget? editor = widget.Editor;
            if (editor == null) return string.Empty;

            var channel = editor as IUiValueChannel;
            if (channel != null) return channel.DisplayText ?? string.Empty;

            var dropdown = editor as DropdownEditor;
            if (dropdown != null) return dropdown.Value ?? string.Empty;

            var check = editor as CheckBoxEditor;
            if (check != null) return PropertyValueConverter.Format(check.Value);

            return EditorText(widget.Row, ReadValue(widget.Row));
        }

        // ---------- 集合结构编辑 ----------

        /// <summary>
        /// 一行在结构上的身份。<see cref="Actions"/> 是"这一行能点哪些结构操作"，
        /// 后面几个字段是执行时要用的定位信息。
        /// </summary>
        private struct RowTarget
        {
            public PropertyGridRowAction Actions;
            public PropertyPath? Path;
            public PropertyPath? Container;
            public object? Key;
            public int Index;
            public bool IsEntry;
            public bool IsConstruction;
        }

        /// <summary>当前活动行能否新增（集合末尾追加一项，或就地构造 null 子对象）。</summary>
        public bool CanAddItem() => ActiveActionShown(PropertyGridRowAction.Add);

        /// <summary>当前活动行能否新增键值对（字典容器行才有）。</summary>
        public bool CanAddKey() => ActiveActionShown(PropertyGridRowAction.AddKey);

        /// <summary>在字典容器行上打开"键名输入"态：值格换成一个文本编辑器，回车提交、Esc 取消。</summary>
        /// <returns>是否真的打开了输入态（活动行不是字典容器则返回 false）。</returns>
        public bool BeginAddKey() => RunActiveAction(PropertyGridRowAction.AddKey);

        /// <summary>当前活动行能否删除这一项。</summary>
        public bool CanRemoveItem() => ActiveActionShown(PropertyGridRowAction.Remove);

        /// <summary>当前活动行能否上移这一项。</summary>
        public bool CanMoveItemUp() => ActiveActionShown(PropertyGridRowAction.MoveUp);

        /// <summary>当前活动行能否下移这一项。</summary>
        public bool CanMoveItemDown() => ActiveActionShown(PropertyGridRowAction.MoveDown);

        /// <summary>
        /// 在当前活动行上新增：集合行＝在末尾追加一个空白元素；null 子对象行＝就地构造实例。
        /// 空白元素的取值口径由模型层决定（字符串空串、数值零值、引用类型走无参构造函数），
        /// 造不出空白元素时不写模型，只把原因报到状态面板。
        /// </summary>
        /// <returns>是否真的改到了模型。</returns>
        public bool AddItem() => RunActiveAction(PropertyGridRowAction.Add);

        /// <summary>删除当前活动这一项（集合按下标删、字典按键删）。可撤销。</summary>
        /// <returns>是否真的改到了模型。</returns>
        public bool RemoveItem() => RunActiveAction(PropertyGridRowAction.Remove);

        /// <summary>把当前活动这一项往上移一格。可撤销。</summary>
        /// <returns>是否真的换到了顺序。</returns>
        public bool MoveItemUp() => RunActiveAction(PropertyGridRowAction.MoveUp);

        /// <summary>把当前活动这一项往下移一格。可撤销。</summary>
        /// <returns>是否真的换到了顺序。</returns>
        public bool MoveItemDown() => RunActiveAction(PropertyGridRowAction.MoveDown);

        private bool ActiveActionShown(PropertyGridRowAction action)
        {
            PropertyRow? row = ActiveRow;
            if (row == null) return false;
            return (ResolveTarget(row).Actions & action) != 0;
        }

        /// <summary>
        /// 这一行的结构身份。判据全部来自模型层的真实能力（能不能删、能不能重排、
        /// 造不造得出空白元素），不看"看起来像不像集合"：
        /// 队列、哈希集这类只能枚举的集合一个操作都不给，只读集合也不给。
        /// </summary>
        private RowTarget ResolveTarget(PropertyRow row)
        {
            var target = new RowTarget
            {
                Actions = PropertyGridRowAction.None,
                Path = row.Path,
                Index = -1,
            };

            if (row.IsGroupHeader || row.IsCycle || row.Path.IsRoot)
            {
                return target;
            }

            IStructureMutator structure = _session.Structure;
            PathSegment last = row.Path.LastSegment;

            if (last.Kind == PathSegmentKind.Index)
            {
                target.Index = last.Index;
                PropertyNode? containerNode = row.Node.Parent;
                if (containerNode == null)
                {
                    return target;
                }

                PropertyPath list = containerNode.Path;
                target.Container = list;
                if (IsStructureLocked(containerNode) || !structure.CanRemove(list))
                {
                    return target;
                }

                target.Actions |= PropertyGridRowAction.Remove;
                if (structure.CanReorder(list) && last.Index > 0)
                {
                    target.Actions |= PropertyGridRowAction.MoveUp;
                }

                int count;
                if (structure.CanReorder(list) && _session.TryGetItemCount(list, out count) && last.Index + 1 < count)
                {
                    target.Actions |= PropertyGridRowAction.MoveDown;
                }

                return target;
            }

            if (last.Kind == PathSegmentKind.Key)
            {
                PropertyNode? dictNode = row.Node.Parent;
                if (dictNode == null)
                {
                    return target;
                }

                PropertyPath dictionary = dictNode.Path;
                target.Container = dictionary;
                target.Key = last.Key;
                target.IsEntry = true;
                if (IsStructureLocked(dictNode) || !structure.CanRemove(dictionary))
                {
                    return target;
                }

                // 字典没有序数位置，键才是它的身份：能删、不能移，新增要键名（v1 未做，见交接文档 5.3）。
                target.Actions |= PropertyGridRowAction.Remove;
                return target;
            }

            if (IsStructureLocked(row.Node))
            {
                return target;
            }

            Type? valueType = ResolveValueType(row);

            bool isDictionary = valueType != null && DescriptorTypeRules.IsDictionary(valueType);

            // 字典容器行给"新增键"按钮：点下去进键名输入态，键是字典的身份，
            // 没有键名就不能像集合那样直接追加空白元素。
            if (isDictionary && structure.CanInsert(row.Path))
            {
                target.Actions |= PropertyGridRowAction.AddKey;
                target.Container = row.Path;
                return target;
            }

            // 普通集合：可写且造得出空白元素才给"末尾追加"的＋。
            bool isCollection = valueType != null
                                && DescriptorTypeRules.IsCollection(valueType)
                                && !isDictionary;
            if (isCollection && structure.CanInsert(row.Path) && _session.CanCreateItemValue(row.Path))
            {
                target.Actions |= PropertyGridRowAction.Add;
                target.Container = row.Path;
                return target;
            }

            if (row.Value == null && structure.CanConstruct(row.Path))
            {
                target.Actions |= PropertyGridRowAction.Add;
                target.IsConstruction = true;
            }

            return target;
        }

        private bool RunActiveAction(PropertyGridRowAction action)
        {
            PropertyRow? row = ActiveRow;
            if (row == null) return false;
            return RunAction(row, action);
        }

        private bool RunAction(PropertyRow row, PropertyGridRowAction action)
        {
            RowTarget target = ResolveTarget(row);
            if ((target.Actions & action) == 0) return false;

            // 新增键不是"直接改模型"，而是先打开键名输入态：这一支只认领状态、不写模型，
            // 所以不走下面的 changed / AfterStructureChange 那条提交收尾。
            if (action == PropertyGridRowAction.AddKey)
            {
                BeginAddKey(row);
                return true;
            }

            bool changed;
            switch (action)
            {
                case PropertyGridRowAction.Add:
                    if (target.IsConstruction)
                    {
                        changed = _session.CreateInstance(target.Path ?? row.Path) != null;
                    }
                    else
                    {
                        // 多候选：这一支只认领状态（开类型选择弹层），不写模型——
                        // 同 AddKey，不走下面的 changed / AfterStructureChange 提交收尾。
                        IReadOnlyList<Type> candidates = _session.GetCreatableItemTypes(target.Container!);
                        if (candidates.Count > 1)
                        {
                            BeginAddItem(row, target);
                            return true;
                        }

                        changed = AppendItem(target.Container!, candidates);
                    }

                    break;
                case PropertyGridRowAction.Remove:
                    changed = target.IsEntry
                        ? _session.RemoveKey(target.Container!, target.Key!)
                        : _session.RemoveAt(target.Container!, target.Index);
                    break;
                case PropertyGridRowAction.MoveUp:
                    changed = _session.Move(target.Container!, target.Index, target.Index - 1);
                    break;
                case PropertyGridRowAction.MoveDown:
                    changed = _session.Move(target.Container!, target.Index, target.Index + 1);
                    break;
                default:
                    return false;
            }

            if (!changed)
            {
                SetError(_session.LastError != null
                    ? _session.LastError.Message
                    : "结构操作失败：" + row.Path);
                return false;
            }

            AfterStructureChange(row, target, action);
            return true;
        }

        /// <summary>在集合末尾追加一个空白元素。候选是执行端与判定端同一份（<see cref="PropertyModelSession.InsertItemOfType"/> 内部还会复检）。</summary>
        private bool AppendItem(PropertyPath list, IReadOnlyList<Type> candidates)
        {
            if (candidates.Count == 0) return false;

            int count;
            if (!_session.TryGetItemCount(list, out count))
            {
                return false;
            }

            return _session.InsertItemOfType(list, count, candidates[0]);
        }

        // ---------- 字典新增键 ----------

        /// <summary>
        /// 在字典容器行上打开"键名输入"态：把这一行的值格临时换成一个文本编辑器，
        /// 预置为编辑态（画输入框与光标），回车提交、Esc 取消。
        /// </summary>
        private void BeginAddKey(PropertyRow row)
        {
            // 进输入态之前先结掉任何正在进行的文本编辑：键名编辑器要替换这一行的编辑器，
            // 不结掉的话原来那格的"正在编辑"会悬在半路（IsEditing 还为真，网格却不再跟踪它）。
            CommitPendingEdit();
            CloseSearchEditing();

            PropertyGridRowWidget? widget = RowWidgetAt(IndexOfPath(row.Path));
            if (widget == null) return;

            var keyEditor = new TextEditor(string.Empty, string.Empty);
            keyEditor.Focusable = false;
            keyEditor.IsReadOnly = false;
            keyEditor.IsEnabled = true;
            keyEditor.Engine = Engine;
            _keyEditor = keyEditor;
            _pendingAddKeyPath = row.Path;
            widget.Editor = keyEditor;
            widget.Arrange(widget.Bounds);
            keyEditor.BeginEdit();

            // 钉住字典行：正在挑键名时它必须活着（滚出窗口也不销毁），
            // 否则下面的 _keyEditor 会被释放、_pendingAddKeyPath 变成悬空，下一次按键找不到落点。
            // 同时让 _editingRow 这支已有的"正在编辑"收尾与路由把它当成正在编辑的格。
            _editingRow = widget;

            Context.Root?.Frames.RequestFrame();
        }

        /// <summary>
        /// 提交键名输入：校验（非空 / 类型 / 不重键）→ 模型层新增键值对 → 退出输入态、
        /// 复原值格编辑器、展开字典并选中新增的那一格。任一校验不过则停在输入态并报错。
        /// </summary>
        private void CommitAddKey()
        {
            PropertyPath? dictionary = _pendingAddKeyPath;
            TextEditor? editor = _keyEditor;
            if (dictionary == null || editor == null)
            {
                CancelAddKey();
                return;
            }

            string raw = editor.Text.Trim();
            if (raw.Length == 0)
            {
                SetError("键名不能为空。");
                return;
            }

            Type? keyType = _session.GetDictionaryKeyType(dictionary);
            if (!PropertyValueConverter.TryConvert(raw, keyType, out object? keyObj) || keyObj == null)
            {
                SetError("键 “" + raw + "” 不是合法的 " + (keyType?.Name ?? "键") + " 类型。");
                return;
            }

            if (_session.ContainsKey(dictionary, keyObj))
            {
                SetError("键 “" + raw + "” 已存在。");
                return;
            }

            if (!_session.AddKey(dictionary, keyObj))
            {
                SetError(_session.LastError?.Message ?? "新增键失败。");
                return;
            }

            PropertyGridRowWidget? widget = RowWidgetAt(IndexOfPath(dictionary));
            _pendingAddKeyPath = null;
            _keyEditor = null;
            _editingRow = null;
            SetExpanded(dictionary, true);
            if (widget != null) RecreateEditor(widget);
            int entryIndex = IndexOfPath(dictionary.AppendKey(keyObj));
            if (entryIndex >= 0) SetActiveRow(entryIndex);
            Context.Root?.Frames.RequestFrame();
        }

        /// <summary>取消键名输入：退出输入态、复原值格编辑器、清掉报错。</summary>
        private void CancelAddKey()
        {
            PropertyPath? dictionary = _pendingAddKeyPath;
            _pendingAddKeyPath = null;
            _keyEditor = null;
            _editingRow = null;
            if (dictionary != null)
            {
                PropertyGridRowWidget? widget = RowWidgetAt(IndexOfPath(dictionary));
                if (widget != null) RecreateEditor(widget);
            }

            ClearError();
            Context.Root?.Frames.RequestFrame();
        }

        /// <summary>把某一行的值格编辑器复原成按类型生成的那个（退出键名输入态时用）。</summary>
        private void RecreateEditor(PropertyGridRowWidget widget)
        {
            UiWidget? editor = CreateEditor(widget.Row, widget.ValueType);
            ApplyValueAlignment(editor);
            widget.Editor = editor;
        }

        // ---------- 多态项类型选择 ----------

        /// <summary>
        /// 在集合容器行上打开"挑元素类型"弹层。元素类型是抽象类/接口时，＋不能替用户猜一个类型：
        /// 弹层按登记的候选列出类型名，选中哪一个就往这个集合追加哪一种。点外面 / Esc / 滚轮
        /// 收层都不写模型。几何与命中同一套换算：内容坐标 − ScrollOffset ＝ 表面坐标。
        /// </summary>
        private void BeginAddItem(PropertyRow row, RowTarget target)
        {
            // 进挑型态之前先结掉正在进行的文本编辑：弹层是模态的，底下不该还挂着半截输入。
            CommitPendingEdit();

            PropertyPath? list = target.Container;
            if (list == null) return;
            if (RowWidgetAt(IndexOfPath(row.Path)) == null) return;

            IReadOnlyList<Type> candidates = _session.GetCreatableItemTypes(list);
            if (candidates.Count < 2) return;

            IPopupService? popups = ResolvePopupService();
            if (popups == null) return;

            SKRect rowBounds = RowWidgetAt(IndexOfPath(row.Path))!.Bounds;
            const float ItemHeight = 20f;
            SKRect content = new SKRect(
                rowBounds.Left, rowBounds.Bottom, rowBounds.Right,
                rowBounds.Bottom + candidates.Count * ItemHeight);
            float offset = ScrollOffset;
            var surface = new SKRect(content.Left, content.Top - offset, content.Right, content.Bottom - offset);

            var picker = new TypePickerPopupContent(
                this, list, candidates, content, surface, ItemHeight, IndexOfPath(row.Path));
            _pendingAddItemPath = list;
            _pendingAddItemRow = row;
            _pendingAddItemTarget = target;
            popups.Show(picker);
        }

        /// <summary>
        /// 选中一个候选类型：在这一行弹层打开那一刻登记的位置上（候选表重新取一遍——
        /// 弹层开着期间集合不许改，见 OnKey 的挑型态守卫）造元素、插到末尾，
        /// 然后走与＋按钮同一条收尾（展开 + 选中新行 + 领一帧）。
        /// </summary>
        private bool PickItemType(int index)
        {
            PropertyPath? list = _pendingAddItemPath;
            if (list == null) return false;

            IReadOnlyList<Type> candidates = _session.GetCreatableItemTypes(list);
            if (index < 0 || index >= candidates.Count) return false;

            int count;
            if (!_session.TryGetItemCount(list, out count))
            {
                return false;
            }

            if (!_session.InsertItemOfType(list, count, candidates[index]))
            {
                SetError(_session.LastError != null
                    ? _session.LastError.Message
                    : "插入失败：" + list);
                return false;
            }

            // 提交即退出挑型态：AfterStructureChange 里的 SetActiveRow 不能再被旧状态牵动。
            _pendingAddItemPath = null;
            PropertyRow row = _pendingAddItemRow!;
            RowTarget target = _pendingAddItemTarget;
            _pendingAddItemRow = null;
            AfterStructureChange(row, target, PropertyGridRowAction.Add);
            return true;
        }

        /// <summary>挑型态被收掉（点外面 / Esc / 滚轮 / 选完收层，四条路都走这儿）。</summary>
        private void OnTypePickerDismissed()
        {
            _pendingAddItemPath = null;
            _pendingAddItemRow = null;
        }

        /// <summary>
        /// 类型选择弹层的内容。轻量层由内核画，重量层由宿主按 Items 自己画；
        /// 选中写回模型这一跳在网格的 <see cref="PickItemType"/>，宿主不必知道模型的存在。
        /// </summary>
        private sealed class TypePickerPopupContent : IPopupContent, IPopupDismissAware
        {
            private readonly PropertyGridWidget _owner;
            private readonly PropertyPath _list;
            private readonly IReadOnlyList<Type> _candidates;
            private readonly SKRect _contentBounds;
            private readonly SKRect _surfaceBounds;
            private readonly float _itemHeight;
            private readonly int _ownerCellIndex;

            internal TypePickerPopupContent(
                PropertyGridWidget owner,
                PropertyPath list,
                IReadOnlyList<Type> candidates,
                SKRect contentBounds,
                SKRect surfaceBounds,
                float itemHeight,
                int ownerCellIndex)
            {
                _owner = owner;
                _list = list;
                _candidates = candidates;
                _contentBounds = contentBounds;
                _surfaceBounds = surfaceBounds;
                _itemHeight = itemHeight;
                _ownerCellIndex = ownerCellIndex;
            }

            /// <summary>弹层被收掉：抹掉网格的挑型态标记，四条关闭路径共用这一条。</summary>
            public void OnPopupDismissed()
            {
                _owner.OnTypePickerDismissed();
            }

            public IReadOnlyList<string> Items
            {
                get
                {
                    var names = new List<string>(_candidates.Count);
                    for (int i = 0; i < _candidates.Count; i++) names.Add(_candidates[i].Name);
                    return names;
                }
            }

            public int SelectedIndex
            {
                get { return -1; }
            }

            public int OwnerCellIndex
            {
                get { return _ownerCellIndex; }
            }

            public object? Payload
            {
                get { return _list; }
            }

            public float ItemHeight
            {
                get { return _itemHeight; }
            }

            public SKRect ContentBounds
            {
                get { return _contentBounds; }
            }

            public SKRect SurfaceBounds
            {
                get { return _surfaceBounds; }
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                SKRect box = _contentBounds;
                float radius = theme.ModernChrome ? theme.CornerRadius : 4f;

                // 与下拉弹层同一套画法：软投影 + 圆角底 + 圆角裁剪，候选名用值列正文的字号。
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
                    IReadOnlyList<string> items = Items;
                    for (int i = 0; i < items.Count; i++)
                    {
                        SKRect row = new SKRect(box.Left, box.Top + i * _itemHeight, box.Right, box.Top + (i + 1) * _itemHeight);
                        engine.Draw(canvas, items[i], row.Left + 6f, row.Top + fontSize + 2f,
                            fontSize, SKTextAlign.Left, paints.Value);
                    }
                    canvas.Restore();
                }
            }

            public bool SelectItem(int index)
            {
                return _owner.PickItemType(index);
            }
        }

        /// <summary>
        /// Ctrl+Enter 的语义：集合行追加一项、字典容器行进键名输入态、null 子对象行就地构造。
        /// 一条快捷键覆盖三种"加"的身份，与结构按钮同一套判据。
        /// </summary>
        private bool AddItemOrKey()
        {
            PropertyRow? row = ActiveRow;
            if (row == null) return false;
            RowTarget target = ResolveTarget(row);
            if ((target.Actions & PropertyGridRowAction.Add) != 0) return AddItem();
            if ((target.Actions & PropertyGridRowAction.AddKey) != 0) return BeginAddKey();
            return false;
        }

        /// <summary>
        /// 结构变更之后的界面收尾：重新投影、把集合展开好让新增那一项看得见、
        /// 把活动行挪到新增的那一格，最后按内核契约领一帧。
        /// </summary>
        private void AfterStructureChange(PropertyRow row, RowTarget target, PropertyGridRowAction action)
        {
            if (action == PropertyGridRowAction.Add && target.Container != null && !target.IsConstruction)
            {
                // 新增之后要把这一格展开，否则追加的元素藏在收起的集合里，
                // 用户点了"＋"什么也没多看见——那与没做同义。
                SetExpanded(target.Container, true);
            }
            else
            {
                ReProject();
            }

            if (action == PropertyGridRowAction.Add && target.Container != null && !target.IsConstruction)
            {
                int count;
                if (_session.TryGetItemCount(target.Container, out count) && count > 0)
                {
                    int index = IndexOfPath(target.Container.AppendIndex(count - 1));
                    if (index >= 0) SetActiveRow(index);
                }
            }

            Context.Root?.Frames.RequestFrame();
        }

        /// <summary>
        /// 这一格的属性是不是被作者禁止编辑。
        /// "只读"有两种来路：显式禁止编辑（[ReadOnly] 一类），和"只有 getter 但拿到的
        /// 集合对象自己可变"。后者只是换不掉整个属性值，按元素增删照旧允许——
        /// 而 get-only 的 List/ObservableCollection 恰恰是最常见的可编辑集合写法。
        /// 真正做不到的操作由模型层的算子自己说不（数组要换整值，它就要求属性可写）。
        /// </summary>
        private static bool IsStructureLocked(PropertyNode node)
        {
            PropertyDescriptor? descriptor = node.Descriptor;
            return descriptor != null && descriptor.IsReadOnly && descriptor.CanWriteProperty;
        }

        // ---------- 布局 ----------

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return available;
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;

            float left = finalRect.Left;
            float right = finalRect.Right;
            float y = finalRect.Top;

            _searchEditor.IsVisible = _options.ShowSearchBox;
            if (_options.ShowSearchBox)
            {
                // 搜索行右侧留出"值对齐"按钮组（编辑器的编辑器：值列文字靠哪边在这里定）。
                float searchRight = right;
                _alignButtonsRect = SKRect.Empty;
                if (_options.ShowValueAlignButtons && right - left > 140f)
                {
                    float buttonsWidth = AlignButtonsTotalWidth;
                    _alignButtonsRect = new SKRect(right - buttonsWidth, y + 2f, right, y + _options.SearchBoxHeight - 2f);
                    searchRight = _alignButtonsRect.Left - 6f;
                }

                _searchEditor.Arrange(new SKRect(left, y, searchRight, y + _options.SearchBoxHeight));
                y += _options.SearchBoxHeight;
            }

            float descriptionHeight = _options.ShowDescriptionPanel ? _options.DescriptionPanelHeight : 0f;
            float viewportBottom = finalRect.Bottom - descriptionHeight;
            if (viewportBottom < y) viewportBottom = y;

            _viewport.Arrange(new SKRect(left, y, right, viewportBottom));

            _splitter.IsVisible = _options.ShowColumnSplitter;
            if (_options.ShowColumnSplitter)
            {
                float center = left + EffectiveLabelWidth(right - left);
                float half = _splitter.Thickness * 0.5f;
                _splitter.Arrange(new SKRect(center - half, y, center + half, viewportBottom));
            }

            _statusPanel.IsVisible = _options.ShowDescriptionPanel;
            if (_options.ShowDescriptionPanel)
            {
                _statusPanel.Arrange(new SKRect(left, finalRect.Bottom - descriptionHeight, right, finalRect.Bottom));
            }

            // 视口高度此刻才确定，物化窗口按它算。
            UpdateVirtualWindow(false);
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            TextEngine? contextEngine = Context.Engine;
            if (contextEngine != null && !ReferenceEquals(contextEngine, _engine))
            {
                _engine = contextEngine;
            }

            // 文本引擎与弹层服务都跟着根对象走，而根对象是挂上树之后才有的，
            // 所以每帧补发一次（物化行只有几十行，代价可以忽略）。
            PropagateEngine();

            PaintModernChrome(canvas, theme);
            base.Paint(canvas, theme);
            PaintAlignButtons(canvas, theme);
        }

        // ---------- 值对齐（编辑器的编辑器） ----------

        private const float AlignButtonWidth = 22f;
        private const float AlignButtonGap = 4f;
        private static readonly SKPaint _alignPaint = new SKPaint { IsAntialias = true };
        private static readonly SKPaint _chromePaint = new SKPaint { IsAntialias = true };

        private static float AlignButtonsTotalWidth
        {
            get { return AlignButtonWidth * 3f + AlignButtonGap * 2f; }
        }

        /// <summary>
        /// 现代主题的外壳底色：冷灰窗口底 + 顶部工具条带 + 一条极淡分隔线。
        /// 不使用阈值 247 以下的窗口底色，避免给"末行之下空白带零墨"添墨。
        /// </summary>
        private void PaintModernChrome(SKCanvas canvas, UiTheme theme)
        {
            if (!theme.ModernChrome) return;
            SKRect surface = Bounds;
            if (surface.Width <= 0f || surface.Height <= 0f) return;

            _chromePaint.Style = SKPaintStyle.Fill;
            _chromePaint.Color = theme.WindowBgColor;
            canvas.DrawRect(surface, _chromePaint);

            if (!_options.ShowSearchBox) return;
            SKRect band = new SKRect(surface.Left, surface.Top, surface.Right,
                                     surface.Top + _options.SearchBoxHeight);
            _chromePaint.Color = theme.ToolbarBgColor;
            canvas.DrawRect(band, _chromePaint);

            // HandyControl 标志：工具条顶缘一条主题蓝主色带 + 底缘一条主题蓝细线，
            // 让"这是主操作区"一眼可见。3px 顶带在最上方，不碰末行之下空白带的取证面。
            _chromePaint.Color = theme.AccentColor;
            canvas.DrawRect(new SKRect(band.Left, band.Top, band.Right, band.Top + 3f), _chromePaint);

            _chromePaint.Style = SKPaintStyle.Stroke;
            _chromePaint.StrokeWidth = 1f;
            _chromePaint.Color = theme.SectionAccentColor;
            canvas.DrawLine(band.Left, band.Bottom - 0.5f, band.Right, band.Bottom - 0.5f, _chromePaint);
            _chromePaint.Style = SKPaintStyle.Fill;
        }

        /// <summary>
        /// 值列文字对齐的全局覆盖。null = 自动（数值右对齐、文本左对齐，各行编辑器的默认）。
        /// 这里就是"编辑器的属性编辑面板"的第一块：值格文字靠哪边，点搜索行右侧的 左/中/右 即改即生效。
        /// 再点一次当前项回到自动。
        /// </summary>
        public SKTextAlign? ValueTextAlign
        {
            get { return _valueTextAlign; }
            set
            {
                _valueTextAlign = value;
                for (int i = 0; i < _materializedOrder.Count; i++)
                {
                    ApplyValueAlignment(_materializedOrder[i].Editor);
                }

                Context.Root?.Frames.RequestFrame();
            }
        }

        /// <summary>把全局对齐覆盖应用到单个编辑器。null 覆盖时不动编辑器自己的默认。</summary>
        private void ApplyValueAlignment(UiWidget? editor)
        {
            if (_valueTextAlign == null) return;
            if (editor is TextEditor text) text.AlignValue = _valueTextAlign.Value;
        }

        private static SKTextAlign AlignOfButton(int index)
        {
            switch (index)
            {
                case 1: return SKTextAlign.Center;
                case 2: return SKTextAlign.Right;
                default: return SKTextAlign.Left;
            }
        }

        private static string LabelOfButton(int index)
        {
            switch (index)
            {
                case 1: return "中";
                case 2: return "右";
                default: return "左";
            }
        }

        private static int AlignButtonAt(float x)
        {
            if (x < 0f) return -1;
            float step = AlignButtonWidth + AlignButtonGap;
            int index = (int)(x / step);
            if (index < 0 || index > 2) return -1;
            if (x - index * step > AlignButtonWidth) return -1;
            return index;
        }

        private void PaintAlignButtons(SKCanvas canvas, UiTheme theme)
        {
            if (!_options.ShowSearchBox || !_options.ShowValueAlignButtons) return;
            SKRect area = _alignButtonsRect;
            if (area.Width <= 0f || area.Height <= 0f) return;

            TextEngine engine = Engine;
            float fontSize = 11f;
            float baseline = area.Top + (area.Height + fontSize * 0.7f) * 0.5f;

            if (theme.ModernChrome)
            {
                // 一整条分段控件：一个外壳 + 选中胶囊；每个按钮的表面/描边/文字
                // 由设计令牌层按 hover / active / disabled / normal 解析，不再只有"选中/没选中"。
                // 外壳仍用截图门禁取样的那组区域色，顶部 1px 安全带零改动。
                _alignPaint.Style = SKPaintStyle.Fill;
                _alignPaint.Color = theme.ToolbarButtonBgColor;
                canvas.DrawRoundRect(area, theme.CornerRadius, theme.CornerRadius, _alignPaint);

                // 卡片浮起：外壳下沿一条半透明软阴影，只落在工具条带内部。
                _alignPaint.Color = theme.ElevationShadowColor;
                canvas.DrawRect(new SKRect(area.Left + 1f, area.Bottom - 3f,
                                           area.Right - 1f, area.Bottom - 1f), _alignPaint);

                _alignPaint.Style = SKPaintStyle.Stroke;
                _alignPaint.StrokeWidth = 1f;
                _alignPaint.Color = theme.ToolbarBorderColor;
                canvas.DrawRoundRect(area, theme.CornerRadius, theme.CornerRadius, _alignPaint);

                float innerRadius = UiDesignTokens.RadiusOf(theme, true);
                for (int i = 0; i < 3; i++)
                {
                    float x = area.Left + i * (AlignButtonWidth + AlignButtonGap);
                    var rect = new SKRect(x, area.Top, x + AlignButtonWidth, area.Bottom);
                    bool active = _valueTextAlign == AlignOfButton(i);

                    UiComponentState state = !IsEnabled ? UiComponentState.Disabled
                        : active ? UiComponentState.Active
                        : (_hoverAlignButton == i ? UiComponentState.Hover : UiComponentState.Normal);
                    UiStatePalette palette = UiDesignTokens.Resolve(theme, state);

                    // active 保持与截图基线同值的区域色；hover / disabled 用令牌层解析出的表面色。
                    if (active || state == UiComponentState.Hover || state == UiComponentState.Disabled)
                    {
                        _alignPaint.Style = SKPaintStyle.Fill;
                        _alignPaint.Color = active ? theme.ToolbarButtonActiveBgColor : palette.Surface;
                        canvas.DrawRoundRect(new SKRect(rect.Left + 1f, rect.Top + 1f,
                                                        rect.Right - 1f, rect.Bottom - 1f),
                                            innerRadius, innerRadius, _alignPaint);
                    }

                    if (i < 2)
                    {
                        _alignPaint.Style = SKPaintStyle.Stroke;
                        _alignPaint.StrokeWidth = 1f;
                        _alignPaint.Color = theme.ToolbarBorderColor;
                        float divider = rect.Right + AlignButtonGap * 0.5f;
                        canvas.DrawLine(divider, area.Top + 4f, divider, area.Bottom - 4f, _alignPaint);
                    }

                    _alignPaint.Style = SKPaintStyle.Fill;
                    _alignPaint.Color = active ? theme.AccentColor
                        : state == UiComponentState.Disabled ? theme.TextDisabledColor
                        : state == UiComponentState.Hover ? palette.Text
                        : theme.ToolbarButtonTextColor;
                    engine.Draw(canvas, LabelOfButton(i), rect.MidX, baseline, fontSize, SKTextAlign.Center, _alignPaint);
                }

                _alignPaint.Style = SKPaintStyle.Fill;
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                float x = area.Left + i * (AlignButtonWidth + AlignButtonGap);
                var rect = new SKRect(x, area.Top, x + AlignButtonWidth, area.Bottom);
                bool active = _valueTextAlign == AlignOfButton(i);

                _alignPaint.Style = SKPaintStyle.Fill;
                _alignPaint.Color = active ? theme.SelectionColor : theme.PanelColor;
                canvas.DrawRoundRect(rect, 3f, 3f, _alignPaint);

                _alignPaint.Style = SKPaintStyle.Stroke;
                _alignPaint.StrokeWidth = 1f;
                _alignPaint.Color = active ? theme.AccentColor : theme.GridLineColor;
                canvas.DrawRoundRect(rect, 3f, 3f, _alignPaint);

                _alignPaint.Style = SKPaintStyle.Fill;
                _alignPaint.Color = active ? theme.AccentColor : theme.LabelColor;
                engine.Draw(canvas, LabelOfButton(i), rect.MidX, baseline, fontSize, SKTextAlign.Center, _alignPaint);
            }
        }

        /// <summary>
        /// 命中测试：分隔条与搜索框归网格自己处理（它们要驱动拖动与焦点切换），
        /// 其余交给容器默认逻辑（视口 → 行）。
        /// </summary>
        public override UiWidget? HitChild(SKPoint point)
        {
            if (_options.ShowColumnSplitter && _splitter.IsVisible && _splitter.HitTest(point)) return this;
            if (_alignButtonsRect.Contains(point)) return this;
            if (_options.ShowSearchBox && _searchEditor.IsVisible && _searchEditor.Bounds.Contains(point)) return this;
            return base.HitChild(point);
        }

        // ---------- 行 ----------

        internal void ArrangeRows(SKRect area)
        {
            float rowHeight = _options.RowHeight;
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget row = _materializedOrder[i];
                float y = area.Top + row.RowIndex * rowHeight;
                row.Arrange(new SKRect(area.Left, y, area.Right, y + rowHeight));
            }
        }

        internal UiWidget? HitRows(SKPoint point)
        {
            for (int i = _materializedOrder.Count - 1; i >= 0; i--)
            {
                PropertyGridRowWidget row = _materializedOrder[i];
                if (row.Bounds.Contains(point)) return row;
            }

            return null;
        }

        /// <summary>行上的指针按下：结构按钮优先，其次箭头展开/折叠，值格交给编辑器，其余是选中。</summary>
        internal bool HandleRowPointerDown(PropertyGridRowWidget row, PointerPoint point)
        {
            // 点到网格里的任何一行，都先结掉"搜索框 / 键名框"这两套独立编辑态：
            // 它们不归 _editingRow 管，SetActiveRow 的 CommitPendingEdit 只收值格。
            // 不收的表现是值格与搜索框各挂一个插入符（真机"多个文本框同时有焦点"）。
            CloseSearchEditing();
            CloseKeyEditing();

            PropertyGridRowAction action = RowActionHit(row, point);
            if (action != PropertyGridRowAction.None)
            {
                // 按钮点下去先认这一行为活动行：命令语义是"在当前活动行上做"，
                // 不认领的话点别的行的按钮会把操作落到原来那一行上。
                SetActiveRow(row.RowIndex);
                _searchPaneActive = false;
                RunAction(row.Row, action);
                return true;
            }

            if (row.Label.IsExpandable && ArrowHit(row, point))
            {
                ToggleExpanded(row.Row.Path);
                return true;
            }

            SetActiveRow(row.RowIndex);
            _searchPaneActive = false;

            var hosting = row.Editor as IPopupHostingEditor;
            if (hosting != null && hosting.PopupService == null)
            {
                hosting.PopupService = ResolvePopupService();
            }

            IUiPointerHandler? handler = row.Editor as IUiPointerHandler;
            if (handler == null) return true;
            bool handled = handler.OnPointerDown(point);

            // 点进文本格＝那一格开始打字了，_editingRow 必须跟着认领。
            // 不认领的表现是：光标看得见，但键盘正文、输入法组合串、Enter 全都找不到落点
            // ——这三条路都按 _editingRow 找人，只有 F2/BeginEdit 那条会认领。
            IUiInlineEditor? clicked = row.Editor as IUiInlineEditor;
            if (clicked != null && clicked.IsEditing)
            {
                // 新认领一个编辑格＝新的编辑会话，冲突旗标复位；
                // 点回正在编辑的同一行只是重定位插入符，冲突仍在，不能复位。
                if (!ReferenceEquals(_editingRow, row)) _editingRowExternallyChanged = false;
                _editingRow = row;
            }

            return handled;
        }

        /// <summary>
        /// 行上的结构按钮命中。行的按钮矩形在内容坐标里，指针点是表面坐标，
        /// 与展开箭头同一套换算（内容 y = 表面 y + 滚动偏移）。
        /// </summary>
        private PropertyGridRowAction RowActionHit(PropertyGridRowWidget row, PointerPoint point)
        {
            if (row.Actions == PropertyGridRowAction.None) return PropertyGridRowAction.None;
            var contentPoint = new SKPoint(point.X, point.Y + _viewport.ScrollOffset);
            return row.ActionAtContent(contentPoint);
        }

        private bool ArrowHit(PropertyGridRowWidget row, PointerPoint point)
        {
            SKRect arrow = row.Label.ArrowBounds;
            if (!UiRects.HasArea(arrow)) return false;
            float offset = _viewport.ScrollOffset;
            SKRect surface = new SKRect(arrow.Left, arrow.Top - offset, arrow.Right, arrow.Bottom - offset);
            return surface.Contains(new SKPoint(point.X, point.Y));
        }

        // ---------- 投影与物化 ----------

        private void ReProject()
        {
            _rows = _session.Rows.Rows;
            if (_activeRowIndex >= _rows.Count) _activeRowIndex = _rows.Count - 1;
            UpdateVirtualWindow(true);
            UpdateDescription();
        }

        private void UpdateVirtualWindow(bool forceRebuild)
        {
            _viewport.ContentHeight = _rows.Count * _options.RowHeight;

            float max = _viewport.MaxScroll;
            if (_viewport.ScrollOffset > max) _viewport.ScrollOffset = max;

            VirtualWindow window = VirtualScroll.Compute(
                _rows.Count,
                _options.RowHeight,
                _viewport.Bounds.Height,
                _viewport.ScrollOffset,
                _options.OverscanRows);

            bool moved = window.FirstMaterializedRow != _window.FirstMaterializedRow
                         || window.LastMaterializedRow != _window.LastMaterializedRow;
            _window = window;

            if (moved || forceRebuild) RebuildMaterialized();

            ArrangeRowArea();
        }

        private void ArrangeRowArea()
        {
            SKRect viewportBounds = _viewport.Bounds;
            float contentHeight = _rows.Count * _options.RowHeight;
            if (contentHeight < viewportBounds.Height) contentHeight = viewportBounds.Height;
            _rowArea.Arrange(new SKRect(viewportBounds.Left, viewportBounds.Top, viewportBounds.Right,
                viewportBounds.Top + contentHeight));
        }

        private void RebuildMaterialized()
        {
            var keep = new HashSet<RowKey>();
            _materializedOrder.Clear();

            int first = _window.FirstMaterializedRow;
            int last = _window.LastMaterializedRow;
            for (int i = first; i <= last; i++)
            {
                PropertyRow row = _rows[i];
                PropertyGridRowWidget widget = GetOrCreateRow(row, i);
                keep.Add(RowKeyOf(row));
                _materializedOrder.Add(widget);
            }

            // 正在编辑的那一行钉住：滚出窗口也不销毁，编辑器实例必须活到这次编辑结束。
            if (_editingRow != null)
            {
                PropertyPath path = _editingRow.Row.Path;
                int index = IndexOfPath(path);
                if (index >= 0 && !_editingRow.Row.IsGroupHeader)
                {
                    _editingRow.RowIndex = index;
                    _editingRow.Row = _rows[index];
                    UpdateRowContent(_editingRow);
                    keep.Add(RowKeyOf(_editingRow.Row));

                    bool listed = false;
                    for (int i = 0; i < _materializedOrder.Count; i++)
                    {
                        if (ReferenceEquals(_materializedOrder[i], _editingRow))
                        {
                            listed = true;
                            break;
                        }
                    }

                    if (!listed) _materializedOrder.Add(_editingRow);
                }
                else
                {
                    // 这一行在投影里没了（被搜索滤掉或被删了）：编辑作废。
                    RemoveMaterialized(RowKeyOf(_editingRow.Row));
                    _editingRow = null;
                }
            }

            List<RowKey>? stale = null;
            foreach (KeyValuePair<RowKey, PropertyGridRowWidget> pair in _materialized)
            {
                if (keep.Contains(pair.Key)) continue;
                if (stale == null) stale = new List<RowKey>();
                stale.Add(pair.Key);
            }

            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    RemoveMaterialized(stale[i]);
                }
            }

            UpdateActiveFlags();
        }

        private void RemoveMaterialized(RowKey key)
        {
            PropertyGridRowWidget? widget;
            if (!_materialized.TryGetValue(key, out widget)) return;

            // 行被摘出树之前把编辑态退掉：光标闪烁挂在全局动画时钟上，
            // 只 Remove/Dispose 不会 Detach，孤儿的 _editing 会留下常驻动画
            // 与"看不见却还在闪"的插入符。正在编辑的行由 RebuildMaterialized 钉住，
            // 走不到这里；能到这里的一律是失了归属的孤儿，取消即可，不写回。
            var inline = widget!.Editor as IUiInlineEditor;
            if (inline != null && inline.IsEditing) inline.CancelEdit();

            _materialized.Remove(key);
            _rowArea.Remove(widget);
            widget.Release();
        }

        private PropertyGridRowWidget GetOrCreateRow(PropertyRow row, int index)
        {
            RowKey key = RowKeyOf(row);
            PropertyGridRowWidget? widget;
            if (_materialized.TryGetValue(key, out widget))
            {
                widget.Row = row;
                widget.RowIndex = index;
                UpdateRowContent(widget);
                return widget;
            }

            widget = CreateRow(row, index);
            _materialized[key] = widget;
            _rowArea.Add(widget);
            return widget;
        }

        private PropertyGridRowWidget CreateRow(PropertyRow row, int index)
        {
            var widget = new PropertyGridRowWidget(this);
            widget.Row = row;
            widget.RowIndex = index;
            widget.ValueType = ResolveValueType(row);
            widget.Editor = CreateEditor(row, widget.ValueType);
            ApplyValueAlignment(widget.Editor);
            UpdateRowContent(widget);
            return widget;
        }

        private void UpdateRowContent(PropertyGridRowWidget widget)
        {
            PropertyRow row = widget.Row;
            widget.Label.Depth = row.Depth;
            widget.Label.IsGroupHeader = row.IsGroupHeader;
            widget.Label.Text = row.IsGroupHeader ? (row.GroupName ?? string.Empty) : row.DisplayName;
            widget.Label.IsExpandable = row.IsExpandable && !row.IsGroupHeader;
            widget.Label.IsExpanded = row.IsExpanded;
            widget.Label.IndentWidth = _options.IndentWidth;
            widget.Label.ArrowSize = _options.ArrowSize;
            widget.Label.CellPadding = _options.CellPadding;
            widget.LabelColumnWidth = _options.LabelColumnWidth;
            widget.Label.Engine = Engine;

            // 结构操作按钮跟着这一行的身份走。关掉按钮开关只是不画，
            // 键盘与 PropertyGridCommand 那条路照旧可用（见 CanAddItem 等方法）。
            widget.Actions = _options.ShowCollectionActionButtons
                ? ResolveTarget(row).Actions
                : PropertyGridRowAction.None;
        }

        private void UpdateActiveFlags()
        {
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget row = _materializedOrder[i];
                row.IsActive = row.RowIndex == _activeRowIndex;
            }
        }

        private int IndexOfPath(PropertyPath path)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Path.Equals(path)) return i;
            }

            return -1;
        }

        // ---------- 编辑器装配 ----------

        private static Type? ResolveValueType(PropertyRow row)
        {
            PropertyDescriptor? descriptor = row.Node.Descriptor;
            if (descriptor != null) return descriptor.ValueType;
            object? value = row.Value;
            return value == null ? null : value.GetType();
        }

        private UiWidget? CreateEditor(PropertyRow row, Type? valueType)
        {
            if (row.IsGroupHeader) return null;

            PropertyDescriptor? descriptor = row.Node.Descriptor;
            bool readOnly = descriptor != null && descriptor.IsReadOnly;
            object? value = ReadValue(row);
            PropertyPath path = row.Path;

            // 注册表优先：描述符指定的编辑器类型、按值类型登记的编辑器都在这里生效。
            // 命中不了就退回下面那些按类型分支的老路——注册表是增强，不是接管。
            UiWidget? registered = CreateRegisteredEditor(row, descriptor, value, readOnly, path);
            if (registered != null) return registered;

            if (valueType != null && valueType.IsEnum)
            {
                // flags 走复选编辑器。
                //
                // 为什么不能沿用普通下拉：下拉的语义是**整值替换**（选中即替换），
                // 用在 flags 上等于"勾一个位把别的位全抹掉"——那正是 5.1 表里
                // 标着"❌ 行为错误"的那一条。
                if (PropertyValueConverter.IsFlagsEnum(valueType))
                {
                    var flags = new FlagsEnumEditor(valueType);
                    flags.Focusable = false;
                    flags.IsEnabled = !readOnly;
                    flags.PopupService = ResolvePopupService();
                    flags.ValueChanged += v => OnEditorValueChanged(path, v);

                    // 立刻把模型里的位值摆上去：组合值的显示是拆出来的名字串，
                    // 不走这一步第一帧显示的是空串。
                    var channel = flags as IUiValueChannel;
                    if (channel != null) channel.ShowValue(value, PropertyValueConverter.Format(value));
                    return flags;
                }

                string[] names = Enum.GetNames(valueType);
                var dropdown = new DropdownEditor(names);
                dropdown.Focusable = false;
                dropdown.IsEnabled = !readOnly;
                dropdown.PopupService = ResolvePopupService();
                dropdown.Value = EnumName(valueType, value);
                dropdown.ValueChanged += v => OnEditorValueChanged(path, v);
                return dropdown;
            }

            IReadOnlyList<string>? candidates = GetCandidates(path);
            if (candidates != null && candidates.Count > 0)
            {
                var dropdown = new DropdownEditor(candidates);
                dropdown.Focusable = false;
                dropdown.IsEnabled = !readOnly;
                dropdown.PopupService = ResolvePopupService();
                dropdown.Value = PropertyValueConverter.Format(value);
                dropdown.ValueChanged += v => OnEditorValueChanged(path, v);
                return dropdown;
            }

            if (valueType == typeof(bool) || valueType == typeof(bool?))
            {
                var check = new CheckBoxEditor(value as bool?, valueType == typeof(bool?));
                check.Focusable = false;
                check.IsEnabled = !readOnly;
                check.ValueChanged += v => OnEditorValueChanged(path, v);
                return check;
            }

            // 复杂对象（子节点、集合）不是一个可写的标量：给一个只读格，
            // 写进去的字符串模型也接不住。与其让人敲出半截字符串再报错，
            // 不如明确显示它的类型，让用户去展开它。
            if (!IsSimpleValueType(valueType))
            {
                var complex = new TextEditor(string.Empty, DescribeComplexValue(value, valueType));
                complex.Focusable = false;
                complex.IsReadOnly = true;
                complex.Engine = Engine;
                return complex;
            }

            var text = new TextEditor(string.Empty, PropertyValueConverter.Format(value));
            text.Focusable = false;
            text.IsReadOnly = readOnly;
            text.Engine = Engine;
            text.ValueChanged += v => OnEditorValueChanged(path, v);
            return text;
        }

        /// <summary>
        /// 问注册表要一个编辑器。命中不了返回 null，调用方退回自己的分支。
        ///
        /// 上下文里给的是**已经格式化好的显示文本**：注册表里的工厂不必各自
        /// 再实现一遍"复杂值显示类型名、标量显示格式化值"这套口径。
        /// </summary>
        private UiWidget? CreateRegisteredEditor(
            PropertyRow row,
            PropertyDescriptor? descriptor,
            object? value,
            bool readOnly,
            PropertyPath path)
        {
            var context = new UiEditorContext(
                descriptor,
                value,
                EditorText(row, value),
                readOnly,
                path,
                text => OnEditorValueChanged(path, text),
                ResolvePopupService(),
                Engine,
                message => SetError(message),
                ResolvePathPicker,
                ResolveAsyncPathPicker,
                ResolvePopupService);

            UiWidget? editor = _editors.Create(context);
            if (editor == null) return null;

            // 把结构化的值交给编辑器自己格式化。构造时给的文本是模型层的通用格式
            // （日期是 "03/01/2024 00:00:00"、GUID 是小写），
            // 编辑器各有各的显示口径，这一手让编辑器从头就摆成它该有的样子。
            var channel = editor as IUiValueChannel;
            if (channel != null) channel.ShowValue(context.Value, context.DisplayText);

            return editor;
        }

        /// <summary>
        /// 该类型是不是一个能直接写回的标量。
        /// 对象、集合这些复杂类型写不回去，只能显示。
        /// </summary>
        private static bool IsSimpleValueType(Type? type)
        {
            if (type == null) return true;
            Type? underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null) return IsSimpleValueType(underlying);
            if (type.IsEnum) return true;
            if (type == typeof(string)) return true;
            if (type == typeof(decimal) || type == typeof(DateTime) || type == typeof(DateTimeOffset)
                || type == typeof(TimeSpan) || type == typeof(Guid) || type == typeof(Uri))
            {
                return true;
            }

            // 颜色与几何值是标量：能写回去，只是要专门的编辑器。
            if (type == typeof(Color) || type == typeof(SKColor)
                || type == typeof(Point) || type == typeof(Size) || type == typeof(Rectangle)
                || type == typeof(PointF) || type == typeof(OODD.PropertyModel.IntRange)
                || type == typeof(OODD.PropertyModel.Vector2D)
                || type == typeof(OODD.PropertyModel.FontSpec))
            {
                return true;
            }

            return type.IsPrimitive;
        }

        /// <summary>复杂值的显示文本：类型名。写不回去的东西不假装能写。</summary>
        private static string DescribeComplexValue(object? value, Type? valueType)
        {
            if (value != null) return value.GetType().Name;
            return valueType != null ? valueType.Name : string.Empty;
        }

        /// <summary>
        /// 枚举的显示名。
        ///
        /// 组合值（flags 的 "Read, Write"）不是任何已定义的成员名，
        /// Enum.GetName 对它返回 null——直接落空串就等于"这一格什么都没有"。
        /// 拿不到单一名就退回模型层的通用格式（它会按 flags 口径拆出组合名）。
        /// </summary>
        private static string EnumName(Type enumType, object? value)
        {
            if (value == null) return string.Empty;
            try
            {
                if (value.GetType() != enumType) return PropertyValueConverter.Format(value);
                return Enum.GetName(enumType, value) ?? PropertyValueConverter.Format(value);
            }
            catch (ArgumentException)
            {
                return PropertyValueConverter.Format(value);
            }
        }

        private IReadOnlyList<string>? GetCandidates(PropertyPath path)
        {
            IReadOnlyList<object> roots = _session.Selection.Roots;
            if (roots.Count == 0) return null;
            var source = roots[0] as IPropertyCandidateSource;
            if (source == null) return null;
            return source.GetCandidates(path);
        }

        private IPopupService? ResolvePopupService()
        {
            if (_popupService != null) return _popupService;
            UiRoot? root = Context.Root;
            if (root == null) return null;
            var handler = root.Events as UiEventHandler;
            if (handler == null) return null;
            _popupService = handler.Popups;
            return _popupService;
        }

        /// <summary>读某行的当前值。走访问器而不是节点缓存：节点缓存要等通知才刷新。</summary>
        private object? ReadValue(PropertyRow row)
        {
            // 多根对象：取值走 Selection 的"交集"语义。值不一致时它交出
            // MultiValueToken，网格据此显示 "<多值>"，绝不显示第一根对象的值
            // ——那会让用户误以为所有对象都已经是这个值。
            if (_session.Selection.Count > 1)
            {
                object? selected;
                bool isMultiValue;
                if (_session.Selection.TryGetValue(row.Path, out selected, out isMultiValue) && isMultiValue)
                {
                    return MultiValueToken.Instance;
                }
            }

            try
            {
                return _session.Accessor.GetValue(row.Path);
            }
            catch (PropertyModelException)
            {
                return row.Value;
            }
        }

        private void PropagateEngine()
        {
            IPopupService? popups = ResolvePopupService();
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget row = _materializedOrder[i];
                row.Label.Engine = Engine;
                var editor = row.Editor as UiValueEditor;
                if (editor != null) editor.Engine = Engine;

                // 会开弹层的编辑器要弹到表面上：弹层服务必须挂上，
                // 否则弹层位置换算找不到宿主（编辑器所在行的父链）。
                var hosting = row.Editor as IPopupHostingEditor;
                if (hosting != null && hosting.PopupService == null) hosting.PopupService = popups;
            }

            _searchEditor.Engine = Engine;
            _statusPanel.Engine = Engine;
        }

        private TextEngine Engine
        {
            get
            {
                if (_engine == null) _engine = UiTextServices.Current;
                return _engine;
            }
        }

        // ---------- 写回 ----------

        /// <summary>
        /// 编辑器提交了一个值。先落模型，再要领一帧。
        ///
        /// 为什么"领一帧"必须在这儿而不是在各条宿主腿里：交互驱动的提交，
        /// 指针派发尾部本来就补过一帧（<see cref="UiEventHandler"/>），同步选择器蹭的是这一趟；
        /// 但异步选择器（Avalonia / WinUI / Uno / MAUI）的回调是**晚于那一帧**才投回来的，
        /// 值已经进模型、画面还停在旧文本——用户看到的就是"挑完了没反应"。
        /// 各腿自己补就成了七份口径，所以由内核在唯一的写回出口上承诺一次。
        /// </summary>
        private void OnEditorValueChanged(PropertyPath path, object? newValue)
        {
            ApplyEditorValue(path, newValue);
            Context.Root?.Frames.RequestFrame();
        }

        private void ApplyEditorValue(PropertyPath path, object? newValue)
        {
            object? value = newValue;
            if (value is string text)
            {
                Type? target = ValueTypeOf(path);
                if (target != null && target != typeof(string))
                {
                    if (!PropertyValueConverter.TryConvert(text, target, out value))
                    {
                        SetError("\"" + text + "\" 不是合法的 " + target.Name + "。");
                        RefreshRowValue(path, true);
                        return;
                    }
                }
            }

            // [Range] 在日期 / 时长族上的值级钳制。数值编辑器在提交口已经钳过，
            // 这里只补它覆盖不到的三类；编辑器提交、剪贴板粘贴、剪切复位都汇流到这一处，
            // 所以钳制不可能被某条写回路径绕过去。钳完把这一格拉回模型真值，
            // 屏幕上的文本与写回模型的值才不会分家。
            bool clamped = PropertyRangeClamp.TryClamp(DescriptorOf(path), value, out object? bounded);
            if (clamped) value = bounded;

            bool written;
            try
            {
                written = _session.SetValue(path, value);
            }
            catch (Exception ex)
            {
                SetError(ex.Message);
                RefreshRowValue(path, true);
                return;
            }

            if (!written)
            {
                SetError(_session.LastError != null ? _session.LastError.Message : "写入失败：" + path);
                RefreshRowValue(path, true);
                return;
            }

            ClearError();
            // 记住网格自己写进去的值：稍后 INPC 回波绕回来时，靠它把自有写回与外部修改分开。
            _lastWrittenPath = path;
            _lastWrittenValue = value;
            _editingRowExternallyChanged = false;
            // 模型已经落盘，但节点缓存要等 INotifyPropertyChanged 才刷新；
            // 普通 POCO（如样例模型）不实现该接口，所以这里显式把这一格拉回最新，
            // 否则网格行投影的 Value（即节点值）会停在编辑前的旧值上。
            _session.Tree.Refresh(path);
            ReProject();
            if (clamped) RefreshRowValue(path, true);
        }

        /// <summary>
        /// 按路径找描述符。惰性树里折叠着的路径 <c>Find</c> 可能返回 null，
        /// 所以先从当前投影里找，找不到才回退到树（Find 找不到 ≠ 路径不存在）。
        /// </summary>
        private PropertyDescriptor? DescriptorOf(PropertyPath path)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].IsGroupHeader) continue;
                if (_rows[i].Path.Equals(path)) return _rows[i].Node.Descriptor;
            }

            return _session.Tree.Find(path)?.Descriptor;
        }

        private Type? ValueTypeOf(PropertyPath path)
        {
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget widget = _materializedOrder[i];
                if (widget.Row.IsGroupHeader) continue;
                if (widget.Row.Path.Equals(path)) return widget.ValueType;
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Path.Equals(path)) return ResolveValueType(_rows[i]);
            }

            return null;
        }

        private void RefreshRowValue(PropertyPath path, bool includeEditing)
        {
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget widget = _materializedOrder[i];
                if (widget.Row.IsGroupHeader) continue;
                if (!widget.Row.Path.Equals(path)) continue;
                if (!includeEditing && ReferenceEquals(widget, _editingRow)) continue;
                ApplyValueToEditor(widget);
            }
        }

        private void RefreshRowValues(bool includeEditing)
        {
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                PropertyGridRowWidget widget = _materializedOrder[i];
                if (!includeEditing && ReferenceEquals(widget, _editingRow)) continue;
                ApplyValueToEditor(widget);
            }
        }

        private void ApplyValueToEditor(PropertyGridRowWidget widget)
        {
            object? value = ReadValue(widget.Row);
            UiWidget? editor = widget.Editor;

            // 取值通道优先：一个分支覆盖文本族与 v1 的新编辑器，
            // 新增编辑器不必再往这里加类型分支。
            var channel = editor as IUiValueChannel;
            if (channel != null)
            {
                channel.ShowValue(value, EditorText(widget.Row, value));
                return;
            }

            var check = editor as CheckBoxEditor;
            if (check != null)
            {
                check.Value = value as bool?;
                return;
            }

            var dropdown = editor as DropdownEditor;
            if (dropdown != null)
            {
                dropdown.Value = PropertyValueConverter.Format(value);
                return;
            }
        }

        /// <summary>某一行值格该显示的文本。复杂值显示类型名，不显示对象的 ToString。</summary>
        private string EditorText(PropertyRow row, object? value)
        {
            // 多值标记不是某个属性的值，别让它掉进"复杂值显示类型名"那条路。
            if (value is MultiValueToken) return MultiValueToken.Instance.ToString();
            Type? type = ResolveValueType(row);
            if (!IsSimpleValueType(type)) return DescribeComplexValue(value, type);
            return PropertyValueConverter.Format(value);
        }

        private void SetError(string message)
        {
            _statusText = message;
            _statusPanel.Error = message;
        }

        private void ClearError()
        {
            _statusText = null;
            _statusPanel.Error = null;
        }

        private void UpdateDescription()
        {
            _statusPanel.Description = DescriptionText;
        }

        // ---------- 选中与滚动 ----------

        private void SetActiveRow(int index)
        {
            if (_rows.Count == 0)
            {
                _activeRowIndex = -1;
                UpdateActiveFlags();
                UpdateDescription();
                return;
            }

            if (index < 0) index = 0;
            if (index >= _rows.Count) index = _rows.Count - 1;

            // 换行即失焦：旧格的未决编辑就地提交（提交，不是取消——用户改完点走不能丢值）。
            // 网格内的焦点自始至终在网格上（编辑器 Focusable=false），编辑器自己的失焦回调
            // 不会因为"点了另一格"或"方向键移到另一行"而触发；不在这里收，旧格的插入符
            // 与焦点框会一直挂着（真机上表现为点过几格就叠几层光标），键盘也还在往看不见
            // 的旧格里打。点同一行（格内重定位插入符）不算换行，编辑态保持。
            if (index != _activeRowIndex) CommitPendingEdit();

            _activeRowIndex = index;
            UpdateActiveFlags();
            UpdateDescription();
            EnsureRowVisible(index);
        }

        private void EnsureRowVisible(int index)
        {
            float rowHeight = _options.RowHeight;
            float top = index * rowHeight;
            float bottom = top + rowHeight;
            float offset = _viewport.ScrollOffset;
            float viewHeight = _viewport.Bounds.Height;
            if (viewHeight <= 0f) return;

            if (top < offset) offset = top;
            else if (bottom > offset + viewHeight) offset = bottom - viewHeight;
            if (offset < 0f) offset = 0f;

            float max = _viewport.MaxScroll;
            if (offset > max) offset = max;

            if (Math.Abs(offset - _viewport.ScrollOffset) > 0.0001f)
            {
                _viewport.ScrollOffset = offset;
                UpdateVirtualWindow(false);
            }
        }

        // ---------- 搜索 ----------

        private void OnSearchTextCommitted(string text)
        {
            SetSearchText(text);
        }

        private void SetSearchText(string text)
        {
            _searchEditor.Text = text;
            _session.Rows.Options.SearchText = text;
            _session.Rows.Invalidate();
            ReProject();
        }

        private void OnSplitterWidthChanged(float width)
        {
            _options.LabelColumnWidth = width;
            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                _materializedOrder[i].LabelColumnWidth = width;
            }

            ArrangeRowArea();
        }

        /// <summary>
        /// 实际生效的标签列宽：面板窄到放不下时标签列让步，让值列还剩
        /// <see cref="PropertyGridOptions.MinimumValueColumnWidth"/>。
        /// 行侧同样的让步在 <c>PropertyGridRowWidget.Arrange</c> 里做（那里还要再让出结构按钮带），
        /// 这里只负责把分隔条画在真实分界上。
        /// </summary>
        private float EffectiveLabelWidth(float available)
        {
            float label = _options.LabelColumnWidth;
            float ceiling = available - _options.MinimumValueColumnWidth;
            if (ceiling < 0f) ceiling = 0f;
            return label > ceiling ? ceiling : label;
        }

        // ---------- 通知 ----------

        private void OnTreePathChanged(object? sender, PropertyPathChangedEventArgs args)
        {
            // 通知只标脏，不在这里重算：一帧里可能来几十条，
            // 排空之后统一算一次（见 DrainNotifications）。
            _pendingReprojection = true;
            RefreshRowValue(args.Path, false);
            DetectExternalChangeOnEditingRow(args.Path);
        }

        /// <summary>
        /// 编辑行被外部改值 → 出冲突提示。RefreshRowValue 刻意跳过编辑行（保住用户正在打的字），
        /// 但用户得知道「这一格背后已经变了，再提交就会覆盖外部值」，否则就是静默覆盖。
        /// 提交语义不变：用户显式提交赢；提示在提交/取消后清除。
        /// </summary>
        private void DetectExternalChangeOnEditingRow(PropertyPath path)
        {
            if (_editingRow == null) return;
            if (!_editingRow.Row.Path.Equals(path)) return;
            var inline = _editingRow.Editor as IUiInlineEditor;
            if (inline == null || !inline.IsEditing) return;

            // 节点缓存已在事件前刷新（PropertyNodeTree.OnCoalescedChange 先 RefreshNode 再发事件），
            // 这里读到的就是外部改后的模型真值。
            object? current = ReadValue(_editingRow.Row);

            // 自有写回的回波：网格刚把这个值写进去，通知绕一圈回来，不是外部修改。
            if (_lastWrittenPath != null && _lastWrittenPath.Equals(path) && Equals(current, _lastWrittenValue))
            {
                return;
            }

            _editingRowExternallyChanged = true;
            string shown = current == null ? "空" : PropertyValueConverter.Format(current);
            SetError("“" + _editingRow.Row.DisplayName + "”已被外部改为 " + shown + "，提交将覆盖。");
        }

        // ---------- 键盘 ----------

        /// <inheritdoc />
        public bool OnKey(KeyInfo key)
        {
            // 归一化输入里没有字母键，宿主把 Ctrl+Z / Ctrl+Y 落到"编辑键 + Ctrl"上：
            // Ctrl 是撤销，Ctrl+Shift 是重做。宿主也可以直接调 Undo()/Redo()。
            if (key.Control && key.Action == KeyAction.None)
            {
                if (key.Shift) return Redo();
                return Undo();
            }

            if (_searchPaneActive)
            {
                if (key.Action == KeyAction.Escape)
                {
                    _searchEditor.OnKey(key);
                    SetSearchText(string.Empty);
                    _searchPaneActive = false;
                    return true;
                }

                if (_searchEditor.OnKey(key)) return true;
            }

            // 正在挑元素类型：弹层是模态的，键盘一律不落进网格——
            // Delete / Alt+↑↓ 会在用户看不见的地方改集合，Enter 会在背后重开一层。
            // Esc 由内核的弹层关闭路径处理（UiEventHandler），到不了这里。
            if (_pendingAddItemPath != null) return false;

            // 正在挑键名：回车提交、Esc 取消，其余键转交键名编辑器——
            // Backspace / 左右 / Home/End 这类编辑键必须进得了编辑器，否则框里只能进不能改。
            // 字母与数字本来就是编辑器直接收的文本输入（OnTextInput），不该落到行导航上。
            if (_pendingAddKeyPath != null && _keyEditor != null)
            {
                if (key.Action == KeyAction.Enter) { CommitAddKey(); return true; }
                if (key.Action == KeyAction.Escape) { CancelAddKey(); return true; }
                return _keyEditor.OnKey(key);
            }

            // 正在编辑时，编辑键先给编辑器：Enter 提交、Esc 取消、其余键由编辑器自己决定要不要。
            var editing = _editingRow == null ? null : _editingRow.Editor as IUiInlineEditor;
            if (editing != null && editing.IsEditing)
            {
                if (key.Action == KeyAction.Enter)
                {
                    editing.OnKey(key);
                    _editingRow = null;
                    return true;
                }

                if (key.Action == KeyAction.Escape)
                {
                    PropertyGridRowWidget widget = _editingRow!;
                    editing.OnKey(key);
                    _editingRow = null;
                    // 取消＝回到模型真值。编辑期间若被外部改过，编辑器攥的还是编辑前的旧快照
                    // （RefreshRowValue 跳过编辑行，ShowValue 没进来），不重拉就会屏幕停旧值、
                    // 模型已新值——屏幕/模型分家。无外部改时这一步是等值重写，无副作用。
                    ApplyValueToEditor(widget);
                    if (_editingRowExternallyChanged)
                    {
                        ClearError();
                        _editingRowExternallyChanged = false;
                    }
                    return true;
                }

                // 其余的键先问编辑器。编辑器不接的才落到下面的行导航。
                // 这一层必须放行：Backspace、Delete、方向键、Home/End 只有到这里才进得了编辑器，
                // 数值编辑器的 ↑↓ 步进也是靠这一条——不放行的话编辑器永远收不到键。
                if (editing.OnKey(key)) return true;
            }

            // 结构快捷键只在"没在编辑"的时候生效。
            // 必须在编辑分支之后再判一次：编辑器收得到 Delete/↑↓，但它回一句"我不管"之后，
            // 键不该顺势落到结构操作上——正在改一个字却把整行删掉，是最坏的一种"帮忙"。
            bool structureKeysAllowed = editing == null || !editing.IsEditing;

            // Ctrl+←/→：键盘调整标签列宽。与拖动共用一个出口（ApplyWidth → WidthChanged），
            // 拖出来的宽度与键盘调出来的宽度不可能是两套数。裸 Left/Right 留给行导航
            // （折叠/展开），编辑中也不抢键——结构操作只在没在编辑时生效。
            if (structureKeysAllowed && key.Control &&
                (key.Action == KeyAction.Left || key.Action == KeyAction.Right))
            {
                _splitter.ColumnWidth = _options.LabelColumnWidth;   // 外部改过列宽时别从旧值起步
                return _splitter.HandleKey(key.Action);
            }

            // Ctrl+Enter：集合行追加一项，字典容器行进键名输入态，null 子对象行就地构造。
            if (structureKeysAllowed && key.Control && key.Action == KeyAction.Enter) return AddItemOrKey();

            switch (key.Action)
            {
                case KeyAction.Up:
                    if (key.Alt && structureKeysAllowed) return MoveItemUp();
                    MoveActive(-1, false);
                    return true;
                case KeyAction.Down:
                    if (key.Alt && structureKeysAllowed) return MoveItemDown();
                    MoveActive(1, false);
                    return true;
                case KeyAction.Delete:
                    return structureKeysAllowed && RemoveItem();
                case KeyAction.Home:
                    SetActiveRow(0);
                    return true;
                case KeyAction.End:
                    SetActiveRow(_rows.Count - 1);
                    return true;
                case KeyAction.Left:
                    return CollapseOrParent();
                case KeyAction.Right:
                    return ExpandOrChild();
                case KeyAction.Enter:
                    return BeginEdit();
                case KeyAction.Escape:
                    return CancelEdit();
                case KeyAction.Tab:
                    MoveActive(key.Shift ? -1 : 1, true);
                    return true;
                case KeyAction.None:
                    return BeginEdit();
                default:
                    return false;
            }
        }

        private void MoveActive(int delta, bool editableOnly)
        {
            if (_rows.Count == 0) return;

            int index = _activeRowIndex < 0 ? (delta > 0 ? -1 : _rows.Count) : _activeRowIndex;
            for (int i = 0; i < _rows.Count; i++)
            {
                index += delta;
                if (index < 0 || index >= _rows.Count) return;
                if (!editableOnly || HasEditor(index))
                {
                    SetActiveRow(index);
                    return;
                }
            }
        }

        /// <summary>
        /// 某一行的值格能不能编辑。
        /// 判据取自投影而不是行控件：行控件可能还没物化出来，
        /// 按控件判会把"没物化"误当成"不可编辑"。
        /// </summary>
        private bool HasEditor(int index)
        {
            if (index < 0 || index >= _rows.Count) return false;
            PropertyRow row = _rows[index];
            if (row.IsGroupHeader) return false;

            PropertyDescriptor? descriptor = row.Node.Descriptor;
            if (descriptor != null && descriptor.IsReadOnly) return false;

            // 有候选值的格子用下拉编辑，跟值类型是不是标量无关。
            IReadOnlyList<string>? candidates = GetCandidates(row.Path);
            if (candidates != null && candidates.Count > 0) return true;

            return IsSimpleValueType(ResolveValueType(row));
        }

        private bool CollapseOrParent()
        {
            PropertyRow? row = ActiveRow;
            if (row == null) return false;

            if (row.IsExpandable && row.IsExpanded)
            {
                SetExpanded(row.Path, false);
                return true;
            }

            // 已经收着：退到父行。
            int index = _activeRowIndex;
            for (int i = index - 1; i >= 0; i--)
            {
                if (_rows[i].Depth < row.Depth)
                {
                    SetActiveRow(i);
                    return true;
                }
            }

            return true;
        }

        private bool ExpandOrChild()
        {
            PropertyRow? row = ActiveRow;
            if (row == null) return false;

            if (row.IsExpandable && !row.IsExpanded)
            {
                SetExpanded(row.Path, true);
                return true;
            }

            // 已经开着：进到第一个子行。
            int index = _activeRowIndex;
            if (index + 1 < _rows.Count && _rows[index + 1].Depth > row.Depth)
            {
                SetActiveRow(index + 1);
            }

            return true;
        }

        /// <summary>
        /// 进入编辑。文本格进入编辑态；下拉格打开候选；复选格没有"编辑态"，Enter 只确认、不翻转
        /// （复选框的翻转走空格或点击，见 <see cref="CheckBoxEditor.OnTextInput"/>）。
        /// </summary>
        public bool BeginEdit()
        {
            PropertyGridRowWidget? widget = ActiveRowWidget;
            if (widget == null) return false;
            UiWidget? editor = widget.Editor;
            if (editor == null) return false;

            var inline = editor as IUiInlineEditor;
            if (inline != null)
            {
                if (!editor.IsEnabled) return false;
                var text = inline as TextEditor;
                if (text != null && text.IsReadOnly) return false;
                // 键盘进编辑态同样是换焦点：先摘掉搜索框/键名框那两套独立编辑态。
                CloseSearchEditing();
                CloseKeyEditing();
                inline.BeginEdit();
                _editingRowExternallyChanged = false;
                _editingRow = widget;
                return true;
            }

            var check = editor as CheckBoxEditor;
            if (check != null) return true;

            var dropdown = editor as DropdownEditor;
            if (dropdown != null) return dropdown.OpenPopup();

            return false;
        }

        /// <summary>退出编辑。文本格的内容回滚到模型真值（与 Esc 同口径）。</summary>
        public bool CancelEdit()
        {
            if (_editingRow == null) return false;
            PropertyGridRowWidget widget = _editingRow;
            var inline = widget.Editor as IUiInlineEditor;
            if (inline != null) inline.CancelEdit();
            _editingRow = null;
            // 与 Esc 分支同一套：取消后拉回模型真值，编辑期间被外部改过则清掉冲突提示。
            ApplyValueToEditor(widget);
            if (_editingRowExternallyChanged)
            {
                ClearError();
                _editingRowExternallyChanged = false;
            }
            return true;
        }

        private void CommitPendingEdit()
        {
            if (_editingRow == null) return;
            var inline = _editingRow.Editor as IUiInlineEditor;
            if (inline != null && inline.IsEditing) inline.CommitEdit();
            _editingRow = null;
        }

        /// <summary>
        /// 摘掉搜索框的编辑态。网格里的编辑态有三套，UiRoot 的单焦点管不到
        /// （编辑器一律 <c>Focusable=false</c>），光标门控又只看各自的 <c>_editing</c>，
        /// 于是搜索框与值格同时为真就是屏幕上两个插入符（真机缺陷）。
        /// 搜索是即时生效的：<c>OnTextInput</c> 每敲一字走 <c>SetSearchText</c>，
        /// 而 <see cref="TextEditor.Text"/> 的 setter 是外部写入、已经同步了已提交值；
        /// 所以 <c>CancelEdit</c> 只是摘光标，既不回滚搜索词，也不发写回事件、
        /// 不会再触发一次 ReProject（在指针派发途中重建行控件是另一个坑）。
        /// </summary>
        private void CloseSearchEditing()
        {
            if (_searchEditor.IsEditing) _searchEditor.CancelEdit();
            _searchPaneActive = false;
        }

        /// <summary>
        /// 退出字典键名输入态。网格内换焦点＝放弃这次新增（Enter 才是确认），
        /// 用取消而不是提交：提交会 SetExpanded → SetActiveRow → ReProject，
        /// 在指针派发途中把本次命中的行控件换掉。宿主整窗失焦仍按
        /// <see cref="FocusOut"/> 的既有口径提交，两条路径语义不同是刻意的。
        /// </summary>
        private void CloseKeyEditing()
        {
            if (_pendingAddKeyPath != null) CancelAddKey();
        }

        private PropertyGridRowWidget? ActiveRowWidget
        {
            get
            {
                if (_activeRowIndex < 0) return null;
                return RowWidgetAt(_activeRowIndex);
            }
        }

        // ---------- 文本与输入法 ----------

        /// <inheritdoc />
        public bool OnTextInput(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            if (_searchPaneActive)
            {
                bool handled = _searchEditor.OnTextInput(text);
                // 搜索是即时的：每敲一个字符就重算一次投影。
                SetSearchText(_searchEditor.Cell.Text);
                return handled;
            }

            // 正在挑元素类型：空格落到下面会翻转复选框，字母会敲进行导航——弹层底下什么都不能动。
            if (_pendingAddItemPath != null) return false;

            // 正在挑键名：文本直接进键名编辑器（与下面的 _editingRow 那支是同一类路由，
            // 只是这一支认的是 _keyEditor）。不认领的话，宿主转交过来的字符会落空——
            // 旧用例图省事直接怼编辑器，绕过了这一条，结果界面那层"网格把字符转交给键名框"
            // 始终没被证明过。
            if (_pendingAddKeyPath != null && _keyEditor != null)
                return _keyEditor.OnTextInput(text);

            var editing = _editingRow == null ? null : _editingRow.Editor as IUiInlineEditor;
            if (editing != null && editing.IsEditing) return editing.OnTextInput(text);

            // 空格是复选的切换键（归一化输入里没有独立的 Space 动作）。
            if (text.IndexOf(' ') >= 0)
            {
                var check = ActiveRowWidget == null ? null : ActiveRowWidget.Editor as CheckBoxEditor;
                if (check != null) return check.OnTextInput(" ");
            }

            return false;
        }

        /// <inheritdoc />
        public bool OnComposition(string composing, int start, int length)
        {
            if (_searchPaneActive) return _searchEditor.OnComposition(composing, start, length);
            // 正在挑元素类型：输入法组合不该落进弹层底下的任何格子。
            if (_pendingAddItemPath != null) return false;
            if (_pendingAddKeyPath != null && _keyEditor != null)
                return _keyEditor.OnComposition(composing, start, length);
            var editing = _editingRow == null ? null : _editingRow.Editor as IUiInlineEditor;
            if (editing != null && editing.IsEditing) return editing.OnComposition(composing, start, length);
            return false;
        }

        /// <inheritdoc />
        public bool OnCompositionCompleted(string text)
        {
            if (_searchPaneActive)
            {
                bool handled = _searchEditor.OnCompositionCompleted(text);
                SetSearchText(_searchEditor.Cell.Text);
                return handled;
            }

            // 正在挑元素类型：输入法组合不该落进弹层底下的任何格子。
            if (_pendingAddItemPath != null) return false;
            if (_pendingAddKeyPath != null && _keyEditor != null)
                return _keyEditor.OnCompositionCompleted(text);

            var editing = _editingRow == null ? null : _editingRow.Editor as IUiInlineEditor;
            if (editing != null && editing.IsEditing) return editing.OnCompositionCompleted(text);
            return false;
        }

        /// <summary>
        /// 插入符矩形（内容坐标，逻辑单位）。
        ///
        /// 网格是焦点所在（编辑器一律 Focusable=false，焦点集中在网格上由它派发），
        /// 所以宿主要定位候选窗就得问网格而不是问编辑器。
        /// 没有格子在打字时返回空矩形——宿主据此判断"这一格根本没有插入符"。
        /// </summary>
        public SKRect CaretLogicalRect
        {
            get
            {
                if (_searchPaneActive) return _searchEditor.CaretLogicalRect;

                // 正在挑键名：插入符落在键名编辑器上，宿主的候选窗与 IME 代理得跟着它走。
                if (_pendingAddKeyPath != null && _keyEditor != null)
                {
                    var caret = _keyEditor as IUiCaretRectProvider;
                    return caret == null ? SKRect.Empty : caret.CaretLogicalRect;
                }

                var editing = _editingRow == null ? null : _editingRow.Editor as IUiInlineEditor;
                if (editing == null || !editing.IsEditing) return SKRect.Empty;
                var caret2 = editing as IUiCaretRectProvider;
                if (caret2 == null) return SKRect.Empty;
                return caret2.CaretLogicalRect;
            }
        }

        // ---------- 指针 ----------

        /// <inheritdoc />
        public bool OnPointerDown(PointerPoint point)
        {
            SKPoint p = new SKPoint(point.X, point.Y);
            if (_options.ShowColumnSplitter && _splitter.IsVisible && _splitter.HitTest(p))
            {
                _splitter.BeginDrag(point.X);
                return true;
            }

            if (_options.ShowSearchBox && _options.ShowValueAlignButtons && _alignButtonsRect.Contains(p))
            {
                int index = AlignButtonAt(p.X - _alignButtonsRect.Left);
                if (index >= 0)
                {
                    SKTextAlign clicked = AlignOfButton(index);
                    ValueTextAlign = _valueTextAlign == clicked ? null : clicked;
                }

                return true;
            }

            if (_options.ShowSearchBox && _searchEditor.IsVisible && _searchEditor.Bounds.Contains(p))
            {
                // 点搜索框＝换焦点：值格按"失焦即提交"结掉，键名态按放弃结掉，
                // 然后才让搜索框接手编辑态。不结算就是两套 _editing 同时为真。
                CommitPendingEdit();
                CloseKeyEditing();
                _searchPaneActive = true;
                _searchEditor.OnPointerDown(point);
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        public bool OnPointerMove(PointerPoint point)
        {
            if (_splitter.IsDragging) return _splitter.DragTo(point.X);

            // 非拖动态：根据指针是否在分隔条命中区，更新它的悬停态（外扩了命中区，所以不只看那 1px）。
            IsSplitterHovered = _options.ShowColumnSplitter && _splitter.IsVisible && _splitter.HitTest(new SKPoint(point.X, point.Y));

            // 分段控件的悬停项也在这里更新：状态色只在 ModernChrome 分支里读，
            // 旧主题即便算了也不画，12 张基线截图逐像素不变。
            int hovered = -1;
            if (_options.ShowSearchBox && _options.ShowValueAlignButtons
                && _alignButtonsRect.Contains(new SKPoint(point.X, point.Y)))
            {
                hovered = AlignButtonAt(point.X - _alignButtonsRect.Left);
            }
            _hoverAlignButton = hovered;
            return false;
        }

        /// <inheritdoc />
        public bool OnPointerUp(PointerPoint point)
        {
            if (_splitter.IsDragging)
            {
                _splitter.EndDrag();
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        public void OnPointerCaptureLost()
        {
            if (_splitter.IsDragging) _splitter.EndDrag();
        }

        /// <summary>
        /// 指针离开网格（移到别处或网格外）：清掉悬停高亮与分隔条悬停。
        /// 真实控件都有 MouseLeave 清悬停——内核没有原生"离开"事件，
        /// 由输入腿在命中控件变化时沿父链通知到这里。
        /// </summary>
        public void OnPointerLeave()
        {
            HoverRowIndex = -1;
            IsSplitterHovered = false;
            _hoverAlignButton = -1;
        }

        // ---------- 释放 ----------

        /// <summary>释放网格持有的原生资源（行、编辑器、画笔）。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _session.Tree.PathChanged -= OnTreePathChanged;

            for (int i = 0; i < _materializedOrder.Count; i++)
            {
                _materializedOrder[i].Release();
            }

            _materialized.Clear();
            _materializedOrder.Clear();
            _rowArea.Clear();

            _searchEditor.Dispose();
            _splitter.Dispose();
            _statusPanel.Dispose();
        }

        // ---------- 行键 ----------

        /// <summary>
        /// 行的唯一键。普通行用路径；分类标题行的路径是**父节点**的路径
        /// （同一父节点下多个分类标题会撞在一起），所以分类名也要进键里。
        /// </summary>
        private static RowKey RowKeyOf(PropertyRow row)
        {
            return new RowKey(row.Path, row.IsGroupHeader ? row.GroupName ?? string.Empty : null);
        }

        private readonly struct RowKey : IEquatable<RowKey>
        {
            private readonly PropertyPath _path;
            private readonly string? _group;

            internal RowKey(PropertyPath path, string? group)
            {
                _path = path;
                _group = group;
            }

            public bool Equals(RowKey other)
            {
                return _path.Equals(other._path)
                       && string.Equals(_group, other._group, StringComparison.Ordinal);
            }

            public override bool Equals(object? obj)
            {
                return obj is RowKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_path.GetHashCode() * 397) ^ (_group == null ? 0 : _group.GetHashCode());
                }
            }
        }
    }
}
