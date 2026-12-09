// 插入符闪烁：内核里唯一常驻的动画。
//
// 它是"空闲停表"的判据本体：有焦点时插入符在闪 → 一直要帧；
// 失焦且没有别的待办动画 → 没有任何东西要求下一帧 → 宿主停表。
//
// 周期常量定在这里，但它的值不该被别处记住：
// tests/OODD.Ui.Tests/Frame 里那条断言是现场量出来的（推进时钟、记翻转时刻、算间隔），
// 量出来的值必须回到 PeriodMs，差得超过一个推进步长就判失败。

using System;
using SkiaSharp;

namespace OODD.Ui.Frame
{
    /// <summary>插入符闪烁动画。</summary>
    public sealed class UiCaretBlink : IUiAnimation
    {
        /// <summary>
        /// 插入符可见态翻转的间隔（毫秒）。
        /// 一个完整的"亮—灭"周期是它的两倍。
        /// </summary>
        internal const double DefaultPeriodMs = 1060d;

        private double _periodMs = DefaultPeriodMs;
        private double _phaseMs;
        private bool _caretVisible = true;
        private int _toggleCount;

        /// <summary>翻转间隔（毫秒）。改这个值即刻生效，下一次推进就按新周期走。</summary>
        public double PeriodMs
        {
            get { return _periodMs; }
            set { _periodMs = value > 0d ? value : DefaultPeriodMs; }
        }

        /// <summary>插入符当前是否可见。</summary>
        public bool CaretVisible
        {
            get { return _caretVisible; }
        }

        /// <summary>当前相位在周期内的位置（毫秒）。</summary>
        public double PhaseMs
        {
            get { return _phaseMs; }
        }

        /// <summary>累计翻转次数。用来在测试里量周期，不用去数时钟的推进次数。</summary>
        public int ToggleCount
        {
            get { return _toggleCount; }
        }

        /// <summary>
        /// 变化对应的脏区（设备像素）。默认 <see cref="SKRectI.Empty"/>，即整面重绘——
        /// 插入符在哪儿由控件自己知道，内核不该替它猜。
        /// 控件若能给出确切范围，填上它，宿主就只重画那一小块。
        /// </summary>
        public SKRectI DirtyRect { get; set; }

        /// <summary>
        /// 推进一帧。相位越过一个周期就翻转可见态。
        /// </summary>
        /// <param name="elapsedMs">距上次推进经过的毫秒数。</param>
        /// <returns>可见态是否翻转了。</returns>
        public bool Tick(double elapsedMs)
        {
            if (elapsedMs < 0d) elapsedMs = 0d;
            _phaseMs += elapsedMs;
            if (_phaseMs < _periodMs) return false;

            // 一次推进可能跨过好几个周期（例如宿主卡了 3 秒），一次只翻一次，
            // 否则可见态会被推进次数而不是时间决定。
            _phaseMs -= _periodMs;
            if (_phaseMs >= _periodMs) _phaseMs = 0d;

            _caretVisible = !_caretVisible;
            _toggleCount++;
            return true;
        }
    }
}
