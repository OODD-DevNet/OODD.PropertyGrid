// Uno 宿主样例的装配点：标题 + 卡片式属性网格控件。
//
// 窗口尺寸走 ApplicationView.PreferredLaunchViewSize：Uno 的 Skia.Wpf 头在创建原生窗口时
// 读的就是这个静态值（Wpf.Window.Width/Height）。必须在 new Window() 之前设好，晚了不认。
// 这个值是逻辑像素（DIU），由 WPF 层再乘一次 DPI 得到设备尺寸——那是宿主自己的换算，
// 与我们在 SKXamlCanvas 上的那一次缩放不重叠。
//
// 复杂度（递归展开、编辑、写回）全在库里，样例只把对象交给控件。

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.Uno;
using OODD.Ui.Theme;

namespace OODD.Sample.Uno
{
    /// <summary>样例应用。</summary>
    public sealed class App : Application
    {
        /// <summary>应用启动。</summary>
        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            // 逻辑像素：面板 + 表格 + 余量。
            ApplicationView.PreferredLaunchViewSize = new Size(1180.0, 760.0);

            Window window = new Window();
            // 真正的宿主控件：一块自绘表面 + 隐藏输入法代理 + 独立弹层 + 剪贴板，全封装好。
            var grid = new UnoPropertyGridControl(new DeviceModel());
            grid.Host.UseModernTheme();
            // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
            grid.Host.Grid.RegisterCreatableItemTypes(typeof(AlarmRule), typeof(ThresholdRule), typeof(RangeRule));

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
                Text = "现代属性编辑体验 · Uno (Skia.Wpf) 宿主",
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
                Child = grid,
            });

            window.Content = shell;
            window.Title = "OODD 属性网格 · Uno (Skia.Wpf) 宿主";
            window.Activate();
        }
    }
}
