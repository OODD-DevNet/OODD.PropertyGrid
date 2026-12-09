// Avalonia 宿主适配 · 输入法客户端（PlatformNative 路线）。
//
// 11.3.18 的实际形状（反编译 Avalonia.Base.dll / Avalonia.Win32.dll 核实，别照文档或 12.x 的记忆写）：
//   * 客户端是抽象类 Avalonia.Input.TextInput.TextInputMethodClient，成员是
//     TextViewVisual / SupportsPreedit / SupportsSurroundingText / SurroundingText /
//     CursorRectangle / Selection(TextSelection) 六个抽象成员 + SetPreeditText 两个虚方法。
//   * 12.x 才有 PlatformServices.CreateInputMethodJobForClient / TextService；
//     11.3.18 的挂接点是路由事件 InputElement.TextInputMethodClientRequested
//     （TextInputMethodManager.TryFindAndApplyClient 在焦点元素上 RaiseEvent，把 e.Client 收走）。
//   * 候选窗定位：TextInputMethodManager.UpdateCursorRect 取 CursorRectangle，
//     乘 visual.TransformToVisual(visualRoot) 交给 Win32 的 Imm32InputMethod.SetCursorRect，
//     那里再乘 DesktopScaling 换成屏幕像素。
//     所以 **CursorRectangle 必须是控件本地 DIP**，既不是设备像素也不是根视觉坐标
//     （内核给的 CaretDeviceRect 是设备像素，要在这里 ÷ scale 换算一次）。
//
// 组合区与提交的分工（FINDINGS 第 6 条，**最容易错的一条**）：
//   Avalonia 的 Imm32 在 GCS_RESULTSTR 分支里**先 SetPreeditText(null) 再抛 RawTextInput**，
//   所以"preedit 由非空变空"必须当成"**提交即将到达**"的信号，
//   **不能**把"preedit 为空"当成取消去清组合区——任何"preedit 为空就清组合区"的实现
//   都会把提交吃掉。

using System;
using Avalonia;
using Avalonia.Input.TextInput;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// 把自绘表面的文本状态暴露给系统输入法。
    /// </summary>
    public sealed class AvaloniaTextInputMethodClient : TextInputMethodClient
    {
        private readonly AvaloniaPropertyGridControl _owner;
        private Rect _cursorRectangle;
        private TextSelection _selection;
        private string _surroundingText = string.Empty;

        /// <summary>构造输入法客户端。</summary>
        /// <param name="owner">承载文本的控件。</param>
        public AvaloniaTextInputMethodClient(AvaloniaPropertyGridControl owner)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        /// <summary>
        /// 承载文本的视觉。框架用它把 CursorRectangle 变换到根视觉（= 窗口客户区）坐标，
        /// 再乘桌面缩放得到屏幕像素，所以这里给绘制文本的那个控件本身，不给 TopLevel。
        /// </summary>
        public override Visual TextViewVisual
        {
            get { return _owner; }
        }

        /// <summary>能在本控件里显示未提交的 pre-edit —— 平台据此决定要不要回调 SetPreeditText。</summary>
        public override bool SupportsPreedit
        {
            get { return true; }
        }

        /// <summary>能提供光标周围的文本与选区。</summary>
        public override bool SupportsSurroundingText
        {
            get { return true; }
        }

        /// <summary>光标周围的文本。</summary>
        public override string SurroundingText
        {
            get { return _surroundingText; }
        }

        /// <summary>控件本地 DIP 下的插入符矩形（见文件头那条换算）。</summary>
        public override Rect CursorRectangle
        {
            get { return _cursorRectangle; }
        }

        /// <summary>选区。平台（Imm32 在 composition start 时）会写回。</summary>
        public override TextSelection Selection
        {
            get { return _selection; }
            set { _selection = value; }
        }

        /// <summary>平台推来的未提交串（pre-edit）。</summary>
        /// <param name="preeditText">组合串。</param>
        public override void SetPreeditText(string? preeditText)
        {
            SetPreeditText(preeditText, null);
        }

        /// <summary>平台推来的未提交串（pre-edit）。</summary>
        /// <param name="preeditText">组合串。</param>
        /// <param name="cursorPos">组合串内的插入符位置。</param>
        public override void SetPreeditText(string? preeditText, int? cursorPos)
        {
            _owner.OnPreeditText(preeditText ?? string.Empty, cursorPos);
        }

        /// <summary>换一帧后由控件调用：把插入符位置搬到客户端上，变了就通知框架更新候选窗位置。</summary>
        /// <param name="rect">控件本地 DIP 下的插入符矩形。</param>
        public void SetCursorRectangle(Rect rect)
        {
            if (Math.Abs(rect.X - _cursorRectangle.X) <= 0.001
                && Math.Abs(rect.Y - _cursorRectangle.Y) <= 0.001
                && Math.Abs(rect.Width - _cursorRectangle.Width) <= 0.001
                && Math.Abs(rect.Height - _cursorRectangle.Height) <= 0.001)
            {
                return;
            }

            _cursorRectangle = rect;
            RaiseCursorRectangleChanged();
        }

        /// <summary>把光标周围的文本同步到客户端上。</summary>
        /// <param name="text">文本。</param>
        public void SetSurroundingText(string text)
        {
            string value = text ?? string.Empty;
            if (string.Equals(_surroundingText, value, StringComparison.Ordinal)) return;
            _surroundingText = value;
            RaiseSurroundingTextChanged();
        }

        /// <summary>输入法状态复位（切换焦点元素时平台会要一次）。</summary>
        public void NotifyReset()
        {
            RequestReset();
        }
    }
}
