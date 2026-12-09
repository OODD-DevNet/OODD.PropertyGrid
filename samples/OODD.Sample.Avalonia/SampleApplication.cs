// 应用对象：只做"造窗口 + 退出时回收"。
//
// 刻意不写 OnFrameworkInitializationCompleted 里的任何主题/样式装载
// （没有 App.axaml，也没有 AvaloniaXamlLoader.Load(this)）：主题包不在仓库的
// 集中管理清单里，而并行任务不允许改动 Directory.Packages.props。

using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using OODD.Ui.Hosts.Avalonia;

namespace OODD.Sample.Avalonia
{
    /// <summary>样例应用。</summary>
    public sealed class SampleApplication : Application
    {
        private AvaloniaPropertyGridControl? _grid;

        /// <inheritdoc />
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                _grid = new AvaloniaPropertyGridControl(new OODD.PropertyGrid.Samples.DeviceModel());
                // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
                _grid.Grid.RegisterCreatableItemTypes(
                    typeof(OODD.PropertyGrid.Samples.AlarmRule),
                    typeof(OODD.PropertyGrid.Samples.ThresholdRule),
                    typeof(OODD.PropertyGrid.Samples.RangeRule));
                desktop.MainWindow = new SampleWindow(_grid);
                desktop.Exit += OnExit;
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>退出时释放自绘表面的原生句柄（SKPicture / SKPaint / 文本引擎）。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
        {
            _grid?.DisposeResources();
            _grid = null;
        }
    }
}
