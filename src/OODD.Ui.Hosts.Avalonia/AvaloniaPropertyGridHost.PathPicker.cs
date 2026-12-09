// Avalonia 宿主适配 · 原生路径选择器（A 层里唯一被允许点名框架类型的那半份）。
//
// 为什么单开一个文件、还要用 partial 把类型劈成两半：
//   这条腿的分界线（"A 层不含任何 Avalonia 类型 ⇒ 内核接线 100% 可无头测"）是**按文件**划的
//   ——A 与 B 同住一个程序集，除了文件划分没有别的兑现方式，HostLayeringTests 扫的就是
//   AvaloniaPropertyGridHost.cs 与 AvaloniaHostGeometry.cs 这两份源码。
//   而选择器这一族偏偏绕不开 `Avalonia.Platform.Storage` 的类型名：契约要求 CanPick 是
//   "此刻拿不拿得到 provider"这个**活判据**，判据的原料就是窗口上的 `TopLevel.StorageProvider`，
//   挂进委托签名就必然要点名那个接口。写进主文件 = 当场拆掉那条线。
//   于是主文件继续零框架类型，这一半只放"必须点名 Avalonia 类型"的两处接线与映射。
//
//   劈开之后分层线还剩什么？还剩它真正保护的东西：**不需要 Avalonia 的 App / 窗口实例**。
//   本半份用的全是接口与普通 option 类（实测 11.3.18：`PickerOptions` / `FilePickerOpenOptions` /
//   `FolderPickerOpenOptions` / `FilePickerFileType` 都是可 new 可 set 的普通类），
//   而四个 storage 接口虽然被标了 [NotClientImplementable]（编译期真的拦，详见测试文件的替身一节），
//   运行时代理出来的假实现照样能被这条链正常调用——扩展方法只读接口成员，不认实现类。
//   所以拿一份假 provider 就能在无头进程里把整条链测完
//   （见 tests/OODD.Ui.Hosts.Avalonia.Tests/PathPickerHostTests.cs）。
//
// 后面三条异步腿（WinUI / Uno / MAUI）**不要照抄文件形状**：
//   它们的 A 层是独立程序集，且 tests/.../BoundaryTests.cs 直接读引用表断言
//   "A 层程序集不引用任何 UI 框架程序集"——劈成同一个程序集的两半等于当场违反。
//   那三条要么把这一族的实现放进框架壳层程序集、由 A 层只持一份 `IUiAsyncPathPickerService` 钩子，
//   要么把判据做成壳层注入的委托。要一起抄走的是**语义**，不是类型名：
//   · CanPick 落在"平台现在给不给得出 provider"，不是"这个类实现了接口"；
//   · BeginPick 返回 false 就一次回调都不投；返回 true 就恰好投一次；
//   · 续体（包括平台抛出来的那一条）统一归成"取消"，异常不许漏给调用方；
//   · 投递通道必须可注入，否则无头环境里根本没法断"回调晚到"这一段。

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Avalonia
{
    public sealed partial class AvaloniaPropertyGridHost
    {
        /// <summary>
        /// 取当前平台 provider 的解析器，由框架壳层注入。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 必须是**每次判定都重新解析**的委托，不是装配时抓的实例快照：
        /// 装配那一刻控件还没挂上窗口，<c>TopLevel.GetTopLevel</c> 必然给不出 provider，
        /// 抓快照就等于造一个"永远挑不了"的假实现（与 <see cref="PathEditor"/> 的
        /// <c>PickerResolver</c> 同一个理由）。
        /// </para>
        /// <para>
        /// <see cref="CanPick"/> 每一帧都会被按钮判定问一次，所以这个委托只做
        /// "拿窗口 + 读属性"这种常数级的动作；在里面开对话框、查磁盘都不许。
        /// </para>
        /// </remarks>
        public Func<IStorageProvider?>? StorageProviderResolver { get; set; }

        /// <summary>
        /// 把选择结果投递回发起线程的钩子。为 null 时走 Avalonia 的 UI 线程队列。
        /// </summary>
        /// <remarks>
        /// 为什么必须可注入：回调写回模型之后内核要领一次重绘，而重绘只准发生在 UI 线程
        /// （渲染通道内同步失效会让 Avalonia 直接抛"Visual was invalidated during the render
        /// pass"，交接文档 14.2；本腿的 <see cref="AvaloniaSkiaPictureControl.RequestFrame"/>
        /// 就是为此而生的）。平台的选择器续体却九成落在线程池线程上，中间这一跳非有不可。
        /// <para>
        /// 无头测试里没有 App、没有消息循环：实测 UIThread.Post 之后作业只入队、绝不自已跑，
        /// 只有手动 RunJobs() 才执行——投进去的东西就此躺在队列里，测试既等不到回调也证明不了没执行。
        /// 所以测试注入一份"先扣着、由测试自己放行"的钩子，
        /// 才能断"已发起但回调未到 ⇒ 模型一个字都没动"。
        /// </para>
        /// </remarks>
        public Action<Action>? PathPickerUiThreadPost { get; set; }

        /// <inheritdoc />
        public bool CanPick
        {
            get
            {
                // 活判据：壳层没接线 ⇒ 不能挑；接了线但此刻解析不出 provider
                // （控件还没挂上窗口、后端明确不支持）⇒ 同样不能挑。
                Func<IStorageProvider?>? resolver = StorageProviderResolver;
                if (resolver == null) return false;
                return resolver() != null;
            }
        }

        /// <inheritdoc />
        public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
        {
            if (request == null) return false;
            if (callback == null) return false;

            IStorageProvider? provider = StorageProviderResolver?.Invoke();
            if (provider == null) return false;   // 没发起 ⇒ 契约禁止碰 callback

            Action<Action>? post = PathPickerUiThreadPost;
            if (post == null) post = DefaultUiThreadPost;

            // 两层 await（起始目录 + 对话框）在这里串成一条链，对外只投一次回调。
            // async 方法体里的异常一律进 Task、不会顺着这个调用漏出去，所以 BeginPick
            // 只有上面那三种"没发起"的可能，返回 true 之后回调必然会被投到。
            _ = ReportPickAsync(provider, request, callback, post);
            return true;
        }

        // ---------------------------------------------------------------- 内部

        /// <summary>把一次选择的结果投回发起线程：成功、取消、异常三条路都只投一次。</summary>
        /// <param name="provider">平台 provider。</param>
        /// <param name="request">请求。</param>
        /// <param name="callback">结果出口。</param>
        /// <param name="post">投递钩子。</param>
        /// <returns>链路的任务（fire-and-forget，异常已在内部收干）。</returns>
        private static async Task ReportPickAsync(
            IStorageProvider provider,
            UiPathPickerRequest request,
            Action<string?> callback,
            Action<Action> post)
        {
            string? picked;
            try
            {
                picked = await PickAsync(provider, request).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 续体失败按"取消"处理，不把异常漏给 BeginPick 的调用方。
                // 为什么必须咽下去：契约是"返回 true ⇒ 回调恰好一次"，
                // 漏异常的话这一条要么变成没人接的未观察任务，要么让内核的待回闸门
                // （PathEditor._pickPending）空等一次永不到来的回调。
                // 用户这边看到的表现代取消：格子保持原值，按钮下一次照样能点。
                picked = null;
            }

            string? result = picked;
            Action deliver = () => callback(result);
            try
            {
                post(deliver);
            }
            catch (Exception)
            {
                // 投递通道自己塌了（例如 Avalonia 正在关机、队列已经不收作业）。
                // 这里退化成就地投一次：宁可冒一次"回调落在非 UI 线程"的风险，
                // 也不能把已经答应的"恰好一次"变成零次——那会留下一次永久的待回。
                deliver();
            }
        }

        /// <summary>两层 await 的第二层：按请求的族别开目录或文件对话框，回一个文件系统字符串。</summary>
        /// <param name="provider">平台 provider。</param>
        /// <param name="request">请求。</param>
        /// <returns>选中的本地路径；取消或路径不可用时为 null。</returns>
        private static async Task<string?> PickAsync(IStorageProvider provider, UiPathPickerRequest request)
        {
            IStorageFolder? start = await TryResolveStartFolderAsync(provider, request).ConfigureAwait(false);

            if (request.Kind == UiPathPickerKind.Directory)
            {
                var folderOptions = new FolderPickerOpenOptions();
                ApplyCommonOptions(folderOptions, request, start);

                // 恒为单选：内核的写回出口只有一个字符串，多选没有地方落。
                folderOptions.AllowMultiple = false;

                IReadOnlyList<IStorageFolder> folders = await provider.OpenFolderPickerAsync(folderOptions)
                    .ConfigureAwait(false);
                return FirstLocalPath(folders);
            }

            var fileOptions = new FilePickerOpenOptions();
            ApplyCommonOptions(fileOptions, request, start);
            fileOptions.AllowMultiple = false;
            fileOptions.FileTypeFilter = BuildFileTypeFilter(request);

            IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(fileOptions)
                .ConfigureAwait(false);
            return FirstLocalPath(files);
        }

        /// <summary>把请求里那两项平台也认的名字填进 option。</summary>
        /// <param name="options">待填的 option（目录与文件共用同一个基类）。</param>
        /// <param name="request">请求。</param>
        /// <param name="start">起始目录；取不到时为 null。</param>
        private static void ApplyCommonOptions(PickerOptions options, UiPathPickerRequest request, IStorageFolder? start)
        {
            string title = request.Title ?? string.Empty;

            // 空串 = "用宿主默认标题"：这里给 null 让平台的默认值生效，不在适配层发明标题。
            options.Title = title.Length == 0 ? null : title;
            options.SuggestedStartLocation = start;
        }

        /// <summary>两层 await 的第一层：把当前路径换成对话框的起始目录。</summary>
        /// <param name="provider">平台 provider。</param>
        /// <param name="request">请求。</param>
        /// <returns>起始目录；任何一步取不到都是 null（不是异常）。</returns>
        private static async Task<IStorageFolder?> TryResolveStartFolderAsync(IStorageProvider provider, UiPathPickerRequest request)
        {
            string current = request.CurrentPath ?? string.Empty;
            if (current.Length == 0) return null;

            string folderPath = current;
            if (request.Kind == UiPathPickerKind.File)
            {
                // 文件请求里 CurrentPath 是文件本身，对话框要停在**它所在的目录**。
                // 实测：字符串扩展不看它是文件还是目录，一律末尾补一个 / 再拼 file:// 的 Uri，
                // 所以原样塞进去平台收到的是 file:///C:/logs/device.log/ ——一个指向文件的"目录"，
                // 必然回 null，等于每次白跑一层 await，还顺手丢掉起始位置。
                folderPath = GetDirectoryPortion(current);
                if (folderPath.Length == 0) return null;
            }

            // 相对路径在这里就拦掉：实测扩展照样给它拼出 file://relative/dir/ 这种鬼东西
            // （第一段被当成主机名吃掉），平台不可能认，问它一次只是白跑一层 await。
            // 起始位置本来就是可选的，不给 = 对话框落在平台默认处，与"取不到"同一个口径。
            if (!Path.IsPathRooted(folderPath)) return null;

            try
            {
                // 这个字符串重载是 Avalonia 的扩展方法：它负责把路径拼成 file:// 的 Uri，
                // 所以适配层不再自己 new Uri——少一处会抛的地方。
                return await provider.TryGetFolderFromPathAsync(folderPath).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 起始目录取不到不是错误（路径可以已被删、可以没权限）。
                // 退化成"不给起始位置"，让对话框落在平台默认处；往外抛就等于
                // 按钮点下去既没开对话框、又欠一次回调。
                return null;
            }
        }

        /// <summary>取路径里的目录部分；没有目录部分时回空串。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>目录部分。</returns>
        private static string GetDirectoryPortion(string path)
        {
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) return string.Empty;
            return dir!;
        }

        /// <summary>把内核的过滤器语法映射成平台的类型过滤器。</summary>
        /// <param name="request">请求。</param>
        /// <returns>平台的过滤器列表；请求没带过滤器时为 null（用平台默认，通常是"所有文件"）。</returns>
        private static IReadOnlyList<FilePickerFileType>? BuildFileTypeFilter(UiPathPickerRequest request)
        {
            // 拆分口径全在内核的 ParseFilters 里（末尾落单丢弃、空模式丢弃、无名时拿模式顶名）。
            // 这里只做映射，不再切一遍竖线——六个平台各切一遍是七个口径。
            IReadOnlyList<UiPathFilter> parsed = request.ParseFilters();
            if (parsed.Count == 0) return null;

            var types = new List<FilePickerFileType>(parsed.Count);
            for (int i = 0; i < parsed.Count; i++)
            {
                UiPathFilter filter = parsed[i];

                // Patterns 是"平台原样吃进的数组"，所以模式串内部的 ; 分隔必须在这里拆开；
                // *.txt;*.log 整串塞进一个元素，Windows 那边会把它当成一个匹配不上的怪模式。
                types.Add(new FilePickerFileType(filter.Name)
                {
                    Patterns = SplitPatterns(filter.Pattern),
                });
            }

            return types;
        }

        /// <summary>按 ; 拆模式串，丢掉空白项。</summary>
        /// <param name="pattern">模式串。</param>
        /// <returns>模式数组。</returns>
        private static IReadOnlyList<string> SplitPatterns(string pattern)
        {
            string raw = pattern ?? string.Empty;
            if (raw.Length == 0) return Array.Empty<string>();

            string[] parts = raw.Split(';');
            var kept = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length > 0) kept.Add(part);
            }

            return kept;
        }

        /// <summary>取第一个选中项的本地路径；空列表与拿不到本地路径都算取消。</summary>
        /// <param name="items">平台回的结果列表（目录与文件都能协变进来）。</param>
        /// <returns>可写回模型的普通字符串路径，或 null。</returns>
        private static string? FirstLocalPath(IReadOnlyList<IStorageItem>? items)
        {
            // 空列表 = 用户关了对话框没选东西（Avalonia 的既定口径：取消回空集合而不是 null）。
            if (items == null || items.Count == 0) return null;

            IStorageItem? item = items[0];
            if (item == null) return null;

            // IStorageItem.Path 是 Uri，而模型里存的是普通路径字符串。
            // TryGetLocalPath 是 11.3.18 上现成的小径办法。实测：它只读一次 get_Path，
            // file:// 就回 Uri.LocalPath，非 file 协议（Android 的 content://、浏览器的隔离路径）
            // 直接回 null 而不是抛——所以"拿不到本地路径"这一族本来就得当成取消处理。
            // 自己再拆一次 Uri 只会多一处平台漂移。
            return TrimTrailingSeparator(item.TryGetLocalPath());
        }

        /// <summary>去掉本地路径末尾的那个分隔符。</summary>
        /// <param name="path">平台给回的本地路径；拿不到时是 null。</param>
        /// <returns>不带尾分隔符的路径，或 null。</returns>
        private static string? TrimTrailingSeparator(string? path)
        {
            if (path == null || path.Length == 0) return path;

            // 目录项的 Uri 末尾一定带斜杠（实测 file:///D:/data/ → LocalPath = "D:\data\"），
            // 而另外六条腿的对话框回的都不带。写回模型的字符串必须与它们同口径，
            // 否则同一个目录会被判成"改了"——脏值闸门白放一次，撤销栈白多一笔。
            char last = path[path.Length - 1];
            if (last != '\\' && last != '/') return path;

            // 驱动器根不能剪："C:\" 剪成 "C:" 就变成驱动器相对路径了。
            if (path.Length <= 3) return path;

            return path.Substring(0, path.Length - 1);
        }

        /// <summary>默认投递：排进 Avalonia 的 UI 线程队列。</summary>
        /// <param name="action">待执行的动作。</param>
        private static void DefaultUiThreadPost(Action action)
        {
            // 恒走队列、不当场执行：续体可能正跑在 UI 线程上，也可能跑在线程池线程上，
            // 只保留一种行为就不用在这里赌"此刻我在哪条线程"（真 UI 线程上排队只多等一圈）。
            global::Avalonia.Threading.Dispatcher.UIThread.Post(action);
        }
    }
}
