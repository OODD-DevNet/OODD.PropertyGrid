// 值的格式化与类型转换。
//
// 自绘编辑器只产出字符串（文本框）或字符串（枚举名），
// 而对象图里的属性是 int / double / bool / 枚举 / DateTime……
// 这一层负责把"编辑器给的东西"翻译成"属性能接的东西"，翻译不了就说翻译不了，
// 不把字符串硬塞给 setter——那会在反射层抛一个跟用户操作毫无关系的异常。
//
// 格式口径是**实测**出来的，不是照着文档写的（实测环境：net8.0 + SkiaSharp 3.119.4）：
//   System.Drawing.Color.ToString()  → "Color [A=255, R=1, G=2, B=3]"  不能直接用
//   System.Drawing.Point.ToString()  → "{X=3,Y=4}"                      不能直接用
//   System.Drawing.Size.ToString()   → "{Width=30, Height=40}"          不能直接用
//   System.Drawing.Rectangle.ToString() → "{X=1,Y=2,Width=3,Height=4}"  不能直接用
//   SKColor.ToString()               → "#04010203"（AARRGGBB，小写）
//   Uri.TryCreate(RelativeOrAbsolute) 连 "hello world" 都收（实测）→ 自己加空白闸门
//   flags 枚举走 IFormattable 分支，ToString(null, invariant) 就是 "Read, Write"
//   netstandard2.0 的 System.Drawing.Color 没有 IsKnownColor / ToKnownColor（实测 CS1061）
// 所以颜色、点、尺寸、矩形一律走自己的格式，颜色统一 "#AARRGGBB"。

using System;
using System.Globalization;
using System.Text;
using SkiaSharp;
using System.Drawing;
using OODD.PropertyModel;

namespace OODD.PropertyGrid
{
    /// <summary>属性值的格式化与类型转换。</summary>
    public static class PropertyValueConverter
    {
        /// <summary>把模型里的值格式化成编辑器能显示的文本。</summary>
        /// <param name="value">模型里的值。</param>
        public static string Format(object? value)
        {
            if (value == null) return string.Empty;
            if (value is string text) return text;
            if (value is bool flag) return flag ? "true" : "false";
            if (value is SKColor sk) return FormatColor(sk.Alpha, sk.Red, sk.Green, sk.Blue);
            if (value is Color color) return FormatColor(color.A, color.R, color.G, color.B);
            if (value is Point point) return JoinInts(point.X, point.Y);
            if (value is Size size) return JoinInts(size.Width, size.Height);
            if (value is Rectangle rect) return JoinInts(rect.X, rect.Y, rect.Width, rect.Height);
            if (value is PointF pointF) return JoinDoubles(pointF.X, pointF.Y);
            if (value is Vector2D vector) return JoinDoubles(vector.X, vector.Y);
            if (value is IntRange range) return JoinInts(range.Min, range.Max);
            if (value is FontSpec font) return font.ToString();
            if (value is IFormattable formattable)
            {
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            }

            return value.ToString() ?? string.Empty;
        }

        /// <summary>
        /// 把编辑器给的文本转成目标类型的值。
        /// </summary>
        /// <param name="text">编辑器给的文本。</param>
        /// <param name="target">目标类型。</param>
        /// <param name="value">转换出来的值。</param>
        /// <returns>能转换时为 true。</returns>
        public static bool TryConvert(string text, Type? target, out object? value)
        {
            value = null;
            if (target == null)
            {
                value = text;
                return true;
            }

            Type type = Nullable.GetUnderlyingType(target) ?? target;
            string trimmed = text == null ? string.Empty : text.Trim();

            if (type == typeof(string))
            {
                value = text;
                return true;
            }

            if (type == typeof(bool))
            {
                bool parsed;
                if (bool.TryParse(trimmed, out parsed))
                {
                    value = parsed;
                    return true;
                }

                return false;
            }

            if (type.IsEnum)
            {
                return TryConvertEnum(type, trimmed, out value);
            }

            if (type == typeof(Guid))
            {
                Guid guid;
                if (Guid.TryParse(trimmed, out guid))
                {
                    value = guid;
                    return true;
                }

                return false;
            }

            if (type == typeof(DateTime))
            {
                DateTime moment;
                if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out moment))
                {
                    value = moment;
                    return true;
                }

                return false;
            }

            if (type == typeof(DateTimeOffset))
            {
                DateTimeOffset moment;
                if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out moment))
                {
                    value = moment;
                    return true;
                }

                return false;
            }

            if (type == typeof(TimeSpan))
            {
                TimeSpan span;
                if (TimeSpan.TryParse(trimmed, out span))
                {
                    value = span;
                    return true;
                }

                return false;
            }

            if (type == typeof(Uri))
            {
                Uri uri;
                if (TryConvertUri(trimmed, out uri))
                {
                    value = uri;
                    return true;
                }

                return false;
            }

            if (type == typeof(char))
            {
                if (trimmed.Length == 1)
                {
                    value = trimmed[0];
                    return true;
                }

                return false;
            }

            if (type == typeof(Color))
            {
                byte a, r, g, b;
                if (TryParseColor(trimmed, out a, out r, out g, out b))
                {
                    value = Color.FromArgb(a, r, g, b);
                    return true;
                }

                return false;
            }

            if (type == typeof(SKColor))
            {
                byte a, r, g, b;
                if (TryParseColor(trimmed, out a, out r, out g, out b))
                {
                    value = new SKColor(r, g, b, a);
                    return true;
                }

                return false;
            }

            if (type == typeof(Point))
            {
                int x, y;
                if (TryParseInts(trimmed, 2, out x, out y))
                {
                    value = new Point(x, y);
                    return true;
                }

                return false;
            }

            if (type == typeof(Size))
            {
                int w, h;
                if (TryParseInts(trimmed, 2, out w, out h))
                {
                    value = new Size(w, h);
                    return true;
                }

                return false;
            }

            if (type == typeof(Rectangle))
            {
                int x, y, w, h;
                if (TryParseInts(trimmed, 4, out x, out y, out w, out h))
                {
                    value = new Rectangle(x, y, w, h);
                    return true;
                }

                return false;
            }

            if (type == typeof(PointF))
            {
                double x, y;
                if (TryParseDoubles(trimmed, 2, out x, out y))
                {
                    value = new PointF((float)x, (float)y);
                    return true;
                }

                return false;
            }

            if (type == typeof(Vector2D))
            {
                double vx, vy;
                if (TryParseDoubles(trimmed, 2, out vx, out vy))
                {
                    value = new Vector2D(vx, vy);
                    return true;
                }

                return false;
            }

            if (type == typeof(IntRange))
            {
                int min, max;
                if (TryParseInts(trimmed, 2, out min, out max))
                {
                    value = new IntRange(min, max);
                    return true;
                }

                return false;
            }

            // 字体：三段式文本的唯一解析入口在 FontSpec 里（族名、字号、样式）。
            // 编辑器那侧有同口径的校验，但模型层不信任界面，这里照判一次。
            if (type == typeof(FontSpec))
            {
                FontSpec font;
                if (FontSpec.TryParse(trimmed, out font))
                {
                    value = font;
                    return true;
                }

                return false;
            }

            // 数值族：统一走不变文化的 Convert，它自己管溢出。
            // 先剥掉千分位组分隔符：数值编辑器开了分组后，写回文本与屏幕同源（都是 "1,234,567"），
            // Convert.ChangeType 用的 NumberStyles.Integer/Float 不认逗号，不剥就会把合法写回判成非法。
            if (IsNumeric(type))
            {
                try
                {
                    value = Convert.ChangeType(StripGroupSeparators(trimmed), type, CultureInfo.InvariantCulture);
                    return true;
                }
                catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is InvalidCastException)
                {
                    return false;
                }
            }

            // 认不出来的类型就按字符串原样交给模型，让模型自己报"类型不对"。
            value = text;
            return true;
        }

        /// <summary>
        /// 枚举转换。单值枚举要求名字真的存在；flags 枚举按逗号拆开逐个 OR 起来。
        /// flags 的每个名字都要是定义过的成员，但整体组合不必是某个成员——
        /// "Read, Write" 本来就不是一个已定义的成员值。
        /// </summary>
        private static bool TryConvertEnum(Type type, string trimmed, out object? value)
        {
            value = null;
            if (trimmed.Length == 0) return false;

            if (!IsFlagsEnum(type))
            {
                try
                {
                    object? parsed = Enum.Parse(type, trimmed, true);
                    if (parsed != null && Enum.IsDefined(type, parsed))
                    {
                        value = parsed;
                        return true;
                    }
                }
                catch (ArgumentException)
                {
                    return false;
                }

                return false;
            }

            string[] parts = trimmed.Split(',');
            long combined = 0;
            bool any = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                object? parsed;
                try
                {
                    parsed = Enum.Parse(type, part, true);
                }
                catch (ArgumentException)
                {
                    return false;
                }

                if (parsed == null) return false;
                long bits = Convert.ToInt64(parsed, CultureInfo.InvariantCulture);
                combined |= bits;
                any = true;
            }

            if (!any) return false;
            value = Enum.ToObject(type, combined);
            return true;
        }

        /// <summary>类型是不是带 FlagsAttribute 的枚举。</summary>
        public static bool IsFlagsEnum(Type type)
        {
            return type.IsEnum && type.IsDefined(typeof(FlagsAttribute), false);
        }

        /// <summary>
        /// Uri 转换。Uri.TryCreate(RelativeOrAbsolute) 实测连 "hello world" 与空串都收，
        /// 直接用它等于把任何垃圾文本变成一个合法 Uri，所以自己加两道闸门：
        /// 非空、不含空白。
        /// </summary>
        private static bool TryConvertUri(string trimmed, out Uri uri)
        {
            uri = null!;
            if (trimmed.Length == 0) return false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsWhiteSpace(trimmed[i])) return false;
            }

            return Uri.TryCreate(trimmed, UriKind.RelativeOrAbsolute, out uri!);
        }

        /// <summary>
        /// 颜色解析。接受 "#AARRGGBB"、"#RRGGBB"、"#RGB"。
        /// 三个通道都是 16 进制小写，alpha 在最前，与 SKColor.ToString() 同口径（实测）。
        ///
        /// **不接受颜色名**，这是实测逼出来的决定：
        ///   Color.FromName("Bogus") 在 .NET 8 上返回 A/R/G/B 全 0 的黑，
        ///   并不报错；Color.Name 在 .NET 8 上返回 "ffff0000" 这样的十六进制串，
        ///   在 .NET Framework 上却返回 "Red"——同一份代码在两个运行时上行为不同。
        /// 跨 7 宿主（既有 .NET Framework 也有 .NET 8）就不能拿它当校验。
        /// 颜色名由颜色编辑器自己带着调色板出，落到文本上仍然是十六进制。
        /// </summary>
        private static bool TryParseColor(string trimmed, out byte a, out byte r, out byte g, out byte b)
        {
            a = 255; r = 0; g = 0; b = 0;
            string text = trimmed;
            if (text.StartsWith("#", StringComparison.Ordinal)) text = text.Substring(1);

            if (text.Length == 8 || text.Length == 6 || text.Length == 3)
            {
                return TryParseHexColor(text, out a, out r, out g, out b);
            }

            return false;
        }

        private static bool TryParseHexColor(string text, out byte a, out byte r, out byte g, out byte b)
        {
            a = 255; r = 0; g = 0; b = 0;
            if (text.Length == 3)
            {
                // #RGB → #RRGGBB，每位自己复制一份。
                byte r3, g3, b3;
                if (!TryParseHexDigit(text[0], out r3)) return false;
                if (!TryParseHexDigit(text[1], out g3)) return false;
                if (!TryParseHexDigit(text[2], out b3)) return false;
                r = (byte)((r3 << 4) | r3);
                g = (byte)((g3 << 4) | g3);
                b = (byte)((b3 << 4) | b3);
                a = 255;
                return true;
            }

            if (text.Length == 6)
            {
                if (!TryParseHexByte(text, 0, out r)) return false;
                if (!TryParseHexByte(text, 2, out g)) return false;
                if (!TryParseHexByte(text, 4, out b)) return false;
                a = 255;
                return true;
            }

            if (text.Length == 8)
            {
                if (!TryParseHexByte(text, 0, out a)) return false;
                if (!TryParseHexByte(text, 2, out r)) return false;
                if (!TryParseHexByte(text, 4, out g)) return false;
                if (!TryParseHexByte(text, 6, out b)) return false;
                return true;
            }

            return false;
        }

        private static bool TryParseHexByte(string text, int offset, out byte value)
        {
            value = 0;
            byte high, low;
            if (!TryParseHexDigit(text[offset], out high)) return false;
            if (!TryParseHexDigit(text[offset + 1], out low)) return false;
            value = (byte)((high << 4) | low);
            return true;
        }

        private static bool TryParseHexDigit(char c, out byte value)
        {
            value = 0;
            if (c >= '0' && c <= '9') { value = (byte)(c - '0'); return true; }
            if (c >= 'a' && c <= 'f') { value = (byte)(c - 'a' + 10); return true; }
            if (c >= 'A' && c <= 'F') { value = (byte)(c - 'A' + 10); return true; }
            return false;
        }

        private static string FormatColor(byte a, byte r, byte g, byte b)
        {
            return "#" + Hex(a) + Hex(r) + Hex(g) + Hex(b);
        }

        private static string Hex(byte value)
        {
            return value.ToString("x2", CultureInfo.InvariantCulture);
        }

        /// <summary>把逗号分隔的整数文本拆出来。个数不对或非整数一律失败。</summary>
        private static bool TryParseInts(string text, int count, out int a, out int b)
        {
            a = 0; b = 0;
            string[] parts = text.Split(',');
            if (parts.Length != count) return false;
            int[] values = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]))
                {
                    return false;
                }
            }

            a = values[0];
            b = values[1];
            return true;
        }

        private static bool TryParseInts(string text, int count, out int a, out int b, out int c, out int d)
        {
            a = 0; b = 0; c = 0; d = 0;
            string[] parts = text.Split(',');
            if (parts.Length != count) return false;
            int[] values = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]))
                {
                    return false;
                }
            }

            a = values[0];
            b = values[1];
            c = values[2];
            d = values[3];
            return true;
        }

        private static string JoinInts(int a, int b)
        {
            return a.ToString(CultureInfo.InvariantCulture) + ", " + b.ToString(CultureInfo.InvariantCulture);
        }

        private static string JoinDoubles(double a, double b)
        {
            return a.ToString(CultureInfo.InvariantCulture) + ", " + b.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>把逗号分隔的浮点文本拆出来。个数不对或非浮点一律失败。</summary>
        private static bool TryParseDoubles(string text, int count, out double a, out double b)
        {
            a = 0; b = 0;
            string[] parts = text.Split(',');
            if (parts.Length != count) return false;
            double[] values = new double[count];
            for (int i = 0; i < count; i++)
            {
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                {
                    return false;
                }
            }

            a = values[0];
            b = values[1];
            return true;
        }

        private static string JoinInts(int a, int b, int c, int d)
        {
            return JoinInts(a, b) + ", " + c.ToString(CultureInfo.InvariantCulture)
                + ", " + d.ToString(CultureInfo.InvariantCulture);
        }

        private static bool IsNumeric(Type type)
        {
            return type == typeof(byte) || type == typeof(sbyte)
                || type == typeof(short) || type == typeof(ushort)
                || type == typeof(int) || type == typeof(uint)
                || type == typeof(long) || type == typeof(ulong)
                || type == typeof(float) || type == typeof(double)
                || type == typeof(decimal);
        }

        /// <summary>
        /// 剥掉千分位组分隔逗号。判据与数值编辑器同口径："逗号后恰好三位数字、且这三位之后不是数字"——
        /// 少了这个判据，"1,23"（欧洲写法的小数逗号）会被错当成千分位变成 123。
        /// 两份实现各自私有：跨程序集共享要新增公开面或 InternalsVisibleTo，本仓两者都不取。
        /// </summary>
        private static string StripGroupSeparators(string text)
        {
            if (text.IndexOf(',') < 0) return text;

            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != ',')
                {
                    sb.Append(c);
                    continue;
                }

                int digits = 0;
                int j = i + 1;
                while (j < text.Length && text[j] >= '0' && text[j] <= '9')
                {
                    digits++;
                    j++;
                }

                bool isGroup = digits == 3 && (j >= text.Length || text[j] < '0' || text[j] > '9');
                if (!isGroup) sb.Append(c);
            }

            return sb.ToString();
        }
    }
}
