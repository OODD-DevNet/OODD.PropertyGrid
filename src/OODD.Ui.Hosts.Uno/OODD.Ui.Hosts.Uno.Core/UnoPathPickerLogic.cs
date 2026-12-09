// Uno 宿主适配 · 路径选择器参数映射（纯逻辑，A 层）。
//
// 为什么单独成文件（而不是在 B 层就地拆竖线串）：
//   Uno 这条腿跑在 WinUI flavor（Uno.WinUI 5.6.99）的桌面 Skia.Wpf 头上，
//   原生选择器是 Windows.Storage.Pickers.FileOpenPicker / FolderPicker，
//   它们要求的是 WinRT 口径的 FileTypeFilter——与内核给的 WinForms 语法
//   （名称|模式|名称|模式，模式里还能用 ';' 并列多条）完全不是一回事。
//   A 层编在 netstandard2.0，编译器写不出 Windows.Storage.Pickers 这些类型，
//   所以能写成纯函数的"请求 → 中立参数"翻译必须留在这里，并被无头测试直接打到。
//   B 层只负责 new 真选择器、把下面这份中立参数原样喂进去。
//
// 本文件的每一条规则都是**实测**出来的（见交付报告的取证段），不是照抄 WinRT 文档：
//   取证来源：ilspycmd 反编译 uno.winui.runtime.skia.wpf 5.6.99 的
//   Uno.Extensions.Storage.Pickers.FileOpenPickerExtension.OpenPickerAsync——
//   它逐条读 FileTypeFilter，对每一项：
//     · 等于 "*"      → 拼成对话框的 "All|*"（全文件），并把它设为默认项；
//     · 其它任何串 text → 拼成 "|text|*text"（显示名 = text，过滤 = 星号+text）。
//   也就是说：这一头的每一项被当成"不带星号、以点开头的扩展名"（.txt），
//   星号由实现自己补；而 "所有文件" 的唯一写法是字面量 "*"。
//   另据 FileOpenPicker.ValidateConfiguration（反编译 Uno.dll）：
//     FileTypeFilter 为空会抛 InvalidOperationException("You must provide at least a
//     general file type filter ('*')")。所以文件选择器**永远不能交空表**。

using System;
using System.Collections.Generic;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>
    /// Uno 这侧能表达的中立路径选择参数。由 <see cref="UnoPathPickerLogic.Map"/> 产出，
    /// B 层据此填 FileOpenPicker / FolderPicker。本类型不含任何 Uno / WinRT 类型。
    /// </summary>
    public sealed class UnoPathPickerOptions
    {
        internal UnoPathPickerOptions(
            UiPathPickerKind kind,
            bool isFile,
            string startFolderPath,
            IReadOnlyList<string> fileTypeFilter,
            string title)
        {
            Kind = kind;
            IsFile = isFile;
            StartFolderPath = startFolderPath;
            FileTypeFilter = fileTypeFilter;
            Title = title;
        }

        /// <summary>挑文件还是目录（原样透传，供 B 层分派两个选择器）。</summary>
        public UiPathPickerKind Kind { get; }

        /// <summary>是否为文件选择（Kind == File）。目录选择为 false。</summary>
        public bool IsFile { get; }

        /// <summary>
        /// 起始文件夹（尽力算出的目录路径，可能为空串）。
        /// </summary>
        /// <remarks>
        /// **本头无法应用**——实测：FileOpenPicker / FolderPicker 在 Uno 的 Skia.Wpf 头上
        /// 只有 SuggestedStartLocation（一个 PickerLocationId 已知文件夹枚举），
        /// 没有"任意路径起始目录"的入口（反编译 FileOpenPickerExtension / FolderPickerExtension：
        /// 二者都只把 SuggestedStartLocation 映射到 SHGetKnownFolderPath / GetFolderPath）。
        /// 这里仍算出目录，是为了①让"停在当前路径旁"这条内核意图在测试里可见、可断言，
        /// ②将来这条头补上路径入口时 B 层直接用，不必再算一遍。B 层当前据注释刻意不喂它。
        /// </remarks>
        public string StartFolderPath { get; }

        /// <summary>
        /// 翻好的 WinRT FileTypeFilter 序列：每项是不带 ';' 的单模式、以点开头的扩展名（".txt"），
        /// 或"全文件"哨兵 <see cref="UnoPathPickerLogic.AllFilesToken"/>。
        /// 目录选择恒为空表（FolderPicker 不读过滤器）。
        /// </summary>
        public IReadOnlyList<string> FileTypeFilter { get; }

        /// <summary>对话框标题（原样透传）。</summary>
        /// <remarks>
        /// **本头无法应用**——实测：Skia.Wpf 的 FileOpenPickerExtension 从不给底层
        /// OpenFileDialog 设 Title，FolderPickerExtension 亦然；WinRT 选择器面也没有标题属性。
        /// 保留字段只为让内核意图在映射层可见，B 层当前不喂。
        /// </remarks>
        public string Title { get; }
    }

    /// <summary>把内核的路径选择请求翻译成 Uno 这侧的中立参数（纯函数，无头可测）。</summary>
    public static class UnoPathPickerLogic
    {
        /// <summary>
        /// "所有文件"在 Uno 的 Skia.Wpf FileOpenPicker 上的唯一写法：字面量 "*"。
        /// 不是内核常见的 "*.*"——反编译实测：只有 "*" 会翻成对话框的 "All|*"，
        /// "*.*" 会被当成扩展名拼成 "**.*"，是个坏过滤器。
        /// </summary>
        public const string AllFilesToken = "*";

        /// <summary>
        /// 翻译一次请求。
        /// </summary>
        /// <param name="request">内核请求（只读其 Kind / CurrentPath / Filter / Title）。</param>
        /// <returns>中立参数。<paramref name="request"/> 为 null 时按"空请求"处理（文件、全文件、无起点）。</returns>
        public static UnoPathPickerOptions Map(UiPathPickerRequest? request)
        {
            UiPathPickerKind kind = request == null ? UiPathPickerKind.File : request.Kind;
            string currentPath = request == null ? string.Empty : (request.CurrentPath ?? string.Empty);
            string title = request == null ? string.Empty : (request.Title ?? string.Empty);

            bool isFile = kind == UiPathPickerKind.File;

            // 起点目录（本头用不上，见 UnoPathPickerOptions.StartFolderPath 的备注）：
            //   文件 → 取其所在目录；目录 → 路径本身。
            string startFolder = isFile ? DirectoryOf(currentPath) : currentPath;

            IReadOnlyList<string> filter = isFile
                ? BuildFileTypesFilter(request)
                : (IReadOnlyList<string>)EmptyFilters;

            return new UnoPathPickerOptions(kind, isFile, startFolder, filter, title);
        }

        private static readonly string[] EmptyFilters = new string[0];

        /// <summary>
        /// 把 WinForms 语法的 Filter 翻成 WinRT FileTypeFilter 序列。
        /// 规则与丢弃/退化全部来自反编译实测，逐条如下：
        ///   1. 拆分只用内核的 <see cref="UiPathPickerRequest.ParseFilters"/>，本层绝不再切竖线；
        ///   2. 一条 UiPathFilter 的 Pattern 可能用 ';' 并列多条模式（WinForms 允许），
        ///      WinRT 的每一项只认不带 ';' 的单模式 ⇒ 按 ';' 再拆成多项；
        ///   3. 名字（UiPathFilter.Name）整条丢弃：WinRT FileTypeFilter 没有显示名，
        ///      Skia.Wpf 实现是拿扩展名本身当显示名，给了也没处放；
        ///   4. "*.*" / "*" / "." 一律归一成 <see cref="AllFilesToken"/>（全文件），去重；
        ///   5. 其余模式去掉前导 '*'，保证以 '.' 开头（".txt"），星号由实现补；
        ///   6. 拆完为空（请求没给过滤器）⇒ 兜底成 [<see cref="AllFilesToken"/>]，
        ///      因为文件选择器交空表会抛（见文件头 ValidateConfiguration 那条）。
        /// </summary>
        private static IReadOnlyList<string> BuildFileTypesFilter(UiPathPickerRequest? request)
        {
            var result = new List<string>();
            if (request != null)
            {
                IReadOnlyList<UiPathFilter> parsed = request.ParseFilters();
                for (int i = 0; i < parsed.Count; i++)
                {
                    AddPatterns(result, parsed[i].Pattern);
                }
            }

            if (result.Count == 0)
            {
                result.Add(AllFilesToken);
            }

            return result;
        }

        /// <summary>把一条（可能含 ';' 的）模式串拆成多个 WinRT 项，逐条归一后去重追加。</summary>
        private static void AddPatterns(List<string> into, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return;

            string[] parts = pattern!.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string token = NormalizePattern(parts[i]);
                if (token.Length == 0) continue;
                if (into.IndexOf(token) >= 0) continue;   // 去重：同一条 "*.txt;*.txt" 或跨过滤器重名都只留一份
                into.Add(token);
            }
        }

        /// <summary>
        /// 单条 WinForms 模式 → 单个 WinRT FileTypeFilter 项；空串表示"这条丢弃"。
        /// </summary>
        private static string NormalizePattern(string rawPart)
        {
            string s = (rawPart ?? string.Empty).Trim();
            if (s.Length == 0) return string.Empty;

            // 规则 4：全文件的三种常见写法归一成 "*"。
            if (string.Equals(s, "*.*", StringComparison.Ordinal)
                || string.Equals(s, "*", StringComparison.Ordinal)
                || string.Equals(s, ".", StringComparison.Ordinal))
            {
                return AllFilesToken;
            }

            // 规则 5：去掉前导 '*'（Skia.Wpf 实现会自己补回 '*'）。
            if (s[0] == '*') s = s.Substring(1);

            if (s.Length == 0) return AllFilesToken;   // 剥完星号什么都不剩，退回全文件

            // 保证以 '.' 开头：扩展名口径，实现据此拼出 "*.ext"。
            if (s[0] != '.') s = "." + s;

            return s;
        }

        /// <summary>取路径所在目录；无分隔符或以分隔符结尾时返回空串（起点交给平台默认）。</summary>
        private static string DirectoryOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;

            int slash = path.LastIndexOf('\\');
            int fwd = path.LastIndexOf('/');
            int idx = slash > fwd ? slash : fwd;
            if (idx <= 0) return string.Empty;   // 没有分隔符，或根（"\x" 这种）都不当目录用
            return path.Substring(0, idx);
        }
    }
}
