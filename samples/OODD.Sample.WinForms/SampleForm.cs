// 主窗体：顶部标题条 + 一个卡片式属性网格控件。
//
// 三处口径要跟这条腿本身一致，样例子如果不这么写就会得到一张糊掉或错位的画面：
//   1. AutoScaleMode.None —— 本控件按"客户区面积＝设备像素"接线，
//      窗体再做一次字体缩放就会让控件的 ClientSize 变成逻辑值，除以 DeviceDpi 那一步就多除了一次；
//   2. 首帧就给焦点，且控件自己把 ImeMode 设成 On —— WinForms 的输入法通道挂在
//      **有焦点的那个句柄**上，没焦点就没有 WM_IME_COMPOSITION，
//      候选窗不会出现，中文只能打成拼音字母；
//   3. 网格控件自己不做任何框架绘制：画面全部来自 Skia，窗体底色只在控件还没画之前露一下。
//
// 注意：demo 里**没有任何处理示例对象的代码**——它只是把对象交给网格（SetRoot），
// 复杂的递归展开、编辑、写回全部由库完成。

using System;
using System.Windows.Forms;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosts.WinForms;
using OODD.Ui.Theme;

namespace OODD.Sample.WinForms
{
    /// <summary>样例窗体。</summary>
    public sealed class SampleForm : Form
    {
        private readonly WinFormsPropertyGridControl _grid;
        private readonly ComboBox _selector;

        /// <summary>构造窗体。</summary>
        public SampleForm()
            : this(new DeviceModel())
        {
        }

        /// <summary>构造窗体。</summary>
        /// <param name="modelRoot">被描述的对象。</param>
        public SampleForm(object modelRoot)
        {
            if (modelRoot == null) throw new ArgumentNullException(nameof(modelRoot));

            // ImeMode 由控件自己在构造时设成 On（输入法通道要落在有焦点的句柄上）。
            _grid = new WinFormsPropertyGridControl(modelRoot)
            {
                Dock = DockStyle.Fill
            };
            _grid.Host.UseModernTheme();
            // 报警规则是抽象元素类型的集合：登记候选，点＋先挑类型（阈值 / 区间）。
            _grid.Grid.RegisterCreatableItemTypes(typeof(AlarmRule), typeof(ThresholdRule), typeof(RangeRule));

            _selector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 200,
                Location = new System.Drawing.Point(300, 16),
                Font = new System.Drawing.Font("Segoe UI", 9F),
            };
            _selector.Items.Add("常规设备 (DeviceModel)");
            _selector.Items.Add("极复杂嵌套迷宫 (ComplexLabyrinth)");
            _selector.SelectedIndex = 0;
            _selector.SelectedIndexChanged += OnSelectorChanged;

            var topPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = System.Drawing.Color.FromArgb(UiShellPalette.BandR, UiShellPalette.BandG, UiShellPalette.BandB),
            };
            topPanel.Controls.Add(new Label
            {
                Text = "OODD PropertyGrid",
                Location = new System.Drawing.Point(12, 8),
                AutoSize = true,
                Font = new System.Drawing.Font("Segoe UI", 12F, System.Drawing.FontStyle.Bold),
                ForeColor = System.Drawing.Color.FromArgb(UiShellPalette.TitleR, UiShellPalette.TitleG, UiShellPalette.TitleB),
            });
            topPanel.Controls.Add(new Label
            {
                Text = "现代属性编辑体验 · WinForms 宿主",
                Location = new System.Drawing.Point(12, 30),
                AutoSize = true,
                Font = new System.Drawing.Font("Segoe UI", 8.5F),
                ForeColor = System.Drawing.Color.FromArgb(UiShellPalette.MutedR, UiShellPalette.MutedG, UiShellPalette.MutedB),
            });
            topPanel.Controls.Add(new Label
            {
                Text = "示例对象",
                Location = new System.Drawing.Point(236, 19),
                AutoSize = true,
                ForeColor = System.Drawing.Color.FromArgb(71, 85, 105),
            });
            topPanel.Controls.Add(_selector);

            var content = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 8),
                BackColor = System.Drawing.Color.FromArgb(UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB),
            };
            content.Controls.Add(_grid);

            Text = "OODD 属性网格 · WinForms 宿主";
            ClientSize = new System.Drawing.Size(520, 660);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = System.Drawing.Color.FromArgb(UiShellPalette.WindowR, UiShellPalette.WindowG, UiShellPalette.WindowB);

            Controls.Add(topPanel);
            Controls.Add(content);

            Shown += OnShown;
        }

        /// <summary>切换示例对象：demo 只负责换一个对象交给网格，其余全由库处理。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnSelectorChanged(object? sender, EventArgs e)
        {
            object model = _selector.SelectedIndex == 1 ? new ComplexLabyrinth() : new DeviceModel();
            _grid.Grid.SetRoot(model);
        }

        /// <summary>首帧之后把焦点交给网格：输入法通道只跟着焦点句柄走。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnShown(object? sender, EventArgs e)
        {
            _grid.Focus();
        }
    }
}
