// 输入腿的控件侧扩展点。
//
// 为什么是接口而不是基类：属性网格里既有内核自绘的编辑器，也有宿主塞进来的原生包装控件，
// 后者不能为了接输入去继承内核的类型。接口扩展让控件保持自由，也让内核只认能力不认控件。

using System;
using SkiaSharp;

namespace OODD.Ui.Input
{
    /// <summary>能处理功能键的控件。</summary>
    public interface IUiKeyHandler
    {
        /// <summary>处理一次按键。返回 true 表示已消费，内核不再往下派发。</summary>
        bool OnKey(KeyInfo key);
    }

    /// <summary>能处理指针的控件。</summary>
    public interface IUiPointerHandler
    {
        /// <summary>指针按下。控件若要拖动，应当在此请求捕获（内核在派发前已把捕获给它）。</summary>
        bool OnPointerDown(PointerPoint point);

        /// <summary>指针移动。捕获期间只会送到捕获者身上。</summary>
        bool OnPointerMove(PointerPoint point);

        /// <summary>指针抬起。</summary>
        bool OnPointerUp(PointerPoint point);

        /// <summary>
        /// 捕获丢失：宿主失焦、窗口隐藏、宿主自己撤销了捕获。
        /// 控件必须在这里回滚未决操作（放弃这次拖动），不能留下半截状态。
        /// </summary>
        void OnPointerCaptureLost();
    }

    /// <summary>
    /// 指针离开某控件（移到别的控件或控件之外）时的通知。
    ///
    /// 与 <see cref="IUiPointerHandler.OnPointerMove"/> 分开：悬停高亮这类状态需要"离开后清掉"，
    /// 但绝大多数控件不在乎，所以做成可选接口，内核只在实现了它的控件上调用，不强制所有
    /// <see cref="IUiPointerHandler"/> 实现者都写一个空方法。
    /// </summary>
    public interface IUiPointerLeave
    {
        /// <summary>指针不再位于本控件（及其子节点）之上。应当清掉悬停态等临时高亮。</summary>
        void OnPointerLeave();
    }

    /// <summary>能消费滚轮的控件。</summary>
    public interface IUiWheelHandler
    {
        /// <summary>
        /// 消费滚轮。参数是逻辑单位下的滚轮增量与位置。
        /// 返回 false 表示不消费，内核继续向父级派发。
        /// </summary>
        bool OnWheel(float delta, SKPoint point);
    }

    /// <summary>能接收文本与输入法组合的控件。</summary>
    public interface IUiTextInputHandler
    {
        /// <summary>无输入法参与的字符输入（或输入法提交后的正文）。</summary>
        bool OnTextInput(string text);

        /// <summary>输入法组合区（pre-edit）变化。composing 为空表示组合结束。</summary>
        bool OnComposition(string composing, int start, int length);

        /// <summary>输入法组合结束并提交。</summary>
        bool OnCompositionCompleted(string text);
    }

    /// <summary>
    /// 能报出自己插入符位置的控件。
    ///
    /// 为什么要有这条：宿主要把原生候选窗（或隐藏 IME 代理）摆到插入符上，
    /// 而只有正在编辑的那个控件知道组合串画到了哪儿。内核不产这个矩形，
    /// 七条腿就只能各自按几何反推——滚动偏移与 DPI 各算一遍，迟早推出七个位置。
    /// </summary>
    public interface IUiCaretRectProvider
    {
        /// <summary>
        /// 插入符矩形（**内容坐标**，逻辑单位；没滚动进视口的原始坐标）。
        /// 没有可显示的插入符时返回 <see cref="SKRect.Empty"/>。
        /// </summary>
        SKRect CaretLogicalRect { get; }
    }
}
