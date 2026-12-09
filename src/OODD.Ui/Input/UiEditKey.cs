// "进入编辑"这个按键在归一化输入里的落点。
//
// 契约的 KeyAction 枚举里没有 F2（也没有 Space）：它只列了方向、编辑、导航那几类。
// 而 None 在归一化输入里不承担别的语义（它只是"没有动作"），所以内核用它承载"编辑键"。
//
// 宿主若能直接识别 F2（各框架都有 Key.F2），更稳的做法是绕过归一化输入，
// 直接调编辑器的 BeginEdit()——那样连"谁把 F2 归一化成 None"这件事都不必约定。

namespace OODD.Ui.Input
{
    /// <summary>归一化输入里的"进入编辑"键。</summary>
    public static class UiEditKey
    {
        /// <summary>进入编辑的归一化按键。</summary>
        public const KeyAction Action = KeyAction.None;
    }
}
