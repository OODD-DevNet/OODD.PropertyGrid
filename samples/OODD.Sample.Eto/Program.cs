// 主窗体：顶部标题行 + 示例切换下拉 + 一个属性网格控件。
//
// 注意：demo 里**没有任何处理示例对象的代码**——它只是把对象交给网格（SetRoot），
// 复杂的递归展开、编辑、写回全部由库完成。
//
// Eto 这条腿平台写死 WinForms 后端（new Application(Eto.Platforms.WinForms)），
// 只承诺 Windows 可用。

using System;
using Eto.Forms;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.Eto;
using OODD.Ui.Theme;

namespace OODD.Sample.Eto
{
    /// <summary>入口。</summary>
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            using var app = new global::Eto.Forms.Application(global::Eto.Platforms.WinForms);
            var form = new SampleForm();
            app.Run(form);
        }
    }

    /// <summary>样例窗体。</summary>
    internal sealed class SampleForm : Form
    {
        private readonly EtoPropertyGridControl _grid;
        private readonly ComboBox _selector;

        /// <summary>构造窗体。</summary>
        public SampleForm()
        {
            Title = "OODD 属性网格 · Eto 宿主";
            ClientSize = new global::Eto.Drawing.Size(520, 660);
            // 外壳配色与其余六腿同源于 UiShellPalette，不再让 Eto 腿留白无配色。
            BackgroundColor = global::Eto.Drawing.Color.FromArgb(
                UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB);

            // 网格控件本身就是一个自绘表面，内部已经接好了绘制 / 指针 / 键盘 / 输入法桥。
            _grid = new EtoPropertyGridControl(new DeviceModel());
            _grid.Host.UseModernTheme();
            // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
            _grid.Grid.RegisterCreatableItemTypes(typeof(AlarmRule), typeof(ThresholdRule), typeof(RangeRule));

            _selector = new ComboBox();
            _selector.Items.Add("常规设备 (DeviceModel)");
            _selector.Items.Add("极复杂嵌套迷宫 (ComplexLabyrinth)");
            _selector.SelectedIndex = 0;
            _selector.SelectedIndexChanged += OnSelectorChanged;

            var header = new Label
            {
                Text = "OODD PropertyGrid · 现代属性编辑体验",
            };

            Content = new TableLayout
            {
                Padding = new global::Eto.Drawing.Padding(
                    (int)UiShellPalette.CardMargin, (int)UiShellPalette.CardMargin,
                    (int)UiShellPalette.CardMargin, (int)UiShellPalette.CardMargin),
                Rows =
                {
                    new TableRow(new TableCell(header, true)),
                    new TableRow(new TableCell(_selector, true)),
                    new TableRow(new TableCell(_grid, true)) { ScaleHeight = true },
                },
            };
        }

        /// <summary>切换示例对象：demo 只换一个对象交给网格，其余全由库处理。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnSelectorChanged(object? sender, EventArgs e)
        {
            string? selected = _selector.SelectedValue as string;
            bool useComplex = selected != null && selected.Contains("Complex");
            _grid.Grid.SetRoot(useComplex ? new ComplexLabyrinth() : new DeviceModel());
        }
    }
}
