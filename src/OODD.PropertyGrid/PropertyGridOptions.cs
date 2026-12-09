// 网格本体的可调参数。
//
// 这些是"外观与手感"的旋钮，全部集中在这一处，宿主改一处即可，不必钻进控件内部改字段。
// 默认值取自内核的度量令牌（UiMetrics / UiTheme），所以网格一上来就跟内核的其他控件对齐。

using System;

namespace OODD.PropertyGrid
{
    /// <summary>属性网格的参数。</summary>
    public sealed class PropertyGridOptions
    {
        private float _rowHeight = 32f;
        private float _labelColumnWidth = 150f;
        private float _minimumLabelColumnWidth = 48f;
        private int _overscanRows = 8;
        private float _indentWidth = 16f;
        private float _cellPadding = 4f;
        private float _descriptionPanelHeight = 44f;
        private float _searchBoxHeight = 24f;
        private float _arrowSize = 8f;
        private float _minimumValueColumnWidth = 48f;

        /// <summary>行高（逻辑单位）。虚拟化按它算行位置，所以它必须是常数。</summary>
        public float RowHeight
        {
            get { return _rowHeight; }
            set { if (value > 0f) _rowHeight = value; }
        }

        /// <summary>标签列宽（含列间隔）。</summary>
        public float LabelColumnWidth
        {
            get { return _labelColumnWidth; }
            set { _labelColumnWidth = value < _minimumLabelColumnWidth ? _minimumLabelColumnWidth : value; }
        }

        /// <summary>标签列宽下限。列分割条拖不到这个宽度以下。</summary>
        public float MinimumLabelColumnWidth
        {
            get { return _minimumLabelColumnWidth; }
            set
            {
                if (value <= 0f) return;
                _minimumLabelColumnWidth = value;
                if (_labelColumnWidth < value) _labelColumnWidth = value;
            }
        }

        /// <summary>值列宽下限。总宽不够时标签列让步，值列不被压没。</summary>
        public float MinimumValueColumnWidth
        {
            get { return _minimumValueColumnWidth; }
            set { if (value > 0f) _minimumValueColumnWidth = value; }
        }

        /// <summary>预取带行数（可见区每侧多造几行）。</summary>
        public int OverscanRows
        {
            get { return _overscanRows; }
            set { _overscanRows = value < 0 ? 0 : value; }
        }

        /// <summary>是否显示搜索框。</summary>
        public bool ShowSearchBox { get; set; } = true;

        /// <summary>
        /// 是否在搜索行右侧显示"值对齐"按钮组（左/中/右）。
        /// 即"编辑器的编辑器"第一块：值格文字靠哪边，即点即生效，再点当前项回到自动。
        /// </summary>
        public bool ShowValueAlignButtons { get; set; } = true;

        /// <summary>是否按分类分组。切换后行投影里会出现分类标题行。</summary>
        public bool GroupByCategory { get; set; }

        /// <summary>
        /// 是否在行上画集合结构按钮（集合行的「＋」、元素行的「－｜↑｜↓」、null 子对象行的「＋」）。
        /// 关掉它只是不画按钮，键盘（Ctrl+Enter / Delete / Alt+↑↓）与
        /// <see cref="PropertyGridCommand"/> 那条路照旧可用。
        /// </summary>
        public bool ShowCollectionActionButtons { get; set; } = true;

        /// <summary>每级缩进的宽度。</summary>
        public float IndentWidth
        {
            get { return _indentWidth; }
            set { if (value >= 0f) _indentWidth = value; }
        }

        /// <summary>单元格内边距。</summary>
        public float CellPadding
        {
            get { return _cellPadding; }
            set { if (value >= 0f) _cellPadding = value; }
        }

        /// <summary>是否显示描述面板。</summary>
        public bool ShowDescriptionPanel { get; set; } = true;

        /// <summary>描述面板高度。</summary>
        public float DescriptionPanelHeight
        {
            get { return _descriptionPanelHeight; }
            set { if (value >= 0f) _descriptionPanelHeight = value; }
        }

        /// <summary>搜索框高度。</summary>
        public float SearchBoxHeight
        {
            get { return _searchBoxHeight; }
            set { if (value > 0f) _searchBoxHeight = value; }
        }

        /// <summary>展开箭头的边长。</summary>
        public float ArrowSize
        {
            get { return _arrowSize; }
            set { if (value > 0f) _arrowSize = value; }
        }

        /// <summary>是否显示列分割条。</summary>
        public bool ShowColumnSplitter { get; set; } = true;
    }
}
