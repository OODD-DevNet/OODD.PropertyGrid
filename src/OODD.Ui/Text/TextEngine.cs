// 文本引擎：整形 + 字体回退 + 度量缓存 + 命中测试 + 对齐。
//
// 三条来自实测的硬口径（见 docs/02-Phase0-探针记录与结论.md 第三节）：
//   1. SKShaper.Result.Points 是绝对笔位，不是 advance。这里只取 Result.Width 做整段度量，
//      逐字形定位交给 canvas.DrawShapedText，绝不自己累加 Points——累加会把一行推开约 6 倍。
//   2. SKPaint 上已无 AntiAlias，抗锯齿属于 SKFont.Edging。
//   3. 单个 SKShaper 不会做跨字体回退，汉字用 Segoe UI 的 shaper 出来是豆腐块，
//      所以必须先按码位分脚本段，每段用自己的 typeface 与 shaper。
//
// 对齐口径（SkiaSharp 自己不处理，属性编辑器必须要）：
//   整形后的 Width 含尾部空白，直接拿去做右对齐会让"看起来的"右边缘随尾空格漂移。
//   所以度量分两个：Pure（推进之和，插入符/命中测试用）与 Pure-尾部空白（可视右边缘，对齐用）。
//   两者在正常文本上相等，只有尾空格不同时才分开——harness 里那条对齐断言就是量这个。
//
// 一条热路径纪律：段表由调用方持有。度量缓存的命中与否会改变调用深度，
// 引擎内部若共用一张段表，"边枚举边量宽度"就是 Collection was modified（探针真踩过）。

using System;
using System.Collections.Generic;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace OODD.Ui
{
    /// <summary>一段同一字体内的文本。</summary>
    public struct TextRun
    {
        public TextRun(SKTypeface face, int start, int length)
        {
            Typeface = face;
            Start = start;
            Length = length;
        }

        public SKTypeface Typeface { get; }
        public int Start { get; }
        public int Length { get; }

        /// <summary>整串还在手上时用它切出本段；单段文本请直接复用原串，别白拷一份。</summary>
        public string Text(string full) { return full.Substring(Start, Length); }
    }

    public sealed class TextEngine : IDisposable
    {
        private readonly SKFontManager _manager;
        private readonly SKTypeface _base;
        private readonly Dictionary<int, SKTypeface> _faceByCodepoint = new Dictionary<int, SKTypeface>();
        private readonly Dictionary<SKTypeface, SKShaper> _shapers = new Dictionary<SKTypeface, SKShaper>();
        private readonly Dictionary<SKTypeface, SKFont> _fontCache = new Dictionary<SKTypeface, SKFont>();
        private readonly List<TextRun> _measureRuns = new List<TextRun>();
        private readonly List<TextRun> _drawRuns = new List<TextRun>();

        // 绘制结果缓存：一条串只整形一次，之后每帧重放 blob。
        // 这不是微优化，是探针量出来的口径——canvas.DrawShapedText 每次调用内部都重新整形并造 blob，
        // 实测 2536 B/串；一帧 50 多条文本就是 133KB，静止界面上光靠插入符就能把 GC 抖起来。
        // 缓存 blob 后同一串的重绘分配实测为 0 B，且像素与 DrawShapedText 完全一致（见 docs/02）。
        private readonly Dictionary<int, Dictionary<string, DrawnRun[]>> _drawCache
            = new Dictionary<int, Dictionary<string, DrawnRun[]>>();
        private int _drawCacheEntries;

        /// <summary>绘制缓存命中率。每帧变动的文本（帧号、滚动值）必然未命中，靠这两个计数器指名。</summary>
        public int DrawCacheHits { get; private set; }
        public int DrawCacheMisses { get; private set; }
        public int DrawCacheEntries { get { return _drawCacheEntries; } }

        // 缓存按字号分桶，桶里的键就是文本本身。用 "字号|长度|文本" 拼一个复合键的话，
        // 每次命中都要先分配一个键串——静止界面每帧几十次度量，那是纯白扔。
        private readonly Dictionary<int, Dictionary<string, TextWidths>> _widthCache
            = new Dictionary<int, Dictionary<string, TextWidths>>();
        private int _widthCacheEntries;
        private bool _disposed;

        /// <summary>绘制缓存的字形数上限。超出即整体清空并释放，避免无界增长。</summary>
        public int DrawCacheCapacity { get; set; }

        public TextEngine(string baseFamily = "Segoe UI")
        {
            _manager = SKFontManager.Default ?? throw new InvalidOperationException("libSkiaSharp 未加载：SKFontManager.Default 为 null");
            _base = SKTypeface.FromFamilyName(baseFamily) ?? SKTypeface.Default
                   ?? throw new InvalidOperationException("没有任何可用字体");
            _faceByCodepoint[0] = _base;   // 用 key 0 占位记录基准字体，避免为 null 建分支
            FaceCacheCapacity = 2048;
            DrawCacheCapacity = 4096;
        }

        public SKTypeface BaseFace { get { return _base; } }

        /// <summary>码位→字体的缓存上限。超出即整体清空，避免无界增长。</summary>
        public int FaceCacheCapacity { get; set; }

        /// <summary>face 缓存整体清空的次数。与 DrawCacheEvictions 同族：没有它，"淘汰真的发生过"就只是一句注释。</summary>
        public int FaceCacheEvictions { get; private set; }

        /// <summary>face 缓存当前条目数。淘汰后应回到容量以内。</summary>
        public int FaceCacheEntries { get { return _faceByCodepoint.Count; } }

        public int MeasurementCacheHits { get; private set; }
        public int MeasurementCacheMisses { get; private set; }
        public int MeasurementCacheEntries { get { return _widthCacheEntries; } }

        /// <summary>该码位应由哪个字体画。Latin 与 CJK 混排时这是能不能出字的关键。</summary>
        public SKTypeface FaceFor(int codepoint)
        {
            SKTypeface? cached;
            if (_faceByCodepoint.TryGetValue(codepoint, out cached) && cached != null) return cached;

            // 只用已实证的 API：MatchCharacter 返回该码位最合适的字体，拉丁文上通常就是基准字体本身。
            // 不用 ContainsGlyph 之类未验证的接口，探针的每个 API 调用都得是能编译过的。
            SKTypeface face = _manager.MatchCharacter(codepoint) ?? _base;

            if (_faceByCodepoint.Count >= FaceCacheCapacity)
            {
                _faceByCodepoint.Clear();
                FaceCacheEvictions++;
            }
            _faceByCodepoint[codepoint] = face;
            return face;
        }

        /// <summary>
        /// 按字体边界把文本切段，段表填进调用方给的列表。
        /// 代理对按一个码位处理，不能逐 UTF-16 单元切。
        /// </summary>
        public void SplitRuns(string text, List<TextRun> into)
        {
            into.Clear();
            if (string.IsNullOrEmpty(text)) return;

            SKTypeface? current = null;
            int runStart = 0;
            for (int i = 0; i < text.Length; )
            {
                int cp;
                int step;
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    step = 2;
                }
                else
                {
                    cp = text[i];
                    step = 1;
                }

                SKTypeface face = FaceFor(cp);
                if (current == null) { current = face; runStart = i; }
                else if (!ReferenceEquals(face, current))
                {
                    into.Add(new TextRun(current, runStart, i - runStart));
                    current = face;
                    runStart = i;
                }

                i += step;
            }
            if (current != null) into.Add(new TextRun(current, runStart, text.Length - runStart));
        }

        public SKShaper ShaperFor(SKTypeface face)
        {
            SKShaper? shaper;
            if (_shapers.TryGetValue(face, out shaper) && shaper != null) return shaper;
            shaper = new SKShaper(face);
            _shapers[face] = shaper;
            return shaper;
        }

        /// <summary>
        /// 每个字体一个常驻 SKFont，只改 Size。
        /// 逐次 new 的话，静止界面的每一帧都会造出几十个带原生句柄的对象——800 行属性表上就是 GC 抖动加句柄 churn。
        /// 返回的对象由本引擎持有：只许在这一句绘制里用，不许存字段、不许 Dispose。
        /// </summary>
        public SKFont FontFor(SKTypeface face, float fontSize)
        {
            SKFont? cached;
            if (!_fontCache.TryGetValue(face, out cached) || cached == null)
            {
                cached = new SKFont(face, fontSize);
                cached.Edging = SKFontEdging.Antialias;
                _fontCache[face] = cached;
                return cached;
            }
            if (Math.Abs(cached.Size - fontSize) > 0.0001f) cached.Size = fontSize;
            return cached;
        }

        private struct TextWidths
        {
            /// <summary>所有字形的推进宽度之和（含尾部空白）——插入符定位与命中测试用这个口径。</summary>
            public float Pure;
            /// <summary>尾部空白码位的推进宽度。右对齐时整段文本要往回挪这么多。</summary>
            public float TrailingWhitespace;
        }

        /// <summary>整段文本的整形宽度（含尾部空白）。走缓存：文本框每次按键都要量一次前缀。</summary>
        public float Measure(string text, float fontSize)
        {
            return WidthsOf(text, fontSize).Pure;
        }

        private TextWidths WidthsOf(string text, float fontSize)
        {
            TextWidths zero = new TextWidths();
            if (string.IsNullOrEmpty(text)) return zero;

            // 字号量化成整数桶键：12.5 与 12.51 不能共用一套宽度，0.001px 的分辨率够用了
            int sizeKey = (int)(fontSize * 1000f + 0.5f);
            Dictionary<string, TextWidths>? found;
            Dictionary<string, TextWidths> bucket;
            if (_widthCache.TryGetValue(sizeKey, out found) && found != null) bucket = found;
            else
            {
                bucket = new Dictionary<string, TextWidths>();
                _widthCache[sizeKey] = bucket;
            }

            TextWidths hit;
            if (bucket.TryGetValue(text, out hit))
            {
                MeasurementCacheHits++;
                return hit;
            }
            MeasurementCacheMisses++;

            float pure = 0f;
            SplitRuns(text, _measureRuns);
            for (int i = 0; i < _measureRuns.Count; i++)
            {
                TextRun run = _measureRuns[i];
                // 只取 Width：Result.Points 是绝对笔位，跨 run 累加会重复计入起点，只有 Width 可加
                pure += ShaperFor(run.Typeface).Shape(run.Text(text), FontFor(run.Typeface, fontSize)).Width;
            }

            // 尾部空白逐码位量出来：Shaper 把它折进了 Width，而它不该占用对齐后的可视宽度
            float trailing = 0f;
            int end = text.Length;
            while (end > 0 && IsTrailingSpace(text[end - 1]))
            {
                char c = text[end - 1];
                string piece = c.ToString();
                SKTypeface face = FaceFor(c);
                trailing += ShaperFor(face).Shape(piece, FontFor(face, fontSize)).Width;
                end--;
            }

            TextWidths result = new TextWidths { Pure = pure, TrailingWhitespace = trailing };
            if (_widthCacheEntries > 40000)
            {
                _widthCache.Clear();
                _widthCacheEntries = 0;
            }
            bucket[text] = result;
            _widthCacheEntries++;
            return result;
        }

        /// <summary>
        /// 尾部空白集合：逐码位显式列出，不用 char.IsWhiteSpace——表意空格 U+3000 是有宽度的真空白，
        /// 属性名里会出现；而控制字符不该混进单元格，列清楚比交给 IsWhiteSpace 更好审。
        /// 码位一律写成数字：把这些字符按字面贴进源码等于埋一批看不见的 bug（本项目踩过）。
        /// </summary>
        private static bool IsTrailingSpace(char c)
        {
            switch (c)
            {
                case (char)0x09:
                case (char)0x0A:
                case (char)0x0B:
                case (char)0x0C:
                case (char)0x0D:
                case (char)0x20:
                case (char)0x85:
                case (char)0xA0:
                case (char)0x1680:
                case (char)0x180E:
                case (char)0x2000:
                case (char)0x2001:
                case (char)0x2002:
                case (char)0x2003:
                case (char)0x2004:
                case (char)0x2005:
                case (char)0x2006:
                case (char)0x2007:
                case (char)0x2008:
                case (char)0x2009:
                case (char)0x200A:
                case (char)0x2028:
                case (char)0x2029:
                case (char)0x202F:
                case (char)0x205F:
                case (char)0x3000:
                case (char)0xFEFF:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>可视右边缘宽度：右对齐用它摆起点。</summary>
        public float VisibleWidth(string text, float fontSize, SKTextAlign align)
        {
            TextWidths w = WidthsOf(text, fontSize);
            return align == SKTextAlign.Right ? w.Pure - w.TrailingWhitespace : w.Pure;
        }

        /// <summary>
        /// 对齐后文本的实际绘制原点。左对齐就是 x 本身；右对齐从 x 往回退可视宽度（尾部空白不计入）；
        /// 居中从 x 往回退一半推进宽度。
        /// 这是唯一的口径出处：绘制、选区底色、插入符、点击定位全部要从它反推，各算各的就会错位。
        /// </summary>
        public float OriginFor(string text, float x, float fontSize, SKTextAlign align)
        {
            switch (align)
            {
                case SKTextAlign.Right: return x - VisibleWidth(text, fontSize, align);
                case SKTextAlign.Center: return x - Measure(text, fontSize) / 2f;
                default: return x;
            }
        }

        /// <summary>画一段文本（左对齐）。返回画完后的 x，便于连续排多个片段。</summary>
        public float Draw(SKCanvas canvas, string text, float x, float y, float fontSize, SKPaint paint)
        {
            return Draw(canvas, text, x, y, fontSize, SKTextAlign.Left, paint);
        }

        /// <summary>
        /// 画一段文本。align 为 Right 时 x 当作右边缘，为 Center 时 x 是中点；
        /// 返回画完后的 x（最右推进位，不是对齐边缘）。
        /// 点击定位请用 <see cref="OriginFor"/> 反推，别依赖返回值。
        /// 于是 "1280x720 " 与 "1280x720" 右对齐后墨迹右边缘重合——数值列就靠这个。
        /// 插入符位置仍走 <see cref="OffsetAtIndex"/>，那里是与对齐无关的纯推进口径。
        /// </summary>
        public float Draw(SKCanvas canvas, string text, float x, float y, float fontSize, SKTextAlign align, SKPaint paint)
        {
            LastOriginX = OriginFor(text, x, fontSize, align);
            if (string.IsNullOrEmpty(text)) return LastOriginX;

            float pen = LastOriginX;
            // 段表与 blob 都来自缓存：这一轮绘制里不再调用 Measure，
            // 因为 Measure 会重进 SplitRuns 把 _measureRuns 换掉，边枚举边量宽度就是 Collection was modified。
            DrawnRun[] runs = DrawnRunsOf(text, fontSize);
            for (int i = 0; i < runs.Length; i++)
            {
                canvas.DrawText(runs[i].Blob, pen, y, paint);
                pen += runs[i].Advance;
            }
            return pen;
        }

        private struct DrawnRun
        {
            public SKTextBlob Blob;
            /// <summary>本段的推进宽度，画下一段时笔位就往右这么多。</summary>
            public float Advance;
        }

        /// <summary>
        /// 逐帧都在变的文本（帧号、时钟、进度）走这条：整形、出字、当场释放 blob，不进缓存。
        /// 缓存的键是内容，把每分钟换 60 次的串灌进去，等于每分钟造几千条永不复用的条目，
        /// 既把容量撑到淘汰，又把命中率冲成噪声。
        /// 代价实测约 1.5KB/串（blob 路径未命中单价），所以只给状态栏用；表格行必须走 <see cref="Draw(SKCanvas, string, float, float, float, SKPaint)"/>。
        /// </summary>
        public float DrawTransient(SKCanvas canvas, string text, float x, float y, float fontSize, SKPaint paint)
        {
            LastOriginX = x;
            if (string.IsNullOrEmpty(text)) return x;

            float pen = x;
            SplitRuns(text, _drawRuns);
            for (int i = 0; i < _drawRuns.Count; i++)
            {
                TextRun run = _drawRuns[i];
                string piece = run.Length == text.Length ? text : run.Text(text);
                SKShaper.Result r = ShaperFor(run.Typeface).Shape(piece, 0f, 0f, FontFor(run.Typeface, fontSize));
                SKTextBlob blob = BlobOf(r, run.Typeface, fontSize);
                canvas.DrawText(blob, pen, y, paint);
                // 画完即释放在这里是安全的：DrawText 是同步进表面的，返回后 blob 不再被任何人持有。
                // （反例是缓存淘汰时释放还在用的对象——那条路径见 EvictDrawCache 的注释。）
                blob.Dispose();
                pen += r.Width;
            }
            LastOriginX = pen;
            return pen;
        }

        /// <summary>
        /// 一条串在某字号下的常驻绘制结果：每个脚本段一个 blob。首次见到才整形，之后每帧只重放。
        /// 淘汰在取用之前、不在取用之后——刚造出来的 blob 若被同一次调用清掉，返回的就是已释放对象。
        /// </summary>
        private DrawnRun[] DrawnRunsOf(string text, float fontSize)
        {
            int sizeKey = (int)(fontSize * 1000f + 0.5f);
            Dictionary<string, DrawnRun[]>? found;
            Dictionary<string, DrawnRun[]> bucket;
            if (_drawCache.TryGetValue(sizeKey, out found) && found != null) bucket = found;
            else
            {
                bucket = new Dictionary<string, DrawnRun[]>();
                _drawCache[sizeKey] = bucket;
            }

            DrawnRun[]? cached;
            if (bucket.TryGetValue(text, out cached) && cached != null)
            {
                DrawCacheHits++;
                return cached;
            }
            DrawCacheMisses++;

            if (_drawCacheEntries >= DrawCacheCapacity) EvictDrawCache();

            SplitRuns(text, _drawRuns);
            DrawnRun[] runs = new DrawnRun[_drawRuns.Count];
            for (int i = 0; i < runs.Length; i++)
            {
                TextRun run = _drawRuns[i];
                // 单段（纯拉丁或纯中文，占绝大多数）直接复用原串，省掉一次整串拷贝
                string piece = run.Length == text.Length ? text : run.Text(text);
                SKShaper.Result r = ShaperFor(run.Typeface).Shape(piece, 0f, 0f, FontFor(run.Typeface, fontSize));
                runs[i].Blob = BlobOf(r, run.Typeface, fontSize);
                runs[i].Advance = r.Width;
            }
            bucket[text] = runs;
            _drawCacheEntries += runs.Length;
            return runs;
        }

        /// <summary>
        /// 把一次整形结果封成常驻 blob。
        /// 三条实测口径：Result.Codepoints 是字形号而不是 Unicode 码位；Skia 的 SkGlyphID 是 16 位
        /// （直接按 32 位喂会错位成另一副字形）；点位是相对原点的绝对笔位，所以绘制时由 DrawText 负责平移。
        /// 走 ReadOnlySpan&lt;byte&gt; + GlyphId 那条重载，不必开 unsafe。
        /// </summary>
        private SKTextBlob BlobOf(SKShaper.Result r, SKTypeface face, float fontSize)
        {
            uint[] codepoints = r.Codepoints;
            ushort[] glyphs = new ushort[codepoints.Length];
            for (int i = 0; i < glyphs.Length; i++) glyphs[i] = (ushort)codepoints[i];
            // FontFor 返回的是常驻可改对象：必须在造 blob 之前最后一次设定字号
            SKFont font = FontFor(face, fontSize);
            SKTextBlob? blob = SKTextBlob.CreatePositioned(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(glyphs.AsSpan()),
                SKTextEncoding.GlyphId, font, r.Points);
            // 原生接口在 netstandard2.0 的标注里是可空的；造不出 blob 必须炸在这里，
            // 不能把 null 存进缓存让后面每一帧安静地少画一行字
            if (blob == null) throw new InvalidOperationException("SKTextBlob.CreatePositioned 返回 null，字形数=" + glyphs.Length);
            return blob;
        }

        /// <summary>清空绘制缓存并释放 blob。SKTextBlob 是原生对象，只等 GC 等于句柄泄漏。</summary>
        private void EvictDrawCache()
        {
            DisposeDrawCache();
            DrawCacheEvictions++;
        }

        private void DisposeDrawCache()
        {
            foreach (Dictionary<string, DrawnRun[]> bucket in _drawCache.Values)
                foreach (DrawnRun[] runs in bucket.Values)
                    for (int i = 0; i < runs.Length; i++) runs[i].Blob.Dispose();
            _drawCache.Clear();
            _drawCacheEntries = 0;
        }

        /// <summary>绘制缓存被清空的次数。验收台用它证明淘汰路径真的被走过，而不是没跑到。</summary>
        public int DrawCacheEvictions { get; private set; }

        /// <summary>上一次 Draw 实际使用的绘制原点（左对齐时等于传入的 x）。</summary>
        internal float LastOriginX { get; private set; }

        /// <summary>字符索引 → 相对文本原点的像素偏移（纯推进，与对齐无关）。用于摆放插入符。</summary>
        public float OffsetAtIndex(string text, int index, float fontSize)
        {
            if (string.IsNullOrEmpty(text) || index <= 0) return 0f;
            if (index > text.Length) index = text.Length;
            return Measure(text.Substring(0, index), fontSize);
        }

        /// <summary>像素偏移 → 字符索引。点击定位用。二分前缀宽度，不逐字符量。</summary>
        /// <remarks>
        /// 落点只能是完整码位的边界：代理对中间不是合法位置（半个 emoji 量不出宽度，画出来也是乱的）。
        /// 所以先列边界再二分，而不是直接在字符下标上二分——
        /// 直接二分会在代理对中间落点，那里的前缀宽度是"半个 emoji"，
        /// 而且二分不收敛：同一个边界被反复选中，循环永远出不来（探针自检 c7 撞到过这个死循环）。
        /// </remarks>
        public int IndexAtOffset(string text, float fontSize, float offset)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            if (offset <= 0f) return 0;
            if (offset >= Measure(text, fontSize)) return text.Length;

            // 边界：0，加上每个"后面不是高代理项"的字符之后的位置。末尾 text.Length 必是边界。
            List<int> bounds = new List<int>(text.Length + 1);
            bounds.Add(0);
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    bounds.Add(i + 2);   // 代理对整体一个边界：落在它后面，而不是中间
                    i++;                 // 两个码元一起跳过
                    continue;
                }
                bounds.Add(i + 1);
            }

            // 在边界序列上二分：下标单调，每轮必然收敛。
            int lo = 0;                       // 已确认宽度 <= offset 的边界
            int hi = bounds.Count - 1;        // bounds[hi] == text.Length，其宽度 > offset
            while (hi - lo > 1)
            {
                int mid = lo + (hi - lo) / 2;
                float cw = Measure(text.Substring(0, bounds[mid]), fontSize);
                if (cw <= offset) lo = mid; else hi = mid;
            }
            return bounds[lo];
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (SKShaper s in _shapers.Values) s.Dispose();
            _shapers.Clear();
            foreach (SKFont f in _fontCache.Values) f.Dispose();
            _fontCache.Clear();
            DisposeDrawCache();
            _faceByCodepoint.Clear();
            _widthCache.Clear();
            _widthCacheEntries = 0;
            if (!ReferenceEquals(_base, SKTypeface.Default)) _base.Dispose();
            _manager.Dispose();
        }
    }
}
