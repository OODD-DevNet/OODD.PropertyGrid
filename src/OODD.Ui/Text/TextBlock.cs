// 多行文本块：换行、测量、绘制。
//
// 自绘界面里"一段说明文字"是最常见的元素，它要处理三件事：
//   1. 换行——按词断行；单词本身比一行还长时按字符硬断（不硬断就是内容溢出）。
//   2. 测量——量出来的是逻辑尺寸，布局据此排版。
//   3. 绘制——每行一次绘制调用，内容稳定的串走引擎的缓存路径。
//
// 换行结果被缓存：内容、字号、最大宽度任一变化才重算。
// 文本块的换行在每帧都被重算的话，一屏几百个说明文字就是每帧几百次分词与测量。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Theme;

namespace OODD.Ui.Text
{
    /// <summary>多行文本块：换行、测量、绘制。</summary>
    public sealed class TextBlock
    {
        private readonly TextEngine _engine;
        private readonly List<string> _lines = new List<string>();
        private string _text = string.Empty;
        private float _fontSize = 14f;
        private float _maxWidth;
        private float _lineHeight;
        private int _version;
        private int _cachedVersion = -1;
        private float _cachedWidth = -1f;

        /// <summary>构造文本块。</summary>
        /// <param name="engine">文本引擎。</param>
        public TextBlock(TextEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        }

        /// <summary>文本内容。改动会让换行结果失效。</summary>
        public string Text
        {
            get { return _text; }
            set
            {
                string next = value ?? string.Empty;
                if (next == _text) return;
                _text = next;
                _version++;
            }
        }

        /// <summary>字号（逻辑单位）。</summary>
        public float FontSize
        {
            get { return _fontSize; }
            set
            {
                if (value <= 0f) return;
                if (Math.Abs(value - _fontSize) < 0.0001f) return;
                _fontSize = value;
                _version++;
            }
        }

        /// <summary>
        /// 最大行宽。0 表示不换行。
        /// </summary>
        public float MaxWidth
        {
            get { return _maxWidth; }
            set
            {
                if (Math.Abs(value - _maxWidth) < 0.0001f) return;
                _maxWidth = value < 0f ? 0f : value;
                _version++;
            }
        }

        /// <summary>对齐方式。</summary>
        public SKTextAlign Align { get; set; } = SKTextAlign.Left;

        /// <summary>
        /// 行距（逻辑单位）。0 表示按字体度量自动算。
        /// </summary>
        public float LineHeight
        {
            get { return _lineHeight; }
            set { _lineHeight = value < 0f ? 0f : value; }
        }

        /// <summary>换行后的各行。</summary>
        public IReadOnlyList<string> Lines
        {
            get
            {
                EnsureLines(_maxWidth);
                return _lines;
            }
        }

        /// <summary>行距的实际值。</summary>
        public float LineHeightPixels
        {
            get
            {
                if (_lineHeight > 0f) return _lineHeight;
                SKFont font = _engine.FontFor(_engine.BaseFace, _fontSize);
                SKFontMetrics metrics = font.Metrics;
                float height = -metrics.Ascent + metrics.Descent + metrics.Leading;
                if (height <= 0f) height = _fontSize * UiMetrics.LineHeightFactor;
                return height;
            }
        }

        /// <summary>
        /// 量算文本块的尺寸。
        /// </summary>
        /// <param name="maxWidth">最大行宽。0 表示用 <see cref="MaxWidth"/>。</param>
        public SKSize Measure(float maxWidth)
        {
            float width = maxWidth > 0f ? maxWidth : _maxWidth;
            EnsureLines(width);
            float widest = 0f;
            for (int i = 0; i < _lines.Count; i++)
            {
                float lineWidth = _engine.Measure(_lines[i], _fontSize);
                if (lineWidth > widest) widest = lineWidth;
            }
            return new SKSize(widest, _lines.Count * LineHeightPixels);
        }

        /// <summary>
        /// 绘制文本块。
        /// </summary>
        /// <param name="canvas">画布。</param>
        /// <param name="x">起始 x。对齐方式决定它是左边缘、右边缘还是中点。</param>
        /// <param name="baseline">第一行的基线 y。</param>
        /// <param name="paint">画笔。</param>
        /// <returns>最后一行的右边缘 x。</returns>
        public float Draw(SKCanvas canvas, float x, float baseline, SKPaint paint)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            EnsureLines(_maxWidth);

            float pen = x;
            float y = baseline;
            float step = LineHeightPixels;
            for (int i = 0; i < _lines.Count; i++)
            {
                pen = _engine.Draw(canvas, _lines[i], x, y, _fontSize, Align, paint);
                y += step;
            }
            return pen;
        }

        private void EnsureLines(float maxWidth)
        {
            if (_cachedVersion == _version && Math.Abs(_cachedWidth - maxWidth) < 0.0001f) return;

            _lines.Clear();
            if (_text.Length > 0)
            {
                int start = 0;
                while (true)
                {
                    int nl = _text.IndexOf('\n', start);
                    string paragraph = nl < 0 ? _text.Substring(start) : _text.Substring(start, nl - start);
                    if (paragraph.Length > 0 && paragraph[paragraph.Length - 1] == '\r')
                        paragraph = paragraph.Substring(0, paragraph.Length - 1);
                    WrapParagraph(paragraph, maxWidth);
                    if (nl < 0) break;
                    start = nl + 1;
                }
            }

            _cachedVersion = _version;
            _cachedWidth = maxWidth;
        }

        private void WrapParagraph(string paragraph, float maxWidth)
        {
            if (paragraph.Length == 0)
            {
                _lines.Add(string.Empty);
                return;
            }
            if (maxWidth <= 0f)
            {
                _lines.Add(paragraph);
                return;
            }

            int pos = 0;
            while (pos < paragraph.Length)
            {
                while (pos < paragraph.Length && paragraph[pos] == ' ') pos++;
                if (pos >= paragraph.Length) break;

                int firstEnd = NextWordEnd(paragraph, pos);
                string firstWord = paragraph.Substring(pos, firstEnd - pos);
                if (_engine.Measure(firstWord, _fontSize) > maxWidth)
                {
                    // 单词本身就比一行还宽：按字符硬断。不硬断就是内容溢出。
                    int fit = FitPrefix(paragraph, pos, firstEnd, maxWidth);
                    if (fit <= pos) fit = pos + 1;
                    _lines.Add(paragraph.Substring(pos, fit - pos));
                    pos = fit;
                    continue;
                }

                // 第一个词放得下，继续往后塞，塞不下就断行。
                int cursor = firstEnd;
                while (cursor < paragraph.Length)
                {
                    int nextEnd = NextWordEnd(paragraph, cursor);
                    if (nextEnd <= cursor) break;
                    string candidate = paragraph.Substring(pos, nextEnd - pos);
                    if (_engine.Measure(candidate, _fontSize) > maxWidth) break;
                    cursor = nextEnd;
                }

                _lines.Add(paragraph.Substring(pos, cursor - pos));
                pos = cursor;
            }
        }

        private static int NextWordEnd(string s, int from)
        {
            int i = from;
            while (i < s.Length && s[i] == ' ') i++;
            int start = i;
            while (i < s.Length && s[i] != ' ') i++;
            return i > start ? i : start;
        }

        private int FitPrefix(string s, int from, int to, float maxWidth)
        {
            int lo = from + 1;
            int hi = to;
            int best = from;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (_engine.Measure(s.Substring(from, mid - from), _fontSize) <= maxWidth)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return best;
        }
    }
}
