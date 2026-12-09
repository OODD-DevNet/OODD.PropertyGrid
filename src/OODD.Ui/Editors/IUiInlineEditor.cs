// 行内编辑器契约。
//
// 为什么要有它：网格原先按 `as TextEditor` 分发键盘与文本输入，
// 那样只能接住派生自 TextEditor 的编辑器。点、尺寸、区间这类多字段编辑器
// 要自己管行/列插入符、IME 与焦点，不该被迫继承文本编辑器的实现细节；
// 反过来，宿主塞进来的原生包装控件更不可能是 TextEditor 的子类。
//
// 契约只说"你是一个能就地编辑的格位"：
//   · 处于什么编辑态；
//   · 怎么进入、怎么提交、怎么取消；
//   · 接哪三路输入（功能键、指针、文本与输入法）。
// 网格据此分发，不再关心编辑器是哪一族。

using OODD.Ui.Input;

namespace OODD.Ui.Editors
{
    /// <summary>行内编辑器：编辑态 + 三个输入接口。</summary>
    public interface IUiInlineEditor : IUiKeyHandler, IUiPointerHandler, IUiTextInputHandler
    {
        /// <summary>是否处于编辑态。未编辑态的按键归网格管（行导航、展开折叠）。</summary>
        bool IsEditing { get; }

        /// <summary>进入编辑态。</summary>
        void BeginEdit();

        /// <summary>
        /// 提交当前编辑。返回 true 表示提交动作被处理。
        /// 提交要走脏值闸门：缓冲区与上次提交值相同就不发写回事件。
        /// </summary>
        bool CommitEdit();

        /// <summary>
        /// 取消当前编辑，缓冲区回到上次提交值，不发写回事件。
        /// 返回 true 表示取消动作被处理。
        /// </summary>
        bool CancelEdit();
    }
}
