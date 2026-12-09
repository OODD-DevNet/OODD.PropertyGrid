using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 路径文本编解码。路径文本是撤销栈与状态序列化的唯一标识，必须稳定且可回读。
    /// </summary>
    internal static class PathCodec
    {
        internal static string FormatSegment(PathSegment segment)
        {
            switch (segment.Kind)
            {
                case PathSegmentKind.Name:
                    return EscapeIdentifier(segment.Name);
                case PathSegmentKind.Index:
                    return "[" + segment.Index.ToString(CultureInfo.InvariantCulture) + "]";
                default:
                    return "[" + FormatKey(segment.Key) + "]";
            }
        }

        internal static string Format(IReadOnlyList<PathSegment> segments)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < segments.Count; i++)
            {
                PathSegment segment = segments[i];
                if (segment.Kind == PathSegmentKind.Name)
                {
                    if (builder.Length > 0)
                    {
                        builder.Append('.');
                    }

                    builder.Append(EscapeIdentifier(segment.Name));
                }
                else
                {
                    builder.Append(FormatSegment(segment));
                }
            }

            return builder.ToString();
        }

        internal static PropertyPath Parse(string text)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            var segments = new List<PathSegment>();
            int position = 0;
            while (position < text.Length)
            {
                char current = text[position];
                if (current == '.')
                {
                    position++;
                    continue;
                }

                if (current == '[')
                {
                    position = ParseBracket(text, position, segments);
                    continue;
                }

                var name = new StringBuilder();
                while (position < text.Length && text[position] != '.' && text[position] != '[')
                {
                    char ch = text[position];
                    if (ch == '\\')
                    {
                        position++;
                        if (position >= text.Length)
                        {
                            throw new FormatException("路径文本以孤立的转义符结束：" + text);
                        }

                        name.Append(text[position]);
                        position++;
                        continue;
                    }

                    name.Append(ch);
                    position++;
                }

                segments.Add(PathSegment.ForName(name.ToString()));
            }

            return new PropertyPath(segments.ToArray());
        }

        private static int ParseBracket(string text, int start, List<PathSegment> segments)
        {
            int position = start + 1;
            if (position >= text.Length)
            {
                throw new FormatException("路径文本的 '[' 没有闭合：" + text);
            }

            if (text[position] == '"')
            {
                position++;
                var key = new StringBuilder();
                bool closed = false;
                while (position < text.Length)
                {
                    char ch = text[position];
                    if (ch == '\\')
                    {
                        position++;
                        if (position >= text.Length)
                        {
                            break;
                        }

                        key.Append(text[position]);
                        position++;
                        continue;
                    }

                    if (ch == '"')
                    {
                        position++;
                        closed = true;
                        break;
                    }

                    key.Append(ch);
                    position++;
                }

                if (!closed)
                {
                    throw new FormatException("路径文本的键字符串没有闭合引号：" + text);
                }

                Expect(text, ref position, ']');
                segments.Add(PathSegment.ForKey(key.ToString()));
                return position;
            }

            if (text[position] == '#')
            {
                position++;
                int tagStart = position;
                while (position < text.Length && text[position] != ':')
                {
                    position++;
                }

                if (position >= text.Length)
                {
                    throw new FormatException("路径文本的带类型键缺少取值：" + text);
                }

                string tag = text.Substring(tagStart, position - tagStart);
                position++;
                int valueStart = position;
                int end = text.IndexOf(']', position);
                if (end < 0)
                {
                    throw new FormatException("路径文本的带类型键没有闭合：'" + text);
                }

                string raw = text.Substring(valueStart, end - valueStart);
                position = end + 1;
                segments.Add(PathSegment.ForKey(ParseKey(tag, raw, text)));
                return position;
            }

            int numberStart = position;
            while (position < text.Length && text[position] != ']')
            {
                position++;
            }

            if (position >= text.Length)
            {
                throw new FormatException("路径文本的下标没有闭合：'" + text);
            }

            string number = text.Substring(numberStart, position - numberStart);
            position++;
            if (!int.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int index))
            {
                throw new FormatException("路径文本的下标不是合法整数：" + number);
            }

            segments.Add(PathSegment.ForIndex(index));
            return position;
        }

        private static void Expect(string text, ref int position, char expected)
        {
            if (position >= text.Length || text[position] != expected)
            {
                throw new FormatException("路径文本在位置 " + position + " 处缺少 '" + expected + "'：" + text);
            }

            position++;
        }

        private static string EscapeIdentifier(string name)
        {
            var builder = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                if (ch == '\\' || ch == '.' || ch == '[' || ch == ']')
                {
                    builder.Append('\\');
                }

                builder.Append(ch);
            }

            return builder.ToString();
        }

        private static string FormatKey(object key)
        {
            switch (key)
            {
                case string text:
                    return "\"" + EscapeString(text) + "\"";
                case bool flag:
                    return "#bool:" + (flag ? "true" : "false");
                case int number:
                    return "#int:" + number.ToString(CultureInfo.InvariantCulture);
                case long number:
                    return "#long:" + number.ToString(CultureInfo.InvariantCulture);
                case short number:
                    return "#short:" + number.ToString(CultureInfo.InvariantCulture);
                case byte number:
                    return "#byte:" + number.ToString(CultureInfo.InvariantCulture);
                case double number:
                    return "#double:" + number.ToString("R", CultureInfo.InvariantCulture);
                case float number:
                    return "#float:" + number.ToString("R", CultureInfo.InvariantCulture);
                case decimal number:
                    return "#decimal:" + number.ToString(CultureInfo.InvariantCulture);
                case char character:
                    return "#char:" + EscapeString(character.ToString());
                case Guid guid:
                    return "#guid:" + guid.ToString("D", CultureInfo.InvariantCulture);
                case DateTime moment:
                    return "#datetime:" + moment.ToString("O", CultureInfo.InvariantCulture);
                case DateTimeOffset moment:
                    return "#datetimeoffset:" + moment.ToString("O", CultureInfo.InvariantCulture);
                case TimeSpan span:
                    return "#timespan:" + span.ToString("c", CultureInfo.InvariantCulture);
                case Enum enumeration:
                    return "#enum:" + enumeration.GetType().FullName + ":" + enumeration.ToString();
                default:
                    return "#opaque:" + key.GetType().FullName + ":" +
                           Convert.ToBase64String(Encoding.UTF8.GetBytes(key.ToString() ?? string.Empty));
            }
        }

        private static object ParseKey(string tag, string raw, string text)
        {
            switch (tag)
            {
                case "bool":
                    return bool.Parse(raw);
                case "int":
                    return int.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case "long":
                    return long.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case "short":
                    return short.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case "byte":
                    return byte.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case "double":
                    return double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
                case "float":
                    return float.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
                case "decimal":
                    return decimal.Parse(raw, NumberStyles.Number, CultureInfo.InvariantCulture);
                case "char":
                    return raw.Length == 1 ? raw[0] : throw new FormatException("路径文本的字符键不合法：" + text);
                case "guid":
                    return Guid.Parse(raw);
                case "datetime":
                    return DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                case "datetimeoffset":
                    return DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                case "timespan":
                    return TimeSpan.Parse(raw, CultureInfo.InvariantCulture);
                case "enum":
                    return ParseEnum(raw, text);
                case "opaque":
                    return ParseOpaque(raw, text);
                default:
                    throw new FormatException("路径文本出现未知的键类型标记 '" + tag + "'：" + text);
            }
        }

        private static object ParseEnum(string raw, string text)
        {
            int separator = raw.IndexOf(':');
            if (separator < 0)
            {
                throw new FormatException("路径文本的枚举键缺少类型名：" + text);
            }

            string typeName = raw.Substring(0, separator);
            string member = raw.Substring(separator + 1);
            Type? type = Type.GetType(typeName, false);
            if (type == null)
            {
                throw new FormatException("路径文本的枚举键类型无法解析：" + typeName);
            }

            return Enum.Parse(type, member, false);
        }

        private static object ParseOpaque(string raw, string text)
        {
            int separator = raw.IndexOf(':');
            if (separator < 0)
            {
                throw new FormatException("路径文本的不透明键缺少类型名：" + text);
            }

            string typeName = raw.Substring(0, separator);
            string payload = raw.Substring(separator + 1);
            Type? type = Type.GetType(typeName, false);
            if (type == null)
            {
                throw new FormatException("路径文本的不透明键类型无法解析：" + typeName);
            }

            string value;
            try
            {
                value = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            }
            catch (FormatException ex)
            {
                throw new FormatException("路径文本的不透明键负载不是合法 Base64：" + text, ex);
            }

            var converter = System.ComponentModel.TypeDescriptor.GetConverter(type);
            if (converter != null && converter.CanConvertFrom(typeof(string)))
            {
                try
                {
                    object? converted = converter.ConvertFromInvariantString(value);
                    if (converted != null)
                    {
                        return converted;
                    }
                }
                catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is NotSupportedException)
                {
                    throw new FormatException("路径文本的不透明键无法还原为 " + typeName + "：" + text, ex);
                }
            }

            throw new FormatException("路径文本的不透明键缺少可用的转换器：" + typeName);
        }

        private static string EscapeString(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch == '\\' || ch == '"')
                {
                    builder.Append('\\');
                }

                builder.Append(ch);
            }

            return builder.ToString();
        }
    }
}
