// 分层那条线：A 层（纯逻辑层）里不许出现任何 Avalonia 框架类型。
//
// 这条线是这条腿的设计核心：
//   A 层 = 内核接线 + 坐标口径 + 事件出口（不依赖 Avalonia，可以在没有框架运行时的进程里被完整测）；
//   B 层 = Avalonia 控件（薄薄一层翻译）。
// 线一旦被越过，A 层就没法在无头环境里测了——而这条腿最重要的断言全在 A 层。
//
// 这条断言是**源码级**的（反射看不见"文件里有没有 Avalonia 类型"），
// 所以 csproj 把 A 层那两份源码拷到了输出目录，断言针对的就是仓库里那一份文件本身。

using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using OODD.Ui.Hosting;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    public sealed class HostLayeringTests
    {
        /// <summary>A 层的源文件（由 csproj 拷到输出目录）。</summary>
        private static readonly string[] LayerAFiles =
        {
            Path.Combine("LayerA", "AvaloniaPropertyGridHost.cs"),
            Path.Combine("LayerA", "AvaloniaHostGeometry.cs"),
        };

        /// <summary>
        /// A 层里不许出现 Avalonia 框架命名空间（去掉注释之后）。
        /// </summary>
        [Fact]
        public void A层里没有Avalonia框架类型()
        {
            foreach (string file in LayerAFiles)
            {
                string code = StripComments(ReadSource(file));

                Match match = Regex.Match(code, @"\bAvalonia\s*\.\s*[A-Z]");
                Assert.True(!match.Success,
                    file + " 里出现了 Avalonia 框架类型引用：" +
                    (match.Success ? match.Value : string.Empty) +
                    "。A 层必须完全不依赖 Avalonia 运行时。");
            }
        }

        /// <summary>
        /// A 层里不许有 <c>using Avalonia…</c>。
        /// </summary>
        [Fact]
        public void A层里没有Avalonia的using()
        {
            foreach (string file in LayerAFiles)
            {
                string code = StripComments(ReadSource(file));
                Match match = Regex.Match(code, @"^\s*using\s+Avalonia\s*[;.]", RegexOptions.Multiline);
                Assert.True(!match.Success, file + " 里引入了 Avalonia 命名空间");
            }
        }

        /// <summary>
        /// A 层的两个公开类型都不引用任何 Avalonia 类型的成员（运行时证据）。
        /// </summary>
        [Fact]
        public void A层的公开类型不引用Avalonia类型()
        {
            Type[] layerATypes =
            {
                typeof(AvaloniaPropertyGridHost),
                typeof(AvaloniaHostGeometry),
            };

            foreach (Type type in layerATypes)
            {
                MemberInfo[] members = type.GetMembers(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);

                foreach (MemberInfo member in members)
                {
                    Type? memberType = TypeOf(member);
                    if (memberType == null) continue;

                    Assert.True(!IsAvaloniaType(memberType),
                        "A 层的成员上出现了 Avalonia 类型：" + type.Name + "." + member.Name + " : " + memberType.FullName);
                }
            }
        }

        /// <summary>
        /// A 层的宿主只继承内核的基座：它没有别的框架基类。
        /// </summary>
        [Fact]
        public void A层宿主只继承内核基座()
        {
            Type? baseType = typeof(AvaloniaPropertyGridHost).BaseType;
            Assert.Equal(typeof(UiHostBase), baseType);
        }

        /// <summary>
        /// 选择器那半份确实带框架类型（同一套扫描器的正对照）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// AvaloniaPropertyGridHost 现在是 partial：主文件零框架类型，
        /// AvaloniaPropertyGridHost.PathPicker.cs 那一半绕不开
        /// <c>Avalonia.Platform.Storage.IStorageProvider</c>——活判据要的原料就是窗口上的 provider，
        /// 委托签名点不到它就没有 CanPick。劈成两半之后这条分界线还剩什么？还剩它真正保护的东西：
        /// **不需要 Avalonia 的 App / 窗口实例**（假 provider 就能无头测完整条链，
        /// 见 PathPickerHostTests）。
        /// </para>
        /// <para>
        /// 这一条断言是给那两条"扫不到"配的负对照：如果扫描器哪天失效了（或者有人把例外扩到主文件上），
        /// 这一份必须扫得到，否则零结果断言就是空转。
        /// </para>
        /// </remarks>
        [Fact]
        public void 选择器那半份确实带框架类型()
        {
            string code = StripComments(ReadSource(Path.Combine("LayerB", "AvaloniaPropertyGridHost.PathPicker.cs")));

            Match match = Regex.Match(code, @"\bAvalonia\s*\.\s*[A-Z]");
            Assert.True(match.Success,
                "同一套扫描器在选择器那半份上扫不到框架类型，说明扫描器已经失效——"
                + "上面两条 A 层的『扫不到』断言也就跟着失去了意义。");
        }

        /// <summary>取成员的类型。</summary>
        /// <param name="member">成员。</param>
        /// <returns>类型；取不到时为空。</returns>
        private static Type? TypeOf(MemberInfo member)
        {
            var property = member as PropertyInfo;
            if (property != null) return property.PropertyType;

            var field = member as FieldInfo;
            if (field != null) return field.FieldType;

            var method = member as MethodInfo;
            if (method != null) return method.ReturnType;

            return null;
        }

        /// <summary>类型是不是 Avalonia 框架里的。</summary>
        /// <param name="type">类型。</param>
        /// <returns>是不是。</returns>
        private static bool IsAvaloniaType(Type type)
        {
            string? name = type.Assembly.GetName().Name;
            return name != null && name.StartsWith("Avalonia", StringComparison.Ordinal);
        }

        /// <summary>读 A 层源码。</summary>
        /// <param name="relative">相对输出目录的路径。</param>
        /// <returns>源码文本。</returns>
        private static string ReadSource(string relative)
        {
            string path = Path.Combine(AppContext.BaseDirectory, relative);
            Assert.True(File.Exists(path), "输出目录里找不到 A 层源码：" + path);
            return File.ReadAllText(path);
        }

        /// <summary>去掉注释：注释里提到框架名字不算依赖。</summary>
        /// <param name="source">源码。</param>
        /// <returns>去掉注释后的源码。</returns>
        private static string StripComments(string source)
        {
            string withoutBlock = Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline);
            return Regex.Replace(withoutBlock, @"//[^\n]*", " ");
        }
    }
}
