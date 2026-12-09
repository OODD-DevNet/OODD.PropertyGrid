// 主窗口：顶部卡片式切换条 + 一个卡片式属性网格控件。
//
// 布局用 DockPanel / Border（无模板的裸面板）：本工程不装载主题，
// 任何 TemplatedControl（Button / ComboBox / ListBox…）都没有模板，所以只用 Panel / TextBlock。
// 切换示例用一个可点击的 Border 承载 TextBlock，避免依赖主题且保证命中区有非空背景。
//
// 首帧就把焦点给网格：输入法桥只挂在焦点元素上，没焦点就没有 pre-edit 通道。
//
// 注意：demo 里**没有任何处理示例对象的代码**——它只是把对象交给网格（SetRoot），
// 复杂的递归展开、编辑、写回全部由库完成。

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.Avalonia;
using OODD.Ui.Theme;

namespace OODD.Sample.Avalonia
{
    /// <summary>样例窗口。</summary>
    public sealed class SampleWindow : Window
    {
        private readonly AvaloniaPropertyGridControl _grid;
        private readonly TextBlock _selector;
        private bool _useComplex;

        /// <summary>构造窗口。</summary>
        /// <param name="grid">属性网格控件。</param>
        public SampleWindow(AvaloniaPropertyGridControl grid)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            _grid.Host.UseModernTheme();

            Title = "OODD 属性网格 · Avalonia 宿主";
            Width = 480;
            Height = 640;
            Background = new SolidColorBrush(Color.FromRgb(UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB));

            _selector = new TextBlock
            {
                Text = "示例对象：常规设备 · 点击切换",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                Background = Brushes.Transparent,
            };

            Border selectorCard = new Border
            {
                Margin = new Thickness(12, 12, 12, 8),
                Padding = new Thickness(12, 8, 12, 8),
                Background = new SolidColorBrush(Color.FromRgb(239, 246, 255)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(UiShellPalette.CardCornerRadius),
            };
            StackPanel header = new StackPanel { Spacing = 2 };
            header.Children.Add(new TextBlock
            {
                Text = "OODD PropertyGrid",
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromRgb(UiShellPalette.TitleR, UiShellPalette.TitleG, UiShellPalette.TitleB)),
            });
            header.Children.Add(_selector);
            selectorCard.Child = header;
            selectorCard.PointerPressed += OnSelectorPressed;

            var root = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(selectorCard, Dock.Top);
            root.Children.Add(selectorCard);

            Border gridCard = new Border
            {
                Margin = new Thickness(12, 8, 12, 12),
                Padding = new Thickness(1),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(UiShellPalette.BorderR, UiShellPalette.BorderG, UiShellPalette.BorderB)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(UiShellPalette.CardCornerRadius),
                Child = _grid,
            };
            root.Children.Add(gridCard);
            Content = root;

            Opened += delegate
            {
                _grid.Focus();
                InputMethod.SetIsInputMethodEnabled(_grid, true);
            };

            Closed += delegate { _grid.DisposeResources(); };
        }

        /// <summary>点击顶部卡片循环切换示例对象：demo 只换对象交给网格，其余全由库处理。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnSelectorPressed(object? sender, PointerPressedEventArgs e)
        {
            _useComplex = !_useComplex;
            object model = _useComplex ? new ComplexLabyrinth() : new DeviceModel();
            _grid.Grid.SetRoot(model);
            _selector.Text = _useComplex
                ? "示例对象：极复杂嵌套迷宫 · 点击切换"
                : "示例对象：常规设备 · 点击切换";
        }
    }
}
