// 「路径选择请求 → MAUI 这侧真能表达的东西」的映射，纯逻辑。
//
// 为什么这一份映射必须单独存在、还必须把"丢了什么"写成数据：
// MAUI 8.0.82 的 `Microsoft.Maui.Storage.PickOptions` 实测只有两个槽位
// （证据：编译本腿壳层时 `options.Title / options.AllowedFileTypes / options.Captive`
//  全部报 CS1061「PickOptions 未包含 … 的定义」，而 `PickerTitle` 与 `FileTypes` 编译通过；
//  另反安装包 `microsoft.maui.essentials/8.0.82/lib/net8.0-windows10.0.19041` 核对过类型形状）：
//   · `PickerTitle`（string?）——官方文档写明"only used on the Android platform"，Windows 后端直接忽略；
//   · `FileTypes`（FilePickerFileType?）——内部是一张 `DevicePlatform → 模式表`，
//     Windows 取 `DevicePlatform.WinUI` 那一格，取值形如 `".png"`、`".pdf"`（点号开头、不带星号），
//     且 `Value` 读的是**当前平台**那一格，缺格会抛 `PlatformNotSupportedException`；
//     这个类型没有"每组过滤器的显示名"，所有模式最后会被并成一个扁平列表。
// 于是内核契约里的 `Title` / `Filter` 名称段 / `CurrentPath` 有的能表达、有的表达不了。
// 把落差写成注释是不够的——注释会撒谎也不会被测到。这里把它变成 `Omissions`，
// 每条都能被无头断言打一遍（见 PathPickerHostTests / MauiPathPickerLogicTests）。
//
// "全部文件"这一条是实测出来的规则，不是猜的：
// MAUI 的 Windows 实现把每个模式过一遍 `FileExtensions.Clean`（`TrimStart('*')` → `TrimStart('.')` → 再补一个 '.'），
// 所以 `*.txt` → `.txt`（正常），但 `*.*` → `.*`、`*` → `.`——**都不是** Windows 那套选择器
// 表示"所有文件"的记号（那个记号是裸 `*`）。同一个实现里还有一条兜底：
// 清洗后一个模式都不剩时，它自己往 `FileTypeFilter` 里加 `*`。
// 因此本类的规则是：见到"全部文件"级别的模式就**整条限制不给**（`Extensions` 留空，
// 壳层据此把 `FileTypes` 保持为 null），让后端走它自己的 `*` 兜底。
// 把 `*.*` 原样塞进去会得到一个"只能选带点文件名"的怪过滤器。
//
// 目录请求这一条同样以实盘为准（与"MAUI 8 的 FolderPicker 只支持 Windows / macOS"这个说法不一致）：
// `Microsoft.Maui.Storage.FolderPicker` 在 8.0.82 **根本不存在**——编译时报
// CS0103「当前上下文中不存在名称 "FolderPicker"」，且该版本包内所有资产（含 net8.0-windows、
// 连 10.0.20 那一线）都搜不到 `FolderPicker` / `FolderResult` 这两个类型名。
// 所以目录请求只有两条活路：不接（那就不能画按钮，否则就是点了没反应的假功能），
// 或者由**平台层**自己开目录选择器。本腿锁死在 `net8.0-windows10.0.19041.0`，
// 平台层就是 WinUI 的 `Windows.Storage.Pickers.FolderPicker`（壳层已引用 WindowsAppSDK，
// 实测编译通过，且 MAUI 自己的文件选择器在 Windows 上走的正是同一条 WinUI 通道）。
// 这条能力由调用方声明（`platformFolderPickerAvailable`）：不声明就用不了目录，
// 计划里 `CanServe` 为 false，壳层据此报"发起失败"而不是画一个死按钮。

using System;
using System.Collections.Generic;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>
    /// 一次请求里被 MAUI 这侧丢掉的一项，以及丢掉的原因。
    /// 存在理由是"落差可核对"：样例与测试都能读出丢了什么，不靠注释。
    /// </summary>
    public sealed class MauiPathPickerOmission
    {
        /// <summary>构造一条丢弃记录。</summary>
        /// <param name="item">丢掉的请求项名字（如 <c>Title</c> / <c>CurrentPath</c> / 具体模式）。</param>
        /// <param name="reason">为什么丢（平台事实，不是偏好）。</param>
        public MauiPathPickerOmission(string item, string reason)
        {
            Item = item ?? string.Empty;
            Reason = reason ?? string.Empty;
        }

        /// <summary>丢掉的请求项。</summary>
        public string Item { get; }

        /// <summary>丢弃原因。</summary>
        public string Reason { get; }
    }

    /// <summary>
    /// 映射结果：MAUI 这侧真能表达的形状。
    /// 字段名刻意贴着 <c>PickOptions</c>（<see cref="PickerTitle"/>），
    /// 壳层只做"照着填"，不再做判断。
    /// </summary>
    public sealed class MauiPathPickerPlan
    {
        private readonly List<MauiPathPickerOmission> _omissions = new List<MauiPathPickerOmission>();

        internal MauiPathPickerPlan(
            bool canServe,
            bool isDirectory,
            string? pickerTitle,
            IReadOnlyList<string> extensions,
            IReadOnlyList<MauiPathPickerOmission> omissions)
        {
            CanServe = canServe;
            IsDirectory = isDirectory;
            PickerTitle = pickerTitle;
            Extensions = extensions;
            _omissions.AddRange(omissions);
        }

        /// <summary>这次请求 MAUI 这侧到底服不服务。false ⇒ 壳层必须报"发起失败"，不得回调。</summary>
        public bool CanServe { get; }

        /// <summary>是不是目录请求（决定壳层走 WinUI 目录选择器还是 MAUI 文件选择器）。</summary>
        public bool IsDirectory { get; }

        /// <summary>
        /// 给 <c>PickOptions.PickerTitle</c> 的值；null 表示不填。
        /// 填了也不保证显示（Windows 后端忽略它），这条已记进 <see cref="Omissions"/>。
        /// </summary>
        public string? PickerTitle { get; }

        /// <summary>
        /// 给 <c>FilePickerFileType</c> 的 Windows 模式表，形如 <c>.txt</c>。
        /// 空表 = 不给任何限制（壳层据此把 <c>PickOptions.FileTypes</c> 留 null，由后端补 <c>*</c>）。
        /// </summary>
        public IReadOnlyList<string> Extensions { get; }

        /// <summary>这次映射丢掉的项。</summary>
        public IReadOnlyList<MauiPathPickerOmission> Omissions
        {
            get { return _omissions; }
        }

        /// <summary>有没有某一项被丢掉（按 <see cref="MauiPathPickerOmission.Item"/> 精确匹配）。</summary>
        /// <param name="item">请求项名字。</param>
        /// <returns>是否出现在丢弃清单里。</returns>
        public bool HasOmission(string item)
        {
            for (int i = 0; i < _omissions.Count; i++)
            {
                if (string.Equals(_omissions[i].Item, item, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }

    /// <summary>请求 → 计划的映射。纯函数，无框架类型，可被无头自检直接打。</summary>
    public static class MauiPathPickerLogic
    {
        /// <summary>被丢弃项：对话框标题（Windows 后端不显示）。</summary>
        public const string OmissionTitle = "Title";

        /// <summary>被丢弃项：起始目录（<c>PickOptions</c> 没有这个槽位）。</summary>
        public const string OmissionCurrentPath = "CurrentPath";

        /// <summary>被丢弃项：过滤器组的显示名（<c>FilePickerFileType</c> 只有模式，没有名字）。</summary>
        public const string OmissionFilterNames = "Filter.Name";

        /// <summary>被丢弃项：目录请求在平台层没有目录选择器时整个不予服务。</summary>
        public const string OmissionDirectoryUnsupported = "Kind.Directory";

        /// <summary>被丢弃项："全部文件"模式（原样交给 MAUI 会被清洗成 <c>.*</c> / <c>.</c> 这种怪过滤器）。</summary>
        public const string OmissionAllFilesPattern = "*.*";

        /// <summary>
        /// 表示"所有文件"的模式集合。这几个都要走"整条限制不给"那条路，不能原样交出去。
        /// 判定只看整条模式串（分段之后），带名字的写法（"全部文件|*.*"）里只有后半段会进到这里。
        /// </summary>
        private static readonly string[] AllFilesPatterns = { "*.*", "*", ".*" };

        /// <summary>
        /// 把一次请求映射成 MAUI 8.0.82 能表达的计划。
        /// </summary>
        /// <param name="request">内核给的请求。null 按"什么都没给"处理，仍然产出计划（不可服务）。</param>
        /// <param name="platformFolderPickerAvailable">
        /// 平台层能不能开目录选择器。本腿（net8.0-windows）的壳层给 true（WinUI FolderPicker）；
        /// 给 false 时目录请求的 <see cref="MauiPathPickerPlan.CanServe"/> 为 false——
        /// 这正是"不画死按钮"的那道闸：壳层注入委托的前提就是两个 Kind 都能服务。
        /// </param>
        /// <returns>计划。</returns>
        public static MauiPathPickerPlan Build(UiPathPickerRequest? request, bool platformFolderPickerAvailable)
        {
            var omissions = new List<MauiPathPickerOmission>();
            if (request == null)
            {
                omissions.Add(new MauiPathPickerOmission("Request", "请求为空，什么都表达不了。"));
                return new MauiPathPickerPlan(false, false, null, Array.Empty<string>(), omissions);
            }

            bool isDirectory = request.Kind == UiPathPickerKind.Directory;

            // 标题：槽位有，但 Windows 后端不显示。照填，同时把"可能不显示"记下来。
            string title = request.Title ?? string.Empty;
            string? pickerTitle = title.Length > 0 ? title : null;
            if (title.Length > 0)
            {
                omissions.Add(new MauiPathPickerOmission(
                    OmissionTitle, "PickerTitle 有槽位但 Windows 后端不显示它（文档写明只用于 Android）。"));
            }

            // 起始目录：PickOptions 只有 PickerTitle / FileTypes 两个槽位，没有起始位置；
            // Windows 那侧的实现又把 ViewMode / SuggestedStartLocation 写死，无从赋值。
            if (!string.IsNullOrEmpty(request.CurrentPath))
            {
                omissions.Add(new MauiPathPickerOmission(
                    OmissionCurrentPath,
                    "PickOptions 没有起始目录槽位，Windows 后端也不接受外部指定的起始位置；对话框停在系统记着的上一次位置。"));
            }

            IReadOnlyList<string> extensions = BuildExtensions(request, omissions);

            if (isDirectory)
            {
                // 目录选择器不吃扩展名（契约就这么定的），过滤器整条作废。
                if (extensions.Count > 0)
                {
                    omissions.Add(new MauiPathPickerOmission("Filter", "目录选择器不按扩展名过滤，过滤器整条丢弃。"));
                    extensions = Array.Empty<string>();
                }

                if (!platformFolderPickerAvailable)
                {
                    omissions.Add(new MauiPathPickerOmission(
                        OmissionDirectoryUnsupported,
                        "MAUI 8.0.82 没有 Microsoft.Maui.Storage.FolderPicker（实测 CS0103）；"
                        + "平台层没有目录选择器时这次请求不能发起，据此不画按钮才是诚实的做法。"));
                    return new MauiPathPickerPlan(false, true, pickerTitle, extensions, omissions);
                }
            }

            return new MauiPathPickerPlan(true, isDirectory, pickerTitle, extensions, omissions);
        }

        /// <summary>
        /// 把 WinForms 语法的过滤器串清洗成 MAUI 的 Windows 模式表（<c>.txt</c> 这种点号形式）。
        ///
        /// 拆分一律走内核的 <see cref="UiPathPickerRequest.ParseFilters"/>，这里不重发明切法；
        /// 本函数只负责"平台表达不了的写法怎么办"：
        ///   · 一条 Pattern 里可以有 <c>;</c> 分隔的多个模式，逐个清洗后并进同一张表
        ///     （MAUI 那边本来就是所有模式合成一个扁平列表，没有分组可言）；
        ///   · 出现"全部文件"级别的模式 ⇒ 整张表清空（让后端用它自己的 <c>*</c> 兜底），
        ///     而不是把 <c>.*</c> 交出去；
        ///   · 大小写不敏感去重（Windows 的扩展名不分大小写，重复项会让扁平列表里出现两行同名）。
        /// </summary>
        /// <param name="request">请求。</param>
        /// <param name="omissions">丢弃清单（本函数往里追加）。</param>
        /// <returns>清洗后的模式表，可能为空。</returns>
        private static IReadOnlyList<string> BuildExtensions(
            UiPathPickerRequest request,
            List<MauiPathPickerOmission> omissions)
        {
            IReadOnlyList<UiPathFilter> filters = request.ParseFilters();
            if (filters.Count == 0) return Array.Empty<string>();

            bool sawName = false;
            bool sawAllFiles = false;
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < filters.Count; i++)
            {
                UiPathFilter filter = filters[i];
                if (!string.IsNullOrEmpty(filter.Name)) sawName = true;

                string[] parts = filter.Pattern.Split(';');
                for (int p = 0; p < parts.Length; p++)
                {
                    string raw = parts[p];
                    if (IsAllFilesPattern(raw))
                    {
                        sawAllFiles = true;
                        continue;
                    }

                    string normalized = NormalizePattern(raw);
                    if (normalized.Length == 0) continue;
                    if (seen.Add(normalized)) result.Add(normalized);
                }
            }

            if (sawAllFiles)
            {
                omissions.Add(new MauiPathPickerOmission(
                    OmissionAllFilesPattern,
                    "全部文件级别的模式（*.* / *）原样交给 MAUI 会被清洗成 .* 或 . 这种怪过滤器，"
                    + "所以整条限制不给，让后端自己补 *。"));
                return Array.Empty<string>();
            }

            if (sawName && filters.Count > 0)
            {
                omissions.Add(new MauiPathPickerOmission(
                    OmissionFilterNames,
                    "FilePickerFileType 只有模式表、没有每组过滤器的显示名，Windows 后端还会把所有模式并成一个扁平列表；"
                    + "所以「文本|*.txt」里的「文本」这两个字在对话框里不会出现。"));
            }

            return result;
        }

        /// <summary>
        /// 是不是"全部文件"级别的写法。判定按清洗前的原文做，
        /// 因为 MAUI 自己的清洗规则（去星号、去点、再补一个点）会把这几个都变成不同的怪东西。
        /// </summary>
        /// <param name="pattern">原始模式串。</param>
        /// <returns>是否属于"全部文件"。</returns>
        public static bool IsAllFilesPattern(string? pattern)
        {
            // netstandard2.0 的 IsNullOrWhiteSpace 没有 [NotNullWhen] 标注，
            // 拿它当"非空"证据编译器不认（CS8602），所以这里一律先落到一个非空局部量上。
            string candidate = pattern ?? string.Empty;
            if (candidate.Trim().Length == 0) return false;

            string trimmed = candidate.Trim();
            for (int i = 0; i < AllFilesPatterns.Length; i++)
            {
                if (string.Equals(trimmed, AllFilesPatterns[i], StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>
        /// 单个模式 → MAUI 的 Windows 写法（点号开头的扩展名；大小写原样保留——
        /// MAUI 自己的清洗只动星号与点、不动大小写，去重则在 <see cref="BuildExtensions"/>
        /// 里按大小写不敏感做，所以 "*.txt" 与 "*.TXT" 只留先到的那条，原样交出去）。
        /// 口径与 MAUI 自己的 <c>FileExtensions.Clean</c> 一致（剥掉前导 <c>*</c> 与 <c>.</c>，再补一个 <c>.</c>），
        /// 在这里先算一遍，是为了让"交出去的是什么"能被无头断言看到，而不是等平台内部换算。
        /// </summary>
        /// <param name="pattern">原始模式串（<c>*.txt</c> / <c>.txt</c> / <c>txt</c>）。</param>
        /// <returns>点号形式的模式；无法表达时返回空串。</returns>
        public static string NormalizePattern(string? pattern)
        {
            string candidate = pattern ?? string.Empty;
            string trimmed = candidate.Trim();
            if (trimmed.Length == 0) return string.Empty;

            trimmed = trimmed.TrimStart('*');
            trimmed = trimmed.TrimStart('.');
            if (trimmed.Length == 0) return string.Empty;

            // 带目录或通配的中间段（"a*b.txt" 这种）平台过滤器表达不了，整条丢。
            if (trimmed.IndexOf('*') >= 0 || trimmed.IndexOf('?') >= 0) return string.Empty;

            return "." + trimmed;
        }
    }
}
