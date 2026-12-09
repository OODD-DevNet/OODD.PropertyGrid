// 文本输入装配：把 WinForms 一次一个的 UTF-16 码元拼成完整的字符串。
//
// 探针实测：**WM_CHAR 一次只给一个 UTF-16 码元**，代理对（emoji）必须由宿主自己拼——
// 不拼就是两个乱码方块。
//
// 这一层放在纯逻辑侧（netstandard2.0），所以它能被无头测试直接调用：
// 不需要窗口、不需要输入法、不需要 STA 线程。

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>UTF-16 码元装配器。跨码元的代理对在这里合成。</summary>
    public sealed class TextInputAssembler
    {
        private char _pendingHigh;
        private bool _hasPending;

        /// <summary>当前是否挂着一个待配对的高代理元。</summary>
        public bool HasPendingHighSurrogate
        {
            get { return _hasPending; }
        }

        /// <summary>
        /// 收一个码元，返回可以立刻上屏的文本。
        ///
        /// 规则：
        ///   · 高代理元：缓存起来，返回空串（等低代理元）；
        ///   · 低代理元且缓存里有高代理元：合成一对，返回两字符；
        ///   · 低代理元但缓存是空的：它自己就是孤立的，原样返回（不吞）；
        ///   · 其它：原样返回。
        /// </summary>
        /// <param name="codeUnit">UTF-16 码元。</param>
        /// <returns>可以上屏的文本；没有则返回空串。</returns>
        public string Append(char codeUnit)
        {
            if (char.IsHighSurrogate(codeUnit))
            {
                _pendingHigh = codeUnit;
                _hasPending = true;
                return string.Empty;
            }

            if (char.IsLowSurrogate(codeUnit) && _hasPending)
            {
                _hasPending = false;
                return new string(new[] { _pendingHigh, codeUnit });
            }

            return codeUnit.ToString();
        }

        /// <summary>
        /// 收一段文本（一次多码元）。返回可以立刻上屏的文本。
        /// </summary>
        /// <param name="text">输入文本。</param>
        /// <returns>可以上屏的文本。</returns>
        public string Append(string? text)
        {
            // 不用 IsNullOrEmpty：netstandard2.0 的引用程序集上它没有 NotNullWhen(false)，
            // 编译器不会因此把 text 收窄成非空，后面每处 text[i] 都要报一条 CS8602。
            if (text == null || text.Length == 0) return string.Empty;
            string result = string.Empty;
            for (int i = 0; i < text.Length; i++)
            {
                result += Append(text[i]);
            }

            return result;
        }

        /// <summary>
        /// 冲刷缓存的高代理元。
        ///
        /// 输入法在组合被打断时可能只送来高代理元，这一个字符不能丢——
        /// 丢了就是"少了一个字"，而且丢的是看不见的那一半。
        /// </summary>
        /// <returns>需要补交的文本；没有则返回空串。</returns>
        public string Flush()
        {
            if (!_hasPending) return string.Empty;
            _hasPending = false;
            return _pendingHigh.ToString();
        }
    }
}
