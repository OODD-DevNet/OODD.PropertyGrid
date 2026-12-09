// WinUI 3 宿主样例窗口：标题 + 卡片式属性网格控件。
//
// 布局全部在 C# 里搭（无 XAML）。复杂度——递归展开、编辑、写回——全在库里完成，
// 样例只把对象交给控件（new WinUiPropertyGridControl(model)）。
//
// 本工程**只编译不运行**（仓库规矩：不许运行任何会弹窗的程序），
// 验证一律走 tests/OODD.Ui.Hosts.WinUi.Tests 的无头路径。

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.WinUi;
using OODD.Ui.Theme;

namespace OODD.Sample.WinUi
{
    /// <summary>样例窗口。</summary>
    public sealed class MainWindow : Window
    {
        private readonly WinUiPropertyGridControl _grid;

        /// <summary>构造窗口并承载属性网格。</summary>
        public MainWindow()
        {
            Title = "OODD 属性网格 · WinUI 3 宿主";

            // 真正的宿主控件：一块自绘表面 + 隐藏输入法代理 + 独立弹层 + 剪贴板，全封装好。
            _grid = new WinUiPropertyGridControl(new DeviceModel());
            _grid.Host.UseModernTheme();
            // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
            _grid.Grid.RegisterCreatableItemTypes(typeof(AlarmRule), typeof(ThresholdRule), typeof(RangeRule));

            Grid shell = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(255, UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB)),
                Padding = new Thickness(16),
            };
            shell.Children.Add(new TextBlock
            {
                Text = "OODD PropertyGrid",
                FontSize = 22,
                Margin = new Thickness(0, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Foreground = new SolidColorBrush(Color.FromArgb(255, UiShellPalette.TitleR, UiShellPalette.TitleG, UiShellPalette.TitleB)),
            });
            shell.Children.Add(new TextBlock
            {
                Text = "现代属性编辑体验 · WinUI 3 宿主",
                FontSize = 12,
                Margin = new Thickness(0, 28, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 100, 116, 139)),
            });
            shell.Children.Add(new Border
            {
                Margin = new Thickness(0, 52, 0, 0),
                Padding = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(UiShellPalette.CardCornerRadius),
                Child = _grid,
            });
            Content = shell;

            Closed += delegate { _grid.DisposeHost(); };
        }
    }
}
