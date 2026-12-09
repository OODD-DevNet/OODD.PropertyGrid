// 主窗口：菜单 + 工具栏 + 一个属性网格控件 + 状态条。
//
// 整棵树用代码构造（没有 XAML）。菜单与工具栏只用 WPF 内置控件的默认主题，
// 样例不引入任何样式资源——要演示的是"宿主腿怎么接"，不是"能画多好看"。
//
// 这些入口调的都是网格自己的公开 API（撤销/重做/命令/投影开关/重装载），
// 样例一行模型都不直接改：写回、撤销栈、行投影归内核与属性模型层，
// 这正是七条宿主腿共用的那一条线。

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.Wpf;
using OODD.Ui.Theme;

namespace OODD.Sample.Wpf
{
    /// <summary>样例窗口。</summary>
    public sealed class SampleWindow : Window
    {
        private readonly WpfPropertyGridControl _grid;
        private readonly TextBlock _status;

        // 三个可勾选的视图项：状态以 MenuItem.IsChecked 为准（WPF 自己维护），
        // 网格的投影/面板开关跟着它走，所以这里只存引用、不再另存一份布尔。
        private readonly MenuItem _groupItem;
        private readonly MenuItem _searchItem;
        private readonly MenuItem _descriptionItem;

        /// <summary>构造窗口并挂上属性网格。</summary>
        public SampleWindow()
        {
            Title = "OODD 属性网格 · WPF 宿主";
            Width = 520;
            Height = 680;
            Background = new SolidColorBrush(Color.FromRgb(UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB));
            FontFamily = new FontFamily("Segoe UI");

            // 宿主控件的唯一入口：把被描述的对象交给它，属性行由属性模型层派生。
            _grid = new WpfPropertyGridControl(new DeviceModel());
            _grid.Host.UseModernTheme();
            // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
            _grid.Grid.RegisterCreatableItemTypes(typeof(AlarmRule), typeof(ThresholdRule), typeof(RangeRule));

            _status = new TextBlock
            {
                Margin = new Thickness(8, 3, 8, 3),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Text = string.Empty,
            };

            _groupItem = new MenuItem { Header = "按分类分组", IsCheckable = true };
            _groupItem.Click += delegate
            {
                // 分组是网格自己的行投影开关：改完只要重画，不去碰模型。
                _grid.Grid.GroupByCategory = _groupItem.IsChecked;
                Redraw();
            };

            _searchItem = new MenuItem { Header = "显示搜索框", IsCheckable = true, IsChecked = true };
            _searchItem.Click += delegate
            {
                _grid.Grid.Options.ShowSearchBox = _searchItem.IsChecked;
                Redraw();
            };

            _descriptionItem = new MenuItem { Header = "显示说明面板", IsCheckable = true, IsChecked = true };
            _descriptionItem.Click += delegate
            {
                _grid.Grid.Options.ShowDescriptionPanel = _descriptionItem.IsChecked;
                Redraw();
            };

            DockPanel root = new DockPanel { LastChildFill = true };

            Border header = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(239, 246, 255)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 10, 16, 10),
            };
            StackPanel headerText = new StackPanel();
            headerText.Children.Add(new TextBlock
            {
                Text = "OODD PropertyGrid",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(UiShellPalette.TitleR, UiShellPalette.TitleG, UiShellPalette.TitleB)),
            });
            headerText.Children.Add(new TextBlock
            {
                Text = "现代属性编辑体验 · WPF 宿主",
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            });
            header.Child = headerText;
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            Menu menu = BuildMenu();
            menu.Background = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            menu.BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB));
            menu.BorderThickness = new Thickness(0, 0, 0, 1);
            menu.FontSize = 12;
            menu.Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85));
            DockPanel.SetDock(menu, Dock.Top);
            root.Children.Add(menu);

            ToolBarTray tray = BuildToolbar();
            tray.Margin = new Thickness(12, 6, 12, 0);
            DockPanel.SetDock(tray, Dock.Top);
            root.Children.Add(tray);

            Border statusBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(4, 2, 4, 2),
                Child = _status,
            };
            DockPanel.SetDock(statusBar, Dock.Bottom);
            root.Children.Add(statusBar);

            // 填充区：属性网格放进卡片，WPF 只负责把它摆好。
            Border gridCard = new Border
            {
                Margin = new Thickness(12, 8, 12, 8),
                Padding = new Thickness(1),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(UiShellPalette.CardCornerRadius),
                Child = _grid,
            };
            root.Children.Add(gridCard);
            Content = root;

            // 首帧后显式装载一次默认对象：selector 的 SelectedIndex=0 在控件挂树前就定了，
            // SelectionChanged 那时不会派发，光靠构造器传的 root 在部分布局时序下投影不出行，
            // 表现为"共 0 行 未选中"。Load 后 SetRoot 一次，语义与用户手动切换 selector 一致。
            Loaded += delegate
            {
                _grid.Grid.SetRoot(new DeviceModel());
                Redraw();
            };

            // 关掉窗口时把宿主释放掉（计时器、Popup、内核画笔都挂在它身上）。
            Closed += delegate { DisposeHost(); };

            UpdateStatus();
        }

        /// <summary>
        /// 释放宿主控件的内核资源。
        /// 应用退出（SampleApplication.OnExit）与窗口关闭两条路都会走到这里，
        /// 控件自己的 Dispose 是幂等的，重复调用无副作用。
        /// </summary>
        public void DisposeHost()
        {
            _grid.Dispose();
        }

        // ---------- 菜单 ----------

        private Menu BuildMenu()
        {
            Menu menu = new Menu();
            menu.Items.Add(BuildEditMenu());
            menu.Items.Add(BuildViewMenu());
            menu.Items.Add(BuildHelpMenu());
            return menu;
        }

        private MenuItem BuildEditMenu()
        {
            MenuItem edit = new MenuItem { Header = "编辑(_E)" };

            MenuItem undo = new MenuItem { Header = "撤销(_U)", InputGestureText = "Ctrl+Z" };
            undo.Click += delegate
            {
                Report("撤销", _grid.Grid.Undo());
                Redraw();
            };
            edit.Items.Add(undo);

            MenuItem redo = new MenuItem { Header = "重做(_R)", InputGestureText = "Ctrl+Y" };
            redo.Click += delegate
            {
                Report("重做", _grid.Grid.Redo());
                Redraw();
            };
            edit.Items.Add(redo);

            edit.Items.Add(new Separator());

            MenuItem focusSearch = new MenuItem { Header = "焦点移到搜索框", InputGestureText = "Ctrl+F" };
            focusSearch.Click += delegate { Report("搜索", _grid.Grid.ExecuteCommand(PropertyGridCommand.FocusSearch)); };
            edit.Items.Add(focusSearch);

            MenuItem clearSearch = new MenuItem { Header = "清空搜索词" };
            clearSearch.Click += delegate { Report("清空搜索词", _grid.Grid.ExecuteCommand(PropertyGridCommand.ClearSearch)); };
            edit.Items.Add(clearSearch);

            // 菜单这条路不走内核输入分发，UiEventHandler 的"那一脚"补不到帧，
            // 所以每个会改画面的命令后面都跟一次 Redraw（RequestFrame）。
            edit.Items.Add(new Separator());

            // PropertyGridCommand 5..8（结构四命令）在这里挂上第一批菜单消费者。
            MenuItem addItem = new MenuItem { Header = "新增一项(_N)", InputGestureText = "Ctrl+Enter" };
            addItem.Click += delegate
            {
                Report("新增一项", _grid.Grid.ExecuteCommand(PropertyGridCommand.AddItem));
                Redraw();
            };
            edit.Items.Add(addItem);

            MenuItem removeItem = new MenuItem { Header = "删除当前项(_D)", InputGestureText = "Del" };
            removeItem.Click += delegate
            {
                Report("删除当前项", _grid.Grid.ExecuteCommand(PropertyGridCommand.RemoveItem));
                Redraw();
            };
            edit.Items.Add(removeItem);

            MenuItem moveUp = new MenuItem { Header = "上移一项(_U)", InputGestureText = "Alt+↑" };
            moveUp.Click += delegate
            {
                Report("上移一项", _grid.Grid.ExecuteCommand(PropertyGridCommand.MoveItemUp));
                Redraw();
            };
            edit.Items.Add(moveUp);

            MenuItem moveDown = new MenuItem { Header = "下移一项(_M)", InputGestureText = "Alt+↓" };
            moveDown.Click += delegate
            {
                Report("下移一项", _grid.Grid.ExecuteCommand(PropertyGridCommand.MoveItemDown));
                Redraw();
            };
            edit.Items.Add(moveDown);

            return edit;
        }

        private MenuItem BuildViewMenu()
        {
            MenuItem view = new MenuItem { Header = "视图(_V)" };
            view.Items.Add(_groupItem);
            view.Items.Add(_searchItem);
            view.Items.Add(_descriptionItem);

            view.Items.Add(new Separator());

            MenuItem reload = new MenuItem { Header = "重新装载属性行(_A)" };
            reload.Click += delegate
            {
                _grid.Grid.Refresh();
                Redraw();
            };
            view.Items.Add(reload);

            return view;
        }

        private MenuItem BuildHelpMenu()
        {
            MenuItem help = new MenuItem { Header = "帮助(_H)" };
            MenuItem about = new MenuItem { Header = "关于(_A)" };
            about.Click += delegate
            {
                MessageBox.Show(
                    this,
                    "OODD.PropertyGrid 的 WPF 宿主样例：整棵属性树由 SkiaSharp 自绘，"
                        + "WPF 只提供表面、输入、输入法代理与弹层。",
                    "关于",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            };
            help.Items.Add(about);
            return help;
        }

        // ---------- 工具栏 ----------

        private ToolBarTray BuildToolbar()
        {
            ToolBar toolbar = new ToolBar
            {
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            };
            toolbar.Items.Add(MakeButton("撤销", delegate { Report("撤销", _grid.Grid.Undo()); }));
            toolbar.Items.Add(MakeButton("重做", delegate { Report("重做", _grid.Grid.Redo()); }));
            toolbar.Items.Add(new Separator());
            toolbar.Items.Add(MakeButton("分组", delegate { _groupItem.IsChecked = !_groupItem.IsChecked; }));
            toolbar.Items.Add(MakeButton("刷新", delegate { _grid.Grid.Refresh(); Redraw(); }));
            toolbar.Items.Add(new Separator());

            // 切换示例对象：demo 只负责换一个对象交给网格，复杂的递归展开/编辑/写回全部由库完成。
            ComboBox selector = new ComboBox
            {
                Width = 260,
                Margin = new Thickness(4, 0, 4, 0),
                SelectedIndex = 0,
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            };
            selector.Items.Add("常规设备 (DeviceModel)");
            selector.Items.Add("极复杂嵌套迷宫 (ComplexLabyrinth)");
            selector.SelectionChanged += delegate
            {
                object model = selector.SelectedIndex == 1 ? new ComplexLabyrinth() : new DeviceModel();
                _grid.Grid.SetRoot(model);
                Redraw();
            };
            toolbar.Items.Add(selector);

            ToolBarTray tray = new ToolBarTray();
            tray.ToolBars.Add(toolbar);
            return tray;
        }

        private static Button MakeButton(string text, RoutedEventHandler onClick)
        {
            Button button = new Button
            {
                Content = text,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                FontSize = 12,
            };
            button.Click += onClick;
            return button;
        }

        // ---------- 状态 ----------

        /// <summary>请求内核重画一帧，并把状态条刷成网格现在的样子。</summary>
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

        /// <summary>状态条的固定那一段：行数与当前选中的格，全部现场从网格上读。</summary>
        private string StatusLine()
        {
            PropertyGridWidget grid = _grid.Grid;
            int active = grid.ActiveRowIndex;
            string activeText = active < 0 ? "未选中" : "选中第 " + (active + 1) + " 行";
            return "共 " + grid.Rows.Count + " 行，" + activeText
                + (grid.IsEditing ? "，正在编辑" : string.Empty);
        }

        private void UpdateStatus()
        {
            _status.Text = StatusLine();
        }
    }
}
