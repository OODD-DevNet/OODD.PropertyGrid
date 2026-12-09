// 增量七 · U6 尾项：WinUI 腿"请求 → 平台参数"映射的验收（WinUiPathPickerLogic）。
//
// 这一层是本腿最有价值的一层，也是唯一能被无头打到的平台翻译：
// 翻错的表现**不是报错**，而是"对话框里筛不出任何文件"或"发起即抛"——
// 真机上归因极难（用户只会说"按钮点了没反应"），所以每条规则都在这里钉死。
//
// 钉的都是实测过形状的东西（见 WinUiPathPickerLogic.cs 文件头的三条）：
//   · WinRT 的集合项只能是"单个扩展名"或单独一条 `*`：`*.txt` 要写成 `.txt`、
//     `*.*` 要写成 `*`——**不许原样塞进去**；
//   · 一条 Pattern 里可以以 `;` 分隔多个模式，WinRT 不认这种写法，必须先拆；
//   · 拆不出任何一项时退化成 `*`：给平台一个空集合就是"点了没反应"的来源；
//   · 目录请求忽略 Filter（但集合仍要非空，所以给一条占位 `*`）。
//
// 反向对照：每一条都写的是"归一之后的形状"，把映射关掉（原样透传）时
// 这些断言会立刻 FAIL——这正是本文件存在的理由。

using System;
using Xunit;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    /// <summary>路径选择器映射逻辑（纯逻辑，不碰 WinUI）的验收用例。</summary>
    public sealed class PathPickerLogicTests
    {
        private static UiPathPickerRequest File(string currentPath = @"C:\logs\a.log", string filter = "", string title = "")
        {
            return new UiPathPickerRequest(UiPathPickerKind.File, currentPath)
            {
                Filter = filter,
                Title = title,
            };
        }

        private static UiPathPickerRequest Directory(string currentPath = @"C:\data", string filter = "")
        {
            return new UiPathPickerRequest(UiPathPickerKind.Directory, currentPath)
            {
                Filter = filter,
                Title = string.Empty,
            };
        }

        [Fact]
        public void 星号写法翻成WinRT的单个扩展名_全文件是单独一条星号()
        {
            WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(
                File(filter: "文本 (*.txt)|*.txt|所有文件 (*.*)|*.*"));

            // 顺序与过滤器串一致；*.* 折成 *，*.txt 去掉星号点前缀。
            Assert.Equal(new string[] { ".txt", "*" }, options.FileTypes);

            // 反向对照的主体：这两条原始写法一旦被原样透传，本断言立刻 FAIL。
            Assert.DoesNotContain("*.txt", options.FileTypes);
            Assert.DoesNotContain("*.*", options.FileTypes);
        }

        [Fact]
        public void 空过滤器退化成一条星号()
        {
            Assert.Equal(new string[] { "*" }, WinUiPathPickerLogic.Map(File()).FileTypes);
            Assert.Equal(new string[] { "*" }, WinUiPathPickerLogic.Map(File(filter: "   ")).FileTypes);

            // 只有名称没有模式（契约的丢弃规则会把它丢掉）→ 一样退化，而不是给平台一个空集合。
            Assert.Equal(new string[] { "*" }, WinUiPathPickerLogic.Map(File(filter: "只有名字")).FileTypes);
        }

        [Fact]
        public void 一条模式里的分号拆成多条()
        {
            WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(
                File(filter: "代码|*.cs;*.vb;*.fs"));

            Assert.Equal(new string[] { ".cs", ".vb", ".fs" }, options.FileTypes);
        }

        [Fact]
        public void 重复的扩展名去重且保持顺序()
        {
            WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(
                File(filter: "文本|*.txt;*.log;*.txt|重复|*.log"));

            Assert.Equal(new string[] { ".txt", ".log" }, options.FileTypes);
        }

        [Fact]
        public void 裸扩展名补上前导点()
        {
            Assert.Equal(new string[] { ".txt" }, WinUiPathPickerLogic.Map(File(filter: "文本|txt")).FileTypes);
            Assert.Equal(new string[] { ".cs" }, WinUiPathPickerLogic.Map(File(filter: "代码|.cs")).FileTypes);
        }

        [Fact]
        public void 表达不了的形状整条丢弃而不是报错()
        {
            // src*.cs（星号不在前缀位置）与 *.（点后什么都没有）都翻不出"单个扩展名"。
            // 代价应该是少一个筛选项，不是点一次按钮弹不出对话框，所以一律丢弃 + 退化。
            Assert.Equal(new string[] { "*" }, WinUiPathPickerLogic.Map(File(filter: "怪|src*.cs")).FileTypes);
            Assert.Equal(new string[] { "*" }, WinUiPathPickerLogic.Map(File(filter: "空的|*.")).FileTypes);
            Assert.Equal(new string[] { "*" }, WinUiPathPickerLogic.Map(File(filter: "点的|." )).FileTypes);
        }

        [Fact]
        public void 归一函数逐条形状实测口径()
        {
            Assert.Equal("*", WinUiPathPickerLogic.NormalizeFileType("*"));
            Assert.Equal("*", WinUiPathPickerLogic.NormalizeFileType("*.*"));
            Assert.Equal(".tar.gz", WinUiPathPickerLogic.NormalizeFileType("*.tar.gz"));
            Assert.Equal(".log", WinUiPathPickerLogic.NormalizeFileType("  *.log  "));   // 前后空白在契约里已经 trim 过，这里再兜一次
            Assert.Equal(".cs", WinUiPathPickerLogic.NormalizeFileType(".cs"));
            Assert.Equal(".cs", WinUiPathPickerLogic.NormalizeFileType("cs"));

            Assert.Equal(string.Empty, WinUiPathPickerLogic.NormalizeFileType(null));
            Assert.Equal(string.Empty, WinUiPathPickerLogic.NormalizeFileType(string.Empty));
            Assert.Equal(string.Empty, WinUiPathPickerLogic.NormalizeFileType("*."));
            Assert.Equal(string.Empty, WinUiPathPickerLogic.NormalizeFileType("."));
            Assert.Equal(string.Empty, WinUiPathPickerLogic.NormalizeFileType("a*b"));
            Assert.Equal(string.Empty, WinUiPathPickerLogic.NormalizeFileType("*.a*b"));
        }

        [Fact]
        public void 目录请求忽略过滤器但集合仍非空()
        {
            WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(
                Directory(filter: "文本 (*.txt)|*.txt"));

            Assert.Equal(UiPathPickerKind.Directory, options.Kind);
            Assert.True(options.IsDirectory);

            // Filter 一个字都不许漏进来：目录选择器按扩展名筛会把能选的目录筛没。
            Assert.Equal(new string[] { "*" }, options.FileTypes);
            Assert.DoesNotContain(".txt", options.FileTypes);
        }

        [Fact]
        public void 文件请求的起始文件夹是它的父目录()
        {
            WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(File(currentPath: @"C:\logs\a.log"));
            Assert.Equal(@"C:\logs", options.StartFolder);
        }

        [Fact]
        public void 目录请求的起始文件夹是它自己且只去掉一个尾分隔符()
        {
            Assert.Equal(@"C:\data", WinUiPathPickerLogic.Map(Directory(currentPath: @"C:\data")).StartFolder);
            Assert.Equal(@"C:\data", WinUiPathPickerLogic.Map(Directory(currentPath: @"C:\data\")).StartFolder);

            // 根目录去掉唯一的分隔符就只剩驱动器号（"C:"），那不是路径，比原样更错。
            Assert.Equal(@"C:\", WinUiPathPickerLogic.Map(Directory(currentPath: @"C:\")).StartFolder);
        }

        [Fact]
        public void 当前路径为空或算不出来时起始文件夹是空串()
        {
            Assert.Equal(string.Empty, WinUiPathPickerLogic.Map(File(currentPath: string.Empty)).StartFolder);
            Assert.Equal(string.Empty, WinUiPathPickerLogic.Map(Directory(currentPath: null!)).StartFolder);

            // 用户手打的半截路径 / 非法字符：不许把整次点击炸掉。
            Assert.Equal(string.Empty, WinUiPathPickerLogic.Map(File(currentPath: "a<b>c")).StartFolder);
        }

        [Fact]
        public void 标题与Kind原样带过去()
        {
            WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(
                File(filter: "", title: "挑一个文件"));

            Assert.Equal("挑一个文件", options.Title);
            Assert.Equal(UiPathPickerKind.File, options.Kind);
            Assert.False(options.IsDirectory);
            Assert.Equal(string.Empty, WinUiPathPickerLogic.Map(File()).Title);
        }

        [Fact]
        public void 文件类型序列恒非空()
        {
            // 这一条把"退化"钉成不变量：任何输入都不许给平台一个空集合。
            string[] shapes = new string[]
            {
                string.Empty,
                "   ",
                "|",
                "*.|*. ",
                "只有一半|",
                "怪|???*",
            };

            for (int i = 0; i < shapes.Length; i++)
            {
                WinUiPathPickerOptions options = WinUiPathPickerLogic.Map(File(filter: shapes[i]));
                Assert.True(options.FileTypes.Count > 0, "第 " + i + " 种形状翻出了空集合：" + shapes[i]);
            }
        }

        [Fact]
        public void 请求为空时抛而不是返回一份半成品参数()
        {
            // 抛出去由壳层接住并报"发起失败"（不投回调）——这里不能吞掉，吞掉就是假成功。
            Assert.Throws<ArgumentNullException>(() => WinUiPathPickerLogic.Map(null!));
        }
    }
}
