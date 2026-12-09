// 修饰键状态：七个宿主对"当前按着哪些修饰键"的投递口径并不一致
// （有的只在组合键事件里给标志，有的单独派发修饰键本身），
// 所以内核只认这一个结构，不让控件各自去猜。

using System;

namespace OODD.Ui.Input
{
    /// <summary>统一的修饰键状态快照。</summary>
    public readonly struct UiModifiers
    {
        /// <summary>构造一份修饰键状态。</summary>
        public UiModifiers(bool shift, bool control, bool alt)
        {
            Shift = shift;
            Control = control;
            Alt = alt;
        }

        /// <summary>Shift 是否按下。</summary>
        public bool Shift { get; }

        /// <summary>Ctrl（macOS 上宿主应当已归一到 Control）是否按下。</summary>
        public bool Control { get; }

        /// <summary>Alt（Option）是否按下。</summary>
        public bool Alt { get; }

        /// <summary>三个修饰键都没按。</summary>
        public bool None
        {
            get { return !Shift && !Control && !Alt; }
        }

        /// <summary>从一次按键事件取修饰键状态。宿主把状态带在事件里，内核不再猜。</summary>
        public static UiModifiers FromKey(KeyInfo key)
        {
            return new UiModifiers(key.Shift, key.Control, key.Alt);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            if (None) return "none";
            string s = string.Empty;
            if (Shift) s += "shift ";
            if (Control) s += "ctrl ";
            if (Alt) s += "alt ";
            return s.TrimEnd();
        }
    }
}
