// 值转换层的用例。
//
// 这一层的价值全在"翻译不了就说翻译不了"上，所以断言成对写：
//   1. 每条新分支都有一个**能过的**断言——合法的输入翻译成目标类型的值。
//   2. 每条新分支都有一个**必须被拒**的断言——非法输入返回 false。
//      没有第 2 条，第 1 条就没有区分度：把整条分支删掉（退化成"原样交字符串"），
//      第 1 条照样能过。第 2 条会立刻炸。
//
// 期望值全部来自实测（net8.0 + SkiaSharp 3.119.4），不是照文档写的。

using System;
using System.Drawing;
using SkiaSharp;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>被测用的 flags 枚举。</summary>
    [Flags]
    public enum Access
    {
        /// <summary>无。</summary>
        None = 0,

        /// <summary>读。</summary>
        Read = 1,

        /// <summary>写。</summary>
        Write = 2,

        /// <summary>执行。</summary>
        Exec = 4,
    }

    public sealed class ConverterTests
    {
        // ---------- 格式 ----------

        [Fact]
        public void 颜色格式成AARRGGBB()
        {
            // SKColor.ToString() 实测就是 "#04010203"，与本层契约一致。
            // 所以这条断言的作用是把契约定死：上游哪天改了 ToString，这条会炸。
            Assert.Equal("#04010203", PropertyValueConverter.Format(new SKColor(1, 2, 3, 4)));

            // 这一条是真正的区分度：Color.ToString() 实测是 "Color [A=255, R=1, G=2, B=3]"，
            // 不走本层的自定义格式就过不了——下面那行 NotEqual 把这个事实钉在用例里。
            var color = Color.FromArgb(255, 1, 2, 3);
            Assert.Equal("#ff010203", PropertyValueConverter.Format(color));
            Assert.NotEqual(color.ToString(), PropertyValueConverter.Format(color));
        }

        [Fact]
        public void 几何值格式成逗号分隔()
        {
            // Point.ToString() 实测是 "{X=3,Y=4}"，不走本层就过不了。
            Assert.Equal("3, 4", PropertyValueConverter.Format(new Point(3, 4)));
            Assert.Equal("30, 40", PropertyValueConverter.Format(new Size(30, 40)));
            Assert.Equal("1, 2, 3, 4", PropertyValueConverter.Format(new Rectangle(1, 2, 3, 4)));
        }

        [Fact]
        public void 向量格式与解析双向_段数不对或不是数值必须被拒()
        {
            var vector = new OODD.PropertyModel.Vector2D(1.25, -3.5);
            string text = PropertyValueConverter.Format(vector);
            Assert.Equal("1.25, -3.5", text);

            Assert.True(PropertyValueConverter.TryConvert(text, typeof(OODD.PropertyModel.Vector2D), out object? value));
            Assert.Equal(vector, Assert.IsType<OODD.PropertyModel.Vector2D>(value));

            // 负对照：把这条分支删掉会退化成"原样交字符串"，这两条立刻炸。
            Assert.False(PropertyValueConverter.TryConvert("1.25", typeof(OODD.PropertyModel.Vector2D), out _));
            Assert.False(PropertyValueConverter.TryConvert("a, b", typeof(OODD.PropertyModel.Vector2D), out _));
        }

        [Fact]
        public void flags枚举格式成名字列表()
        {
            Assert.Equal("Read, Write", PropertyValueConverter.Format(Access.Read | Access.Write));
            Assert.Equal("None", PropertyValueConverter.Format(Access.None));
        }

        [Fact]
        public void Uri按绝对形式显示()
        {
            Assert.Equal("https://example.com/a?b=1",
                PropertyValueConverter.Format(new Uri("https://example.com/a?b=1")));
        }

        // ---------- 转换 ----------

        [Fact]
        public void 颜色十六进制翻译成颜色()
        {
            object? value;
            Assert.True(PropertyValueConverter.TryConvert("#10203040", typeof(SKColor), out value));
            var sk = Assert.IsType<SKColor>(value);
            Assert.Equal(0x10, sk.Alpha);
            Assert.Equal(0x20, sk.Red);
            Assert.Equal(0x30, sk.Green);
            Assert.Equal(0x40, sk.Blue);

            Assert.True(PropertyValueConverter.TryConvert("#ff010203", typeof(Color), out value));
            var color = Assert.IsType<Color>(value);
            Assert.Equal(255, color.A);
            Assert.Equal(1, color.R);
            Assert.Equal(2, color.G);
            Assert.Equal(3, color.B);
        }

        [Fact]
        public void 六位与三位十六进制补齐alpha()
        {
            object? value;
            Assert.True(PropertyValueConverter.TryConvert("#102030", typeof(SKColor), out value));
            var sk = Assert.IsType<SKColor>(value);
            Assert.Equal(255, sk.Alpha);

            Assert.True(PropertyValueConverter.TryConvert("#123", typeof(SKColor), out value));
            var short3 = Assert.IsType<SKColor>(value);
            Assert.Equal(255, short3.Alpha);
            Assert.Equal(0x11, short3.Red);
            Assert.Equal(0x22, short3.Green);
            Assert.Equal(0x33, short3.Blue);
        }

        [Fact]
        public void 非法颜色被拒()
        {
            object? value;
            // 区分度：没有颜色分支时这里会走"原样交字符串"并返回 true。
            Assert.False(PropertyValueConverter.TryConvert("#GGHHII", typeof(SKColor), out value));
            Assert.False(PropertyValueConverter.TryConvert("红色", typeof(Color), out value));
            Assert.False(PropertyValueConverter.TryConvert("#12345", typeof(SKColor), out value));
        }

        [Fact]
        public void 几何值翻译回结构体()
        {
            object? value;
            Assert.True(PropertyValueConverter.TryConvert("3, 4", typeof(Point), out value));
            Assert.Equal(new Point(3, 4), Assert.IsType<Point>(value));

            Assert.True(PropertyValueConverter.TryConvert("30, 40", typeof(Size), out value));
            Assert.Equal(new Size(30, 40), Assert.IsType<Size>(value));

            Assert.True(PropertyValueConverter.TryConvert("1, 2, 3, 4", typeof(Rectangle), out value));
            Assert.Equal(new Rectangle(1, 2, 3, 4), Assert.IsType<Rectangle>(value));
        }

        [Fact]
        public void 几何值个数或类型不对时被拒()
        {
            object? value;
            Assert.False(PropertyValueConverter.TryConvert("3", typeof(Point), out value));
            Assert.False(PropertyValueConverter.TryConvert("3, 4, 5", typeof(Point), out value));
            Assert.False(PropertyValueConverter.TryConvert("a, b", typeof(Point), out value));
            Assert.False(PropertyValueConverter.TryConvert("1, 2", typeof(Rectangle), out value));
        }

        [Fact]
        public void 格式与翻译往返一致()
        {
            object? value;
            string text = PropertyValueConverter.Format(new SKColor(0x11, 0x22, 0x33, 0x44));
            Assert.True(PropertyValueConverter.TryConvert(text, typeof(SKColor), out value));
            Assert.Equal(text, PropertyValueConverter.Format(value));
        }

        [Fact]
        public void flags枚举按逗号拆开合并()
        {
            object? value;
            Assert.True(PropertyValueConverter.TryConvert("Read, Write", typeof(Access), out value));
            Assert.Equal(Access.Read | Access.Write, Assert.IsType<Access>(value));

            Assert.True(PropertyValueConverter.TryConvert("Read, Write, Exec", typeof(Access), out value));
            Assert.Equal(Access.Read | Access.Write | Access.Exec, Assert.IsType<Access>(value));
        }

        [Fact]
        public void flags枚举非法名字被拒()
        {
            object? value;
            // 区分度：没有 flags 分支时这里是单值 Enum.Parse，抛异常后返回 false，
            // 但 "Read" 单独一个必须能过——那才是 flags 分支存在的证据。
            Assert.False(PropertyValueConverter.TryConvert("Read, Bogus", typeof(Access), out value));
            Assert.True(PropertyValueConverter.TryConvert("Read", typeof(Access), out value));
            Assert.Equal(Access.Read, Assert.IsType<Access>(value));
        }

        [Fact]
        public void 单值枚举仍要求名字存在()
        {
            object? value;
            Assert.False(PropertyValueConverter.TryConvert("Bogus", typeof(TestMode), out value));
            Assert.True(PropertyValueConverter.TryConvert("Fast", typeof(TestMode), out value));
            Assert.Equal(TestMode.Fast, Assert.IsType<TestMode>(value));
        }

        [Fact]
        public void Uri拒绝含空白的文本()
        {
            object? value;
            // Uri.TryCreate(RelativeOrAbsolute) 实测连 "hello world" 都收，
            // 所以必须有自加的空白闸门；没有闸门这条断言就过不了。
            Assert.False(PropertyValueConverter.TryConvert("hello world", typeof(Uri), out value));
            Assert.False(PropertyValueConverter.TryConvert("", typeof(Uri), out value));
            Assert.True(PropertyValueConverter.TryConvert("https://example.com/a", typeof(Uri), out value));
            Assert.Equal(new Uri("https://example.com/a"), Assert.IsType<Uri>(value));
        }

        [Fact]
        public void 数值溢出被拒()
        {
            object? value;
            Assert.False(PropertyValueConverter.TryConvert("99999999999999999999", typeof(int), out value));
            Assert.True(PropertyValueConverter.TryConvert("-2147483648", typeof(int), out value));
            Assert.Equal(int.MinValue, Assert.IsType<int>(value));
        }

        // ---------- 千分位组分隔符（第二十一批） ----------
        // 期望值全部实测（net8.0）：Convert.ChangeType 对 int/long 用 NumberStyles.Integer，
        // 不认逗号（"1,234,567" 抛 FormatException）；对 double/decimal 却带 AllowThousands，
        // 本就 tolerates 逗号、且会把 "1,23" 宽松地读成 123。所以"剥组分隔符"这一步的区分度
        // 落在整数路径上，欧洲小数逗号的三位判据也只在整数路径上可观测。

        [Fact]
        public void 千分位文本翻译成整数与长整()
        {
            object? value;
            // 区分度：剥组分隔符一旦被删，int/long 的 ChangeType 不认逗号，这两条立刻炸。
            Assert.True(PropertyValueConverter.TryConvert("1,234,567", typeof(int), out value));
            Assert.Equal(1234567, Assert.IsType<int>(value));

            Assert.True(PropertyValueConverter.TryConvert("7,654,321", typeof(long), out value));
            Assert.Equal(7654321L, Assert.IsType<long>(value));

            // 正对照的反面：无分组的普通写法照旧，剥逗号不能把普通数弄坏。
            Assert.True(PropertyValueConverter.TryConvert("1234567", typeof(int), out value));
            Assert.Equal(1234567, Assert.IsType<int>(value));
        }

        [Fact]
        public void 欧洲小数逗号不被错当千分位()
        {
            object? value;
            // 区分度全在这条：逗号后只有两位，不是千分位组。
            // 若剥逗号是"见逗号就删"的 naive 实现，"1,23" 会变成 "123" 翻成 123（true）——这条立刻炸。
            // 正确的三位判据保留逗号，int 的 ChangeType 不认逗号 → 拒绝（false）。
            Assert.False(PropertyValueConverter.TryConvert("1,23", typeof(int), out value));

            // 正对照：同样是逗号，后跟恰好三位的就是合法分组，必须翻得动。
            Assert.True(PropertyValueConverter.TryConvert("1,234", typeof(int), out value));
            Assert.Equal(1234, Assert.IsType<int>(value));
        }

        [Fact]
        public void 千分位浮点往返与溢出仍被拒()
        {
            object? value;
            // 浮点属性的分组写回（"1,234,567.89"）必须翻得回原值——钉住端到端契约。
            Assert.True(PropertyValueConverter.TryConvert("1,234,567.89", typeof(double), out value));
            Assert.Equal(1234567.89, Assert.IsType<double>(value));

            Assert.True(PropertyValueConverter.TryConvert("1,234.5", typeof(decimal), out value));
            Assert.Equal(1234.5m, Assert.IsType<decimal>(value));

            // 区分度：剥完组分隔符后照样管溢出——分组不能成为溢出的后门。
            // 去掉溢出闸门（或剥逗号把位数弄错）这条会炸。
            Assert.False(PropertyValueConverter.TryConvert("9,999,999,999,999,999,999", typeof(int), out value));
        }
    }

    /// <summary>被测用的单值枚举。</summary>
    public enum TestMode
    {
        /// <summary>普通。</summary>
        Normal = 0,

        /// <summary>快速。</summary>
        Fast = 1,
    }
}
