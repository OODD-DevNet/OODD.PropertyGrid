// 输入法组合区的绘制辅助。
//
// 组合区（pre-edit）是自绘文本框最容易画错的一段：
//   · 组合串要画在已提交文本之后，带一条下划线；
//   · 组合期间光标落在**组合串内部**（跟着组合串自己的插入符走），
//     不是落在组合串末尾，更不是留在已提交文本末尾。
// 光标位置错了，用户就不知道自己改的是哪一段字——拼音输入时这是最要命的一处。
//
// 所以这里把三件事绑在一起返回：组合串左边缘、组合串右边缘、组合区光标 x。
// 三者由同一套度量算出，绘制与命中测试从同一处反推，不会各算各的错位。

using System;
using SkiaSharp;

namespace OODD.Ui.Text
{
    /// <summary>输入法组合区的绘制辅助。</summary>
    public sealed class CompositionRenderer
    {
        private readonly TextEngine _engine;

        /// <summary>构造组合区绘制器。</summary>
        /// <param name="engine">文本引擎。</param>
        public CompositionRenderer(TextEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        }

        /// <summary>
        /// 下划线相对基线的下沉量（逻辑单位）。
        /// </summary>
        public float UnderlineDrop { get; set; } = 3f;

        /// <summary>已提交文本之后紧接的位置。组合串从这里开始画。</summary>
        /// <param name="committed">已提交文本。</param>
        /// <param name="originX">已提交文本的绘制原点。</param>
        /// <param name="fontSize">字号。</param>
        public float CompositionLeft(string committed, float originX, float fontSize)
        {
            string text = committed ?? string.Empty;
            return originX + _engine.OffsetAtIndex(text, text.Length, fontSize);
        }

        /// <summary>
        /// 组合区光标的 x。组合期间它落在组合串内部。
        /// </summary>
        /// <param name="committed">已提交文本。</param>
        /// <param name="composing">组合串（未提交）。</param>
        /// <param name="composingCaret">组合串内的插入符位置。</param>
        /// <param name="originX">已提交文本的绘制原点。</param>
        /// <param name="fontSize">字号。</param>
        public float CaretX(string committed, string composing, int composingCaret, float originX, float fontSize)
        {
            string buffer = committed ?? string.Empty;
            string preedit = composing ?? string.Empty;
            float x = originX + _engine.OffsetAtIndex(buffer, buffer.Length, fontSize);
            if (preedit.Length > 0)
            {
                int caret = composingCaret;
                if (caret < 0) caret = 0;
                if (caret > preedit.Length) caret = preedit.Length;
                x += _engine.OffsetAtIndex(preedit, caret, fontSize);
            }
            return x;
        }

        /// <summary>
        /// 画已提交文本 + 组合串 + 组合串下划线。
        /// </summary>
        /// <param name="canvas">画布。</param>
        /// <param name="committed">已提交文本。</param>
        /// <param name="composing">组合串（未提交）。</param>
        /// <param name="originX">已提交文本的绘制原点。</param>
        /// <param name="baseline">基线 y。</param>
        /// <param name="fontSize">字号。</param>
        /// <param name="textPaint">文本画笔。</param>
        /// <param name="underlinePaint">下划线画笔。</param>
        /// <returns>组合串右边缘的 x；没有组合串时是已提交文本的右边缘。</returns>
        public float Draw(SKCanvas canvas, string committed, string composing, float originX, float baseline,
                          float fontSize, SKPaint textPaint, SKPaint underlinePaint)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            if (textPaint == null) throw new ArgumentNullException(nameof(textPaint));

            string buffer = committed ?? string.Empty;
            string preedit = composing ?? string.Empty;

            float pen = _engine.Draw(canvas, buffer, originX, baseline, fontSize, SKTextAlign.Left, textPaint);
            if (preedit.Length == 0) return pen;

            float compositionLeft = pen;
            pen = _engine.Draw(canvas, preedit, compositionLeft, baseline, fontSize, SKTextAlign.Left, textPaint);

            if (underlinePaint != null)
            {
                float y = baseline + UnderlineDrop;
                canvas.DrawLine(compositionLeft, y, pen, y, underlinePaint);
            }
            return pen;
        }
    }
}
