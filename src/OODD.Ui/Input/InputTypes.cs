// 归一化输入契约：七个宿主的指针/键盘/文本输入事件都翻译到这里，
// 探针共享层不认识任何具体框架的事件参数类型。
//
// 口径来自 OODD.CrossPrint 的 Input.cs（已实证可复用），并按属性编辑器的真实需求补了
// 字符输入与输入法组合区两路——那是 CrossPrint 没有的（它的画布从不接收文本）。

using System;

namespace OODD.Ui
{
    public enum PointerButton
    {
        None = 0,
        Primary = 1,
        Secondary = 2,
        Middle = 3,
    }

    /// <summary>
    /// 指针事件。坐标一律是 96dpi 逻辑坐标（宿主在接入处完成一次换算），
    /// Dpi 字段保留是为了让探针能断言"换算只做了一次"，而不是在共享层里再乘一遍。
    /// </summary>
    public readonly struct PointerPoint
    {
        public PointerPoint(float x, float y, double dpi, PointerButton button = PointerButton.None)
        {
            X = x;
            Y = y;
            Dpi = dpi;
            Button = button;
        }

        public float X { get; }
        public float Y { get; }
        public double Dpi { get; }
        public PointerButton Button { get; }
    }

    /// <summary>
    /// 功能键与修饰键。刻意不承载可输入字符——字符走 <see cref="TextInputEvent"/>，
    /// 因为中文输入法产生的是一串字符而不是按键，把两者混在一个通道里是做自绘文本框最常见的错。
    /// </summary>
    public enum KeyAction
    {
        None = 0,
        Left,
        Right,
        Up,
        Down,
        Home,
        End,
        Enter,
        Escape,
        Tab,
        Backspace,
        Delete,
        PageUp,
        PageDown,
    }

    public readonly struct KeyInfo
    {
        public KeyInfo(KeyAction action, bool shift = false, bool control = false, bool alt = false)
        {
            Action = action;
            Shift = shift;
            Control = control;
            Alt = alt;
        }

        public KeyAction Action { get; }
        public bool Shift { get; }
        public bool Control { get; }
        public bool Alt { get; }
    }

    /// <summary>可直接落盘的字符输入（无输入法参与，或输入法已提交后的纯文本追加）。</summary>
    public readonly struct TextInputEvent
    {
        public TextInputEvent(string text)
        {
            Text = text ?? string.Empty;
        }

        public string Text { get; }
    }

    /// <summary>
    /// 输入法组合区（pre-edit）变化。Composing 为空表示组合结束。
    /// 宿主拿不到这一路时必须能明确报告"本平台无组合区"，而不是静默降级成只在提交时刷新。
    /// </summary>
    public readonly struct TextCompositionEvent
    {
        public TextCompositionEvent(string composing, int start, int length)
        {
            Composing = composing ?? string.Empty;
            Start = start;
            Length = length;
        }

        public string Composing { get; }
        public int Start { get; }
        public int Length { get; }

        public bool IsEmpty { get { return Composing.Length == 0; } }
    }

    /// <summary>输入法桥的三种工作方式，探针用它做正/负对照。</summary>
    public enum TextInputBridgeMode
    {
        /// <summary>负对照：桥关掉。英文仍能输入，中文必须打不出来——这条不成立说明探针没有区分度。</summary>
        Disabled = 0,

        /// <summary>隐藏原生编辑控件代理：候选窗跟随那个元素的边界。WPF / WinUI / Uno / MAUI / Eto 走这条。</summary>
        HiddenNativeProxy = 1,

        /// <summary>平台原生输入法接口：WinForms 的 IMM32、Avalonia 的 TextInputMethodClient 走这条。</summary>
        PlatformNative = 2,
    }
}
