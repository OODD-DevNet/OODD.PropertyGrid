// WinUI 3 宿主适配 · 原生路径选择器的**映射逻辑**（纯逻辑侧，可无头测试）。
//
// 为什么要有这一层：本腿真正能弹对话框的代码在框架壳（net9.0-windows10.0.19041.0），
// 无头测试进程根本不加载 WinUI 运行时（见 WinUiPropertyGridHost.cs 文件头那条分界线断言）。
// 于是"请求 → 平台参数"的翻译如果写在壳里，就等于没有任何一条断言能打到它。
// 本类把这份翻译整个拎出来，形状与本腿既有的 WinUiPopupLayerLogic / WinUiImeBridgePolicy 一致：
// 壳里只留"new 选择器 + 拿句柄 + await"这三件没法无头做的事。
//
// 三条实测出来的平台事实（WindowsAppSDK 1.7.260224002，由编译器实证，不是查文档背下来的）：
//   1. `FileOpenPicker` / `FolderPicker` 上**没有** `InitializeWithWindow` 这个方法
//      （CS1061）。窗口句柄只能通过 `WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd)`
//      这个静态入口打进去——它收 object，所以两条腿共用同一个调用形状。
//      不Initialize 的 picker 在 WinUI 3 上弹不出来，这是本腿必须接线的一步。
//   2. 文件类型那个集合的投影名是 `FileTypeFilter`（**单数**，类型 IList<string>），
//      元数据里的 `FileTypesFilter` 在 C# 侧不存在（CS1061）；
//      而且这个版本里**没有** `Windows.Storage.Pickers.FileTypeFilter` 那个静态助手表
//      （CS0234，所以 AllChronologicalFileTypes 之类一个都用不上）。
//      结论：能表达的就只有一串扩展名字符，全部映射规则只能落在本类里。
//   3. `FileOpenPicker` 上既没有 `StartLocation` 也没有 `SuggestedFolder`（CS1061），
//      唯一的位置入口是 `SuggestedStartLocation`，而它的类型是 `PickerLocationId`
//      （实测：赋值 int 会报 CS0266 并把真类型名打出来）——那是"已知库"的枚举，不是路径。
//      同理 Title / CommitButtonLabel 也不在 FileOpenPicker 上（CS1061）。
//      所以本类算出来的 StartFolder 与 Title 是**中性输出**：壳层拿不到能落地它们的 API，
//      照原样丢掉。丢掉这件事必须能被看见，因此写在这里而不是藏在壳的一段 if 里。
//
// WinRT 只认"不带星号、不带分号的单个扩展名"（`*.txt` 要写成 `.txt`，全文件是单独一条 `*`），
// 所以本类的核心工作就是把契约里那套 WinForms 口径的过滤器翻过去。翻错的表现不是报错，
// 而是对话框里筛不出来 / 发起即抛，属于最难归因的一类，所以每条规则都有单测直接打。
//
// 一条纪律：**不许在这里再切一遍竖线串**。过滤器的拆分手只有契约那一份
// （UiPathPickerRequest.ParseFilters，src/OODD.Ui/Editors/IUiPathPickerService.cs），
// 本类只消费它给出的 (名称, 模式) 序列。
//
// 本文件按 netstandard2.0 的 API 面编写。

using System;
using System.Collections.Generic;
using System.IO;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>
    /// 本腿能表达的中立选择器参数（<see cref="WinUiPathPickerLogic.Map"/> 的输出）。
    /// </summary>
    public sealed class WinUiPathPickerOptions
    {
        /// <summary>文件还是目录（原样带过来，壳层据此选 FileOpenPicker / FolderPicker）。</summary>
        public UiPathPickerKind Kind { get; set; }

        /// <summary>起始文件夹（可能为空串）。见 <see cref="WinUiPathPickerLogic"/> 第 3 条实测事实：本腿落不了地。</summary>
        public string StartFolder { get; set; } = string.Empty;

        /// <summary>
        /// 翻成 WinRT 口径的文件类型序列（<c>.txt</c> 这种单个扩展名，全文件是 <c>*</c>）。
        /// 恒非空——空列表在本平台是"发起即抛"，所以退化规则替它兜了一条 <c>*</c>。
        /// </summary>
        public IReadOnlyList<string> FileTypes { get; set; } = new string[] { WinUiPathPickerLogic.AllFiles };

        /// <summary>对话框标题（空串 = 用平台默认）。见 <see cref="WinUiPathPickerLogic"/> 第 3 条实测事实：本腿落不了地。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>是不是目录请求。壳层拿它决定 new 哪个 picker。</summary>
        public bool IsDirectory
        {
            get { return Kind == UiPathPickerKind.Directory; }
        }
    }

    /// <summary>
    /// 请求 → 本腿中立参数的纯逻辑映射。没有一条判断需要 WinUI 才能测。
    /// </summary>
    public static class WinUiPathPickerLogic
    {
        /// <summary>WinRT 的"所有文件"写法：单独一条 <c>*</c>，不是 <c>*.*</c>。</summary>
        public const string AllFiles = "*";

        /// <summary>目录请求占位用的文件类型：FolderPicker 也要求这个集合非空，见 <see cref="MapFileTypes"/>。</summary>
        public static readonly string[] DirectoryPlaceholderFileTypes = new string[] { AllFiles };

        /// <summary>
        /// 把一次请求翻成本腿能表达的参数。
        /// </summary>
        /// <param name="request">内核给出的请求。</param>
        /// <returns>中立参数（Kind / StartFolder / FileTypes / Title）。</returns>
        /// <remarks>
        /// 这里只负责把四件事摆在一起，规则本体在 <see cref="MapFileTypes"/> 与
        /// <see cref="ComputeStartFolder"/>：映射错了的表现不是报错，而是对话框里筛不出东西
        /// 或发起即抛，所以规则要能被单测逐条打到，不能和"new 选择器"混在壳里。
        /// </remarks>
        /// <exception cref="ArgumentNullException">request 为 null。</exception>
        public static WinUiPathPickerOptions Map(UiPathPickerRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            return new WinUiPathPickerOptions
            {
                Kind = request.Kind,
                StartFolder = ComputeStartFolder(request.CurrentPath, request.Kind),
                FileTypes = MapFileTypes(request),
                Title = request.Title ?? string.Empty,
            };
        }

        /// <summary>
        /// 把 <see cref="UiPathPickerRequest.Filter"/> 翻成 WinRT 的文件类型序列。
        /// </summary>
        /// <param name="request">请求。</param>
        /// <returns>恒非空、恒无重复、顺序与过滤器串一致的类型序列。</returns>
        /// <remarks>
        /// 逐条口径（每条都有单测钉住）：
        /// <list type="number">
        /// <item><description>目录请求**忽略** Filter：目录选择器不按扩展名筛，
        /// 但平台那边这个集合仍要求非空，所以给一条 <c>*</c> 占位；</description></item>
        /// <item><description>拆分手只有契约那一份（<see cref="UiPathPickerRequest.ParseFilters"/>），
        /// 这里再 Split('|') 就是第二套真相；</description></item>
        /// <item><description>一条 Pattern 内部按 <c>;</c> 再拆：WinRT 一个集合项只能是一个扩展名，
        /// <c>"*.cs;*.vb"</c> 原样塞进去等于塞了一条平台认不出来的东西；</description></item>
        /// <item><description>归一失败的项**丢弃**（见 <see cref="NormalizeFileType"/>），
        /// 不是报错——用户手写的过滤器里出现 <c>src*.cs</c> 这种表达不了的形状时，
        /// 代价应该是少一个筛选项，而不是点一次按钮弹不出对话框；</description></item>
        /// <item><description>全空 ⇒ 退化一条 <c>*</c>：给空集合是"点了没反应"的来源，
        /// 宁可不筛。</description></item>
        /// </list>
        /// </remarks>
        public static IReadOnlyList<string> MapFileTypes(UiPathPickerRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            if (request.Kind == UiPathPickerKind.Directory)
            {
                return new string[] { AllFiles };
            }

            IReadOnlyList<UiPathFilter> filters = request.ParseFilters();
            var result = new List<string>();
            for (int i = 0; i < filters.Count; i++)
            {
                string[] pieces = filters[i].Pattern.Split(';');
                for (int p = 0; p < pieces.Length; p++)
                {
                    string type = NormalizeFileType(pieces[p]);
                    if (type.Length == 0) continue;
                    if (result.IndexOf(type) >= 0) continue;   // 保序去重：同一个扩展名出现两次只会让对话框多一行重复项
                    result.Add(type);
                }
            }

            if (result.Count == 0) result.Add(AllFiles);
            return result;
        }

        /// <summary>
        /// 单个模式 → 单个 WinRT 扩展名。
        /// </summary>
        /// <param name="pattern">一个模式（形如 <c>*.txt</c> / <c>.txt</c> / <c>txt</c> / <c>*.*</c>）。</param>
        /// <returns>翻好的类型串；返回空串表示这一项表达不了、应当丢弃。</returns>
        /// <remarks>
        /// 为什么要这么啰嗦：平台这边集合项只能是"一个扩展名"或"单独一条 <c>*</c>"，
        /// 而 WinForms 口径里同一个位置可以出现 <c>*.txt</c>、<c>*.tar.gz</c>、<c>txt</c>、<c>*.*</c>。
        /// 把 <c>*.txt</c> 原样塞进去是本项目最容易写错的一条：它不会在设值时报错，
        /// 只会在对话框里表现为"筛不出任何文件"。
        /// </remarks>
        public static string NormalizeFileType(string? pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return string.Empty;

            string text = pattern!.Trim();
            if (text.Length == 0) return string.Empty;

            // 全文件的三种常见写法折叠成平台那一条 *。
            if (text == "*" || text == "*.*" || text == "*.*.*") return AllFiles;

            if (text.StartsWith("*.", StringComparison.Ordinal))
            {
                string tail = text.Substring(2);
                // "*." 后面什么都没有 = 不是扩展名；还带星号 = 表达不了（*.a*b 这种通配中段）。
                if (tail.Length == 0 || tail.IndexOf('*') >= 0) return string.Empty;
                return "." + tail;
            }

            if (text.StartsWith(".", StringComparison.Ordinal))
            {
                string tail = text.Substring(1);
                if (tail.Length == 0 || tail.IndexOf('*') >= 0) return string.Empty;
                return text;
            }

            // 剩下的形状里凡是带星号的（src*.cs、*txt）都翻不出"单个扩展名"，丢弃。
            if (text.IndexOf('*') >= 0) return string.Empty;

            // 裸扩展名（txt）补上前导点：平台这边没有"不带点的扩展名"这种写法。
            return "." + text;
        }

        /// <summary>
        /// 由当前路径算起始文件夹。
        /// </summary>
        /// <param name="currentPath">单元格里的当前路径（可能是空串、相对路径、非法路径字符）。</param>
        /// <param name="kind">文件还是目录。</param>
        /// <returns>起始文件夹；算不出来时空串（= 不指定）。</returns>
        /// <remarks>
        /// <para>
        /// 口径：文件请求取它的父目录；目录请求取它自己（去掉一个尾分隔符，
        /// 否则 <c>C:\data\</c> 与 <c>C:\data</c> 会被当成两个不同的起点）。
        /// </para>
        /// <para>
        /// 退化：空串直接给空串；<see cref="Path.GetDirectoryName"/> 遇到非法字符会抛，
        /// 抛了就按"不指定起点"处理——这一格的值可能是用户手打的半截路径，
        /// 为它把整次点击炸掉不值得。
        /// </para>
        /// <para>
        /// 本腿落不了地（文件头第 3 条），但规则仍要算出来并被测：
        /// 它是这条腿与 Uno 腿（同一套 Windows.Storage.Pickers 面）唯一能共用的判断，
        /// 也是将来平台补出按路径设起点的 API 时唯一的接接口。
        /// </para>
        /// </remarks>
        public static string ComputeStartFolder(string? currentPath, UiPathPickerKind kind)
        {
            if (string.IsNullOrEmpty(currentPath)) return string.Empty;

            if (kind == UiPathPickerKind.File)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(currentPath);
                    return dir ?? string.Empty;
                }
                catch (Exception)
                {
                    // ArgumentException（非法字符）/ PathTooLongException / NotSupportedException 一律按"算不出来"处理。
                    return string.Empty;
                }
            }

            string text = currentPath!;

            // 只去掉**一个**尾分隔符，而且去掉后必须还是个路径：
            // 根目录（"C:\"）去掉唯一的分隔符只剩驱动器号 "C:"，那是盘符不是路径，比原样更错。
            if (text.Length > 1)
            {
                char last = text[text.Length - 1];
                if (last == Path.DirectorySeparatorChar || last == Path.AltDirectorySeparatorChar)
                {
                    string trimmed = text.Substring(0, text.Length - 1);
                    if (trimmed.Length > 0 && !trimmed.EndsWith(":", StringComparison.Ordinal))
                    {
                        return trimmed;
                    }
                }
            }

            return text;
        }
    }
}
