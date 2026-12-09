// 样例页：工具栏 + 属性网格 + 状态条，全部用 C# 构造，一个 XAML 文件都没有。
//
// 页面对宿主腿只做两件事：把控件挂进布局、把窗口交回给它（弹层定位要用）。
// 工具栏上的入口调的全是网格自己的公开 API（撤销/重做/命令/投影开关/重装载），
// 样例一行模型都不直接改——写回、撤销栈、行投影归内核与属性模型层，
// 这正是七条宿主腿共用的那一条线（与 WPF / Avalonia 样例同一口径）。
//
// 状态条上的数字全部现场从网格上读，不缓存、不回忆。

using System;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.Maui;
using OODD.Ui.Theme;
using MauiGrid = Microsoft.Maui.Controls.Grid;
using MauiWindow = Microsoft.Maui.Controls.Window;

namespace OODD.Sample.Maui
{
    /// <summary>样例页。</summary>
    public sealed class SamplePage : ContentPage
    {
        private readonly MauiPropertyGridControl _grid;
        private readonly Label _status;

        // 三个投影开关的**唯一**真相在网格上（GroupByCategory / Options.*），
        // 这里不留副本，只留按钮引用——按钮的标题跟着网格现在的状态改写。
        private readonly Button _groupButton;
        private readonly Button _searchButton;
        private readonly Button _descriptionButton;

        private bool _attached;

        /// <summary>构造页面并挂上属性网格。</summary>
        public SamplePage()
        {
            // 宿主控件的唯一入口：把被描述的对象交给它，属性行由属性模型层派生。
            _grid = new MauiPropertyGridControl(new DeviceModel());
            _grid.Host.UseModernTheme();
            // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
            _grid.Grid.RegisterCreatableItemTypes(typeof(AlarmRule), typeof(ThresholdRule), typeof(RangeRule));

            _status = new Label
            {
                FontSize = 12,
                TextColor = Color.FromRgb(UiShellPalette.MutedR, UiShellPalette.MutedG, UiShellPalette.MutedB),
                Padding = new Thickness(8, 2, 8, 4),
                Text = string.Empty,
            };

            _groupButton = MakeButton("分组", delegate { ToggleGrouping(); });
            _searchButton = MakeButton("搜索框", delegate { ToggleSearchBox(); });
            _descriptionButton = MakeButton("说明面板", delegate { ToggleDescriptionPanel(); });

            MauiGrid root = new MauiGrid { Padding = new Thickness(0, 8, 0, 0) };
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));   // 标题
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));   // 工具栏
            root.RowDefinitions.Add(new RowDefinition(GridLength.Star));   // 属性网格
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));   // 状态条

            StackLayout header = new StackLayout
            {
                Padding = new Thickness(12, 4, 12, 8),
                Spacing = 2,
            };
            header.Children.Add(new Label
            {
                Text = "OODD PropertyGrid",
                FontSize = 20,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromRgb(UiShellPalette.TitleR, UiShellPalette.TitleG, UiShellPalette.TitleB),
            });
            header.Children.Add(new Label
            {
                Text = "现代属性编辑体验 · MAUI 宿主",
                FontSize = 12,
                TextColor = Color.FromRgb(UiShellPalette.MutedR, UiShellPalette.MutedG, UiShellPalette.MutedB),
            });
            MauiGrid.SetRow(header, 0);
            root.Children.Add(header);

            MauiGrid toolbar = BuildToolbar();
            MauiGrid.SetRow(toolbar, 1);
            root.Children.Add(toolbar);

            _grid.HorizontalOptions = LayoutOptions.Fill;
            _grid.VerticalOptions = LayoutOptions.Fill;
            Border gridCard = new Border
            {
                Content = _grid,
                Margin = new Thickness(12, 0, 12, 8),
                Padding = new Thickness(1),
                BackgroundColor = Colors.White,
                Stroke = Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB),
                StrokeThickness = 1,
            };
            MauiGrid.SetRow(gridCard, 2);
            root.Children.Add(gridCard);

            Border statusBar = new Border
            {
                Content = _status,
                BackgroundColor = Color.FromRgb(248, 250, 252),
                Stroke = Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB),
                StrokeThickness = 1,
            };
            MauiGrid.SetRow(statusBar, 3);
            root.Children.Add(statusBar);

            Content = root;

            // 底色只是"还没画第一帧"那一瞬的兜底：整棵属性树由 SkiaSharp 自绘。
            BackgroundColor = Color.FromRgb(UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB);

            UpdateStatus();
        }

        /// <summary>
        /// 页面把所在的 MAUI 窗口交给宿主控件：弹层按主窗客户区原点定位、
        /// 窗口停止时要收回焦点与捕获，这些都只有窗口能给。
        /// </summary>
        /// <param name="window">MAUI 窗口。</param>
        public void AttachWindow(MauiWindow window)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));
            if (_attached) return;     // CreateWindow 只调一次，这里仍把幂性写死
            _attached = true;

            _grid.AttachWindow(window);

            // 控件是 IDisposable 的：窗口销毁时释放内核（画笔、计时器、弹层二级窗）。
            window.Destroying += delegate { _grid.Dispose(); };
        }

        // ---------- 工具栏 ----------

        private MauiGrid BuildToolbar()
        {
            MauiGrid toolbar = new MauiGrid
            {
                Padding = new Thickness(8, 6, 8, 8),
                ColumnSpacing = 4,
                BackgroundColor = Color.FromRgb(239, 246, 255),
            };
            for (int i = 0; i < 11; i++)
            {
                toolbar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            }

            // 工具栏这条路不走内核输入分发，UiEventHandler 的"那一脚"补不到帧，
            // 会改画面的命令后面都跟一次 Redraw（RequestFrame），与"刷新"按钮同款。
            AddToolbarItem(toolbar, 0, MakeButton("撤销", delegate { Report("撤销", _grid.Grid.Undo()); Redraw(); }));
            AddToolbarItem(toolbar, 1, MakeButton("重做", delegate { Report("重做", _grid.Grid.Redo()); Redraw(); }));
            AddToolbarItem(toolbar, 2, _groupButton);
            AddToolbarItem(toolbar, 3, _searchButton);
            AddToolbarItem(toolbar, 4, MakeButton("搜索", delegate { Report("焦点移到搜索框", _grid.Grid.ExecuteCommand(PropertyGridCommand.FocusSearch)); }));

            // PropertyGridCommand 5..8（结构四命令）在这里挂上第一批工具栏消费者。
            AddToolbarItem(toolbar, 5, MakeButton("新增", delegate { Report("新增一项", _grid.Grid.ExecuteCommand(PropertyGridCommand.AddItem)); Redraw(); }));
            AddToolbarItem(toolbar, 6, MakeButton("删除", delegate { Report("删除当前项", _grid.Grid.ExecuteCommand(PropertyGridCommand.RemoveItem)); Redraw(); }));
            AddToolbarItem(toolbar, 7, MakeButton("上移", delegate { Report("上移一项", _grid.Grid.ExecuteCommand(PropertyGridCommand.MoveItemUp)); Redraw(); }));
            AddToolbarItem(toolbar, 8, MakeButton("下移", delegate { Report("下移一项", _grid.Grid.ExecuteCommand(PropertyGridCommand.MoveItemDown)); Redraw(); }));
            AddToolbarItem(toolbar, 9, MakeButton("刷新", delegate { _grid.Grid.Refresh(); Redraw(); }));

            // 切换示例对象：demo 只负责换一个对象交给网格，复杂的递归展开/编辑/写回全部由库完成。
            Picker selector = new Picker
            {
                Title = "示例对象",
                WidthRequest = 260,
                FontSize = 12,
                BackgroundColor = Colors.White,
                TextColor = Color.FromRgb(51, 65, 85),
                ItemsSource = new[] { "常规设备 (DeviceModel)", "极复杂嵌套迷宫 (ComplexLabyrinth)" },
                SelectedIndex = 0,
            };
            selector.SelectedIndexChanged += delegate
            {
                object model = selector.SelectedIndex == 1 ? new ComplexLabyrinth() : new DeviceModel();
                _grid.Grid.SetRoot(model);
                Redraw();
            };
            AddToolbarItem(toolbar, 10, selector);

            return toolbar;
        }

        private static void AddToolbarItem(MauiGrid toolbar, int column, View view)
        {
            MauiGrid.SetColumn(view, column);
            toolbar.Children.Add(view);
        }

        private static Button MakeButton(string text, EventHandler onClick)
        {
            Button button = new Button
            {
                Text = text,
                FontSize = 12,
                Padding = new Thickness(8, 2, 8, 2),
                BackgroundColor = Colors.White,
                TextColor = Color.FromRgb(51, 65, 85),
                BorderColor = Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB),
                BorderWidth = 1,
                CornerRadius = 8,
                FontAttributes = FontAttributes.Bold,
            };
            button.Clicked += onClick;
            return button;
        }

        // ---------- 投影开关 ----------

        private void ToggleGrouping()
        {
            PropertyGridWidget grid = _grid.Grid;
            grid.GroupByCategory = !grid.GroupByCategory;
            Redraw();
        }

        private void ToggleSearchBox()
        {
            PropertyGridWidget grid = _grid.Grid;
            grid.Options.ShowSearchBox = !grid.Options.ShowSearchBox;
            Redraw();
        }

        private void ToggleDescriptionPanel()
        {
            PropertyGridWidget grid = _grid.Grid;
            grid.Options.ShowDescriptionPanel = !grid.Options.ShowDescriptionPanel;
            Redraw();
        }

        // ---------- 状态 ----------

        /// <summary>请内核重画一帧，并把状态条与按钮标题刷成网格现在的样子。</summary>
        private void Redraw()
        {
            _grid.Host.RequestFrame();
            UpdateStatus();
        }

        /// <summary>把一次命令的结果写到状态条上（结果由内核当场回报）。</summary>
        /// <param name="name">命令名。</param>
        /// <param name="applied">内核是否接下了这次命令。</param>
        private void Report(string name, bool applied)
        {
            _status.Text = name + "：" + (applied ? "已执行" : "没有可执行的目标") + "　" + StatusLine();
        }

        /// <summary>状态条的固定那一段：行数、当前格、编辑态、缩放，全部现场从网格与宿主上读。</summary>
        private string StatusLine()
        {
            PropertyGridWidget grid = _grid.Grid;
            int active = grid.ActiveRowIndex;
            string activeText = active < 0 ? "未选中" : "选中第 " + (active + 1) + " 行";
            return "共 " + grid.Rows.Count + " 行，" + activeText
                + (grid.IsEditing ? "，正在编辑" : string.Empty)
                + "，缩放 " + _grid.DeviceScale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>刷新状态条与三个开关按钮的标题——标题里的状态就是网格现在的状态。</summary>
        private void UpdateStatus()
        {
            PropertyGridWidget grid = _grid.Grid;
            _groupButton.Text = grid.GroupByCategory ? "分组：开" : "分组：关";
            _searchButton.Text = grid.Options.ShowSearchBox ? "搜索框：开" : "搜索框：关";
            _descriptionButton.Text = grid.Options.ShowDescriptionPanel ? "说明：开" : "说明：关";
            _status.Text = StatusLine();
        }
    }
}
