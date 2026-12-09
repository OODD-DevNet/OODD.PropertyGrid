// 增量七 · U6 尾项（异步组第一例）：路径选择器在 Avalonia 宿主腿上的接线验收。
//
// 这条腿与 WinForms / WPF / Eto 那三条同步腿的结构性差别只有一个：平台的选择器只能异步完成，
// 所以内核走 IUiAsyncPathPickerService，本文件的断言形状也从"当场给值"换成"发起—放行—投递"。
//
// 测试工程有没有真的跑起一个 Avalonia 头？没有（2026-11 实测，这个判断决定了下面的全部写法）：
//   · OODD.Ui.Hosts.Avalonia.Tests.csproj 里只有 xunit + Microsoft.NET.Test.Sdk，
//     **没有** Avalonia.Headless，也没有 AppBuilder / Application 实例（约束是不新增包）；
//   · 于是本进程的 Dispatcher.UIThread 后面没有会自己转的消息循环：实测 UIThread.Post 之后
//     作业只入队、绝不自已跑，只有手动 RunJobs() 才执行，而跑 RunJobs() 的就是发起调用的那条线程；
//   · 但"谁先触摸 Dispatcher.UIThread"是有讲究的（2026-11-06 实测）：本进程没有 App，分发器是懒建的，
//     让线程池续体在 Post 里抢先，那份作业就落在本线程 RunJobs 领不出来的队列上——
//     默认通道那条用例因此必须先由发起线程摸一次分发器再发起（不摸 15 次红 9 次，摸完 15 次全绿）。
//     原来注释里那句"零结果是确定的、不是赛跑出来的"只对"不当场执行"这半句成立，
//     对"RunJobs 领得出来"那半句不成立：那半句确实是赛跑，而且跑得输。
//   · 结论："投递回 UI 线程"这一环在无头环境里能验到两件事：续体不当场执行、改由一条通道送出，
//     且这条通道送出的动作确实回到**发起调用的那条线程**（注入的通道 + 默认那条队列各测一遍，
//     见 平台续体不在发起线程_投递钩子把它送回发起线程 与 默认投递钩子只排队并由发起线程领出：
//     没有 App 时"UI 线程"就是跑 RunJobs 的那条线程，也就是发起线程）。
//     量不到的是"框架自己的那条 UI 线程"：那要起了 App、有了窗口消息循环才成立。
//
// 三条纪律与全仓一致：期望值现场量取；零结果断言配正对照；不启动任何 GUI、不开任何真对话框
// ——整条链由一份假 IStorageProvider 驱动，它的完成时机攥在测试手里（TaskCompletionSource），
// 否则"已发起但回调未到 ⇒ 模型原值"这一段根本断不出来。
//
// 假 provider 只能走运行时代理（2026-11 实测，Avalonia 11.3.18）：
//   · 四个 storage 接口都带 [NotClientImplementable]，而这条标记是编译期硬拦——
//     `class Fake : IStorageProvider` 直接 CS0535，缺的成员打成
//     "(This interface or abstract class is -not- implementable by user code !)"
//     （Avalonia 的构建任务往接口的 IL 里塞了一个 C# 说不出名字的抽象成员；反射列公开成员时它不出现，
//     12 个公开成员里没有它，所以只有真去 implements 才看得见）。
//   · DispatchProxy 自己发 IL，那个名字照样能实现，代理出来的对象对宿主就是真 IStorageProvider
//     （调用走接口的虚调用，与被测代码之间没有后门）。测试工程 net8.0，DispatchProxy 在框内，不引新包；
//     代理基类不能是 sealed（实测当场 ArgumentException "cannot be sealed"）。
//   · 换代理不损保真度，因为这条链用到的两个扩展方法只读接口成员、不认实现类：
//     TryGetFolderFromPathAsync(string) 只转调 TryGetFolderFromPathAsync(Uri)，
//     TryGetLocalPath 只读一次 get_Path（下面的 这条链只读结果项的路径 把这条钉成断言）。
//   · 顺带量到的平台口径：字符串扩展不看路径是文件还是目录、也不看合不合法，一律末尾补 / 再拼 Uri
//     （"C:\logs\device.log" → file:///C:/logs/device.log/，"relative/dir" → file://relative/dir/），
//     所以宿主那边"先取目录部分 + 只问绝对路径"两处守卫都不是多余的（见 相对路径的当前值不问平台起始目录）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    /// <summary>路径选择器的 Avalonia 宿主接线验收（异步契约）。</summary>
    public sealed class PathPickerHostTests
    {
        // ------------------------------------------------------------ 判据与写回

        [Fact]
        public void 没有provider时不画假按钮也不发起选择()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            Assert.False(harness.Host.CanPick);
            Assert.Null(harness.Host.StorageProviderResolver);

            PathEditor editor = FileEditorOf(harness);

            // 本腿挂的是异步那一份契约：同步解析器在位、但解析不出东西（宿主没实现同步接口）。
            Assert.NotNull(editor.PickerResolver);
            Assert.Null(editor.PickerResolver!());
            Assert.NotNull(editor.AsyncPickerResolver);
            Assert.Same(harness.Host, editor.AsyncPickerResolver!());

            Assert.False(editor.HasButton);
            Assert.False(editor.PickPath());

            // 直接问宿主：返回 false 时一个回调都不许投（契约里这一条没有商量余地）。
            int calls = 0;
            Assert.False(harness.Host.BeginPick(NewRequest(UiPathPickerKind.File), _ => calls++));
            Assert.Equal(0, calls);

            // 活判据的反向对照：判据是"此刻解析不解析得出 provider"，不是"resolver 挂没挂上"，
            // 更不是"这个类实现了接口"。resolver 在位但回 null（控件没挂上窗口 / 后端不支持）
            // 一样得报不能挑，否则按钮就是个点了没反应的假功能。
            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            Assert.True(harness.Host.CanPick, "正对照：能解析出 provider 时必须为 true，否则下面那条 false 是空断言");

            harness.Host.StorageProviderResolver = () => null;
            Assert.False(harness.Host.CanPick);
            calls = 0;
            Assert.False(harness.Host.BeginPick(NewRequest(UiPathPickerKind.File), _ => calls++));
            Assert.Equal(0, calls);
            Assert.Equal(0, provider.OpenFileCalls);
        }

        [Fact]
        public void 注入provider后按钮出现_回调未到不写回_投递后写回并重绘一次()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;

            PathEditor editor = FileEditorOf(harness);
            Assert.True(harness.Host.CanPick);
            Assert.True(editor.HasButton, "服务可用后按钮必须出现（无需重建行控件）");
            Assert.Same(editor, FileEditorOf(harness));    // 还是原来那一格：按钮不是靠重建长出来的

            harness.Render();
            Assert.True(editor.ValueInsetRight > 0f, "值文本必须给按钮让位");

            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            int repaints = 0;
            int invalidates = 0;
            harness.Host.RepaintRequested += () => repaints++;
            harness.Host.InvalidateRequested += rect => invalidates++;

            Assert.True(editor.PickPath(), "异步那条 PickPath 的 true 只表示已发起");
            Assert.Equal(1, provider.OpenFileCalls);

            // 对话框关上、结果已经回到投递通道，但 UI 线程还没领到这条消息——
            // 这一步只等"扣住"，不放行：放行是下面那一条断言的事。
            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/picked.log"));
            Assert.True(WaitUntil(() => dispatcher.Queued == 1), "平台续体没跑到投递钩子");

            Assert.Equal(@"C:\logs\device.log", model.LogFile);   // 一个字都不该动
            Assert.Equal(@"C:\logs\device.log", editor.Text);
            Assert.False(harness.Grid.Session.History.CanUndo);
            Assert.Equal(0, repaints + invalidates);

            // 回到发起线程投递那一次：写回、领撤销记录、领且只领一次重绘。
            dispatcher.At(0)();

            Assert.Equal(@"D:\logs\picked.log", model.LogFile);
            Assert.Equal(@"D:\logs\picked.log", editor.Text);
            Assert.True(harness.Grid.Session.History.CanUndo);
            Assert.Equal(1, repaints);
            Assert.Equal(0, invalidates);
        }

        [Fact]
        public void 平台续体不在发起线程_投递钩子把它送回发起线程()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            int originThreadId = Thread.CurrentThread.ManagedThreadId;
            Assert.Equal(harness.Host.UiThreadId, originThreadId);   // 发起线程 = 宿主登记的 UI 线程

            string? delivered = null;
            int deliveredOnThreadId = -1;
            Assert.True(harness.Host.BeginPick(NewRequest(UiPathPickerKind.File), path =>
            {
                delivered = path;
                deliveredOnThreadId = Thread.CurrentThread.ManagedThreadId;
            }));

            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/picked.log"));
            ReleaseOnce(dispatcher, 0);

            // 这两条合起来才是"必须投递"的证据：平台续体确实落在**别的**线程上，
            // 当场执行就等于把回调送到非 UI 线程（写回要领重绘 → 撞渲染通道内同步失效那一类崩溃）。
            Assert.NotEqual(originThreadId, dispatcher.EnqueueThreadId);
            Assert.Equal(originThreadId, deliveredOnThreadId);
            Assert.Equal(@"D:\logs\picked.log", delivered);
        }

        [Fact]
        public void 回调投递两次只写回一次()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            PathEditor editor = FileEditorOf(harness);
            Assert.True(editor.PickPath());

            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/twice.log"));
            ReleaseOnce(dispatcher, 0);
            Assert.Equal(@"D:\logs\twice.log", model.LogFile);

            // 同一份结果再投一遍：待回闸门 + 脏值闸门吃掉第二次。
            dispatcher.At(0)();
            Assert.Equal(@"D:\logs\twice.log", model.LogFile);

            // 撤销恰好一层就回到原值 ⇒ 全程只写过一次、只留一条撤销记录。
            Assert.True(harness.Grid.Undo());
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo, "多投的那一次不该留下第二条撤销记录");
        }

        [Fact]
        public void 取消与同值不写回也不留撤销记录()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            PathEditor editor = FileEditorOf(harness);

            // 平台回空集合 = 用户按了取消：宿主投的是 null，且只投这一次。
            Assert.True(editor.PickPath());
            provider.CancelFilePick();
            ReleaseOnce(dispatcher, 0);
            Assert.Equal(1, dispatcher.Queued);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo);

            // 拿不到本地路径的后端（Android 的 content: / 浏览器的隔离路径）同样归成取消：
            // 写回一个模型根本打不开的字符串比不写回更糟。
            provider.Reset();
            Assert.True(editor.PickPath());
            provider.CompleteFilePick(new FakeStorageFile("content://media/external/logs/device.log"));
            ReleaseOnce(dispatcher, 1);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo);

            // 选了与已提交值完全相同的路径：脏值闸门不发事件，也就不留撤销记录。
            provider.Reset();
            Assert.True(editor.PickPath());
            provider.CompleteFilePick(new FakeStorageFile(@"file:///C:/logs/device.log"));
            ReleaseOnce(dispatcher, 2);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo);

            // 空串这条口径本腿投不出来（TryGetLocalPath 只给 null 或非空串），但它属于同一条写回闸门。
            // 这里拿一份当场投空串的假服务挂到同一个格子上，证明这条腿没另起一套写回逻辑。
            editor.AsyncPicker = new AlwaysEmptyPicker();
            Assert.True(editor.PickPath());
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo);
            editor.AsyncPicker = null;

            // 闸门必须还开着：真正换一个路径要能写进去（否则上面三条零结果断言毫无价值）。
            provider.Reset();
            Assert.True(editor.PickPath());
            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/finally.log"));
            ReleaseOnce(dispatcher, 3);
            Assert.Equal(@"D:\logs\finally.log", model.LogFile);
            Assert.True(harness.Grid.Session.History.CanUndo);
        }

        [Fact]
        public void 平台抛异常时按取消投一次null()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            string? delivered = "没投过";
            Assert.True(harness.Host.BeginPick(NewRequest(UiPathPickerKind.File), path => delivered = path));

            provider.FailFilePick(new InvalidOperationException("平台那边拒绝了这次对话框"));
            ReleaseOnce(dispatcher, 0);

            // 异常不许漏给 BeginPick 的调用方：漏出去的话内核的待回闸门就空等一次永不到来的回调。
            Assert.Equal(1, dispatcher.Queued);
            Assert.Null(delivered);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo);
        }

        [Fact]
        public void 起始目录取不到时退化成不给位置但仍然开对话框()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            provider.StartFolderError = new IOException("这个路径没权限");
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            PathEditor editor = FileEditorOf(harness);
            Assert.True(editor.PickPath());

            // 第一层 await 塌了不能把整条链带走：对话框照开，只是不带起始位置。
            Assert.Equal(1, provider.OpenFileCalls);
            Assert.Null(provider.LastFileOptions!.SuggestedStartLocation);

            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/degraded.log"));
            ReleaseOnce(dispatcher, 0);
            Assert.Equal(@"D:\logs\degraded.log", model.LogFile);
        }

        // ------------------------------------------------------------ 参数映射

        [Fact]
        public void 请求字段带到平台参数上()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var provider = new FakeStorageProvider();
            provider.StartFolder = new FakeStorageFolder(@"file:///C:/logs/");
            harness.Host.StorageProviderResolver = () => provider.Provider;
            harness.Host.PathPickerUiThreadPost = a => a();

            PathEditor editor = FileEditorOf(harness);
            editor.Title = "挑一个日志";
            editor.Filter = "日志文件|*.log|代码|*.cs;*.ts|末尾落单的名称";

            Assert.True(editor.PickPath());

            FilePickerOpenOptions? options = provider.LastFileOptions;
            Assert.NotNull(options);
            Assert.Equal("挑一个日志", options!.Title);
            Assert.False(options.AllowMultiple, "内核的写回只有一个字符串，必须单文件");

            // CurrentPath 是文件本身 ⇒ 起始目录取它所在的那个目录。
            // 实测的口径（"请求字段带到平台参数上"里那串 Uri 就是证据）：字符串扩展不看给的是
            // 文件还是目录，一律末尾补一个 / 再拼 Uri——原样塞文件路径的话平台收到的是
            // file:///C:/logs/device.log/，一个指向文件的"目录"，必然回 null，白跑一层 await。
            Uri start = Assert.Single(provider.StartLocationRequests);
            Assert.Equal("file:///C:/logs/", start.ToString());
            Assert.Same(provider.StartFolder!.Folder, options.SuggestedStartLocation);

            // Filter 走内核的 ParseFilters：竖线拆分只有一份实现，这里只验映射。
            // 末尾那个只有名称没有模式的项按内核口径丢弃，所以只剩两条。
            IReadOnlyList<FilePickerFileType>? filters = options.FileTypeFilter;
            Assert.NotNull(filters);
            Assert.Collection(filters!,
                first =>
                {
                    Assert.Equal("日志文件", first.Name);
                    Assert.Equal("*.log", Assert.Single(first.Patterns!));
                },
                second =>
                {
                    Assert.Equal("代码", second.Name);
                    Assert.Collection(second.Patterns!,
                        pattern => Assert.Equal("*.cs", pattern),
                        pattern => Assert.Equal("*.ts", pattern));
                });

            // 标题不给就用平台默认（空串不该被当成一个标题）；过滤器为空时不给，用平台默认。
            editor.Title = string.Empty;
            editor.Filter = string.Empty;
            provider.Reset();
            Assert.True(editor.PickPath());
            Assert.Null(provider.LastFileOptions!.Title);
            Assert.Null(provider.LastFileOptions.FileTypeFilter);
        }

        [Fact]
        public void 目录请求走目录对话框并把当前值当起始目录()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            provider.StartFolder = new FakeStorageFolder(@"file:///C:/data/");
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            PathEditor editor = DirectoryEditorOf(harness);
            Assert.Equal(UiPathPickerKind.Directory, editor.Kind);

            Assert.True(editor.PickPath());

            FolderPickerOpenOptions? options = provider.LastFolderOptions;
            Assert.NotNull(options);
            Assert.False(options!.AllowMultiple);
            Assert.Equal(0, provider.OpenFileCalls);
            // 当前值本身就是一个挑完要写回去的形态：目录原样交给平台（补尾斜杠是扩展的活）。
            Uri start = Assert.Single(provider.StartLocationRequests);
            Assert.Equal("file:///C:/data/", start.ToString());
            Assert.Same(provider.StartFolder!.Folder, options.SuggestedStartLocation);

            provider.CompleteFolderPick(new FakeStorageFolder(@"file:///D:/picked/dir/"));
            ReleaseOnce(dispatcher, 0);

            // 目录 Uri 末尾带分隔符，写回模型时要与另外六条腿同口径（不带尾分隔符）。
            Assert.Equal(@"D:\picked\dir", model.DataDirectory);
        }

        [Fact]
        public void 相对路径的当前值不问平台起始目录()
        {
            // 实测：字符串扩展不看路径合不合法，照样给它拼出 file://logs/ 这种鬼东西
            // （第一段被当成主机名吃掉），平台不可能认。与其问一次白跑一层 await，
            // 不如在这里就判定"没有起始位置可言"。
            var relativeModel = new DeviceModel();
            relativeModel.LogFile = @"logs\device.log";
            using AvaloniaHarness relativeHarness = new AvaloniaHarness(relativeModel);
            relativeHarness.Render();

            var provider = new FakeStorageProvider();
            provider.StartFolder = new FakeStorageFolder(@"file:///C:/logs/");
            relativeHarness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            relativeHarness.Host.PathPickerUiThreadPost = dispatcher.Post;

            PathEditor relativeEditor = FileEditorOf(relativeHarness);
            Assert.True(relativeEditor.PickPath());

            // 起始目录那一步没问，但对话框照开（链子在第一层退化成"没有起始位置"，不是中断），
            // 也不欠回调：结果照投、照写回。
            Assert.Equal(1, provider.OpenFileCalls);
            Assert.Empty(provider.StartLocationRequests);
            Assert.Null(provider.LastFileOptions!.SuggestedStartLocation);

            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/relative.log"));
            ReleaseOnce(dispatcher, 0);
            Assert.Equal(@"D:\logs\relative.log", relativeModel.LogFile);

            // 正对照：换个格子、当前值是绝对的，就必须问到一次（否则上面那条零结果是空转）。
            using var absoluteHarness = new AvaloniaHarness(new DeviceModel());
            absoluteHarness.Render();
            absoluteHarness.Host.StorageProviderResolver = () => provider.Provider;
            absoluteHarness.Host.PathPickerUiThreadPost = dispatcher.Post;
            provider.Reset();

            PathEditor absoluteEditor = FileEditorOf(absoluteHarness);
            Assert.True(absoluteEditor.PickPath());
            Assert.Equal(1, provider.OpenFileCalls);
            Uri start = Assert.Single(provider.StartLocationRequests);
            Assert.Equal("file:///C:/logs/", start.ToString());
        }

        [Fact]
        public void 这条链只读结果项的路径()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            var dispatcher = new HoldingDispatcher();
            harness.Host.PathPickerUiThreadPost = dispatcher.Post;

            var file = new FakeStorageFile(@"file:///D:/logs/picked.log");
            PathEditor editor = FileEditorOf(harness);
            Assert.True(editor.PickPath());
            provider.CompleteFilePick(file);
            ReleaseOnce(dispatcher, 0);

            // 替身对"Path 之外的每一个成员"都抛 NotImplementedException，所以这一条读到的
            // 只有 get_Path 就意味着整条链真的只要一个路径字符串：属性、书签、父目录一概没问。
            // 哪天适配层多问一口（例如改拿 Name 拼路径），这里先红，而不是静默换行为。
            Assert.Equal("get_Path", Assert.Single(file.TouchedMembers));
            Assert.Equal(@"D:\logs\picked.log", model.LogFile);
        }

        // ------------------------------------------------------------ 默认投递通道

        [Fact]
        public void 默认投递钩子只排队并由发起线程领出()
        {
            var model = new DeviceModel();
            using AvaloniaHarness harness = new AvaloniaHarness(model);
            harness.Render();

            var provider = new FakeStorageProvider();
            harness.Host.StorageProviderResolver = () => provider.Provider;
            harness.Host.PathPickerUiThreadPost = null;      // 用回该腿真正的 UI 线程投递

            int originThreadId = Thread.CurrentThread.ManagedThreadId;
            // 发起线程先摸一次框架分发器，再发起这次选择。
            // 实测（2026-11-06）：不摸这一下，本条 15 次里红 9 次；摸完 15 次全绿。
            // 红的时候作业根本没被领出来——本进程没有 App，`Dispatcher.UIThread` 是懒建的，
            // 谁先触摸它决定了这条队列归谁排；让线程池续体在 Post 里抢先，本线程的 RunJobs
            // 就永远排不到那份作业。Avalonia 内部具体怎么分的不作断言，这里只守"由发起线程先建立"。
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            int deliveredOnThreadId = -1;
            string? delivered = null;
            Assert.True(harness.Host.BeginPick(NewRequest(UiPathPickerKind.File), path =>
            {
                delivered = path;
                deliveredOnThreadId = Thread.CurrentThread.ManagedThreadId;
            }));

            provider.CompleteFilePick(new FakeStorageFile(@"file:///D:/logs/queued.log"));

            // 本测试进程没有 App，Avalonia 的 UI 线程队列后面没有会自己转的消息循环
            // （实测：Post 之后作业只入队、绝不自已跑）⇒ 这一条零量的是"不当场执行"，与文件头那条讲究无关。
            Assert.Null(delivered);

            // 手动把队列排空 = 模拟 UI 线程转到这一圈。排得出来才证明默认通道走的是框架的队列；
            // 而这一圈跑在**发起线程**上，所以下面那条线程号断言量的就是"回到发起线程"这件事本身
            // （把 DefaultUiThreadPost 改成就地执行，红的就是这一条——它跑在线程池的续体线程上）。
            bool arrived = WaitUntil(() =>
            {
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                return delivered != null;
            });

            Assert.True(arrived, "默认投递排进框架队列的作业没被 RunJobs 跑出来");
            Assert.Equal(@"D:\logs\queued.log", delivered);
            Assert.Equal(originThreadId, deliveredOnThreadId);
        }

        // ------------------------------------------------------------ 小工具

        private static UiPathPickerRequest NewRequest(UiPathPickerKind kind)
        {
            return new UiPathPickerRequest(kind, string.Empty);
        }

        private static PathEditor FileEditorOf(AvaloniaHarness harness)
        {
            return EditorOf(harness, "LogFile");
        }

        private static PathEditor DirectoryEditorOf(AvaloniaHarness harness)
        {
            return EditorOf(harness, "DataDirectory");
        }

        private static PathEditor EditorOf(AvaloniaHarness harness, string name)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName(name)) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        /// <summary>等第 index 条续体到齐，然后在当前线程（= 发起线程）上放行它。</summary>
        /// <param name="dispatcher">投递通道。</param>
        /// <param name="index">第几条（从 0 起）。</param>
        private static void ReleaseOnce(HoldingDispatcher dispatcher, int index)
        {
            Assert.True(WaitUntil(() => dispatcher.Queued > index),
                "平台续体没跑到投递钩子（第 " + (index + 1) + " 次）");
            dispatcher.At(index)();
        }

        /// <summary>等跨线程的续体真的跑到：异步断言不能靠赛跑。</summary>
        /// <param name="condition">条件。</param>
        /// <param name="timeoutMs">超时（毫秒）。</param>
        /// <returns>条件是否在超时前成立。</returns>
        private static bool WaitUntil(Func<bool> condition, int timeoutMs = 3000)
        {
            // 用轮询而不是等信号：条件横跨线程池、投递通道与内核三处，没有同一个可等的对象。
            int deadline = Environment.TickCount + timeoutMs;
            while (Environment.TickCount < deadline)
            {
                if (condition()) return true;
                Thread.Sleep(1);
            }

            return condition();
        }

        // ------------------------------------------------------------ 替身

        /// <summary>可扣住的投递通道：钩子只把续体收下，什么时候放行由测试决定。</summary>
        /// <remarks>
        /// 这份替身存在的理由只有一个：无头进程里没有会自己转的 UI 线程队列（见文件头）。
        /// 有了"先扣着"这一步，"已发起但回调未到 ⇒ 模型原值"与"回调回到发起线程"才断得出来。
        /// </remarks>
        internal sealed class HoldingDispatcher
        {
            private readonly object _gate = new object();
            private readonly List<Action> _queue = new List<Action>();
            private int _enqueueThreadId = -1;

            /// <summary>宿主投递钩子。</summary>
            /// <param name="action">待投递的动作。</param>
            public void Post(Action action)
            {
                lock (_gate)
                {
                    _enqueueThreadId = Thread.CurrentThread.ManagedThreadId;
                    _queue.Add(action);
                }
            }

            /// <summary>已收到几条续体。</summary>
            public int Queued
            {
                get { lock (_gate) return _queue.Count; }
            }

            /// <summary>收续体的那条线程（也就是平台 completion 所在的线程）。</summary>
            public int EnqueueThreadId
            {
                get { lock (_gate) return _enqueueThreadId; }
            }

            /// <summary>取第若干条续体（不取出，测试要投几遍就投几遍）。</summary>
            /// <param name="index">下标。</param>
            /// <returns>动作。</returns>
            public Action At(int index)
            {
                lock (_gate) return _queue[index];
            }
        }

        /// <summary>当场投空串的假服务：只用来证明编辑器的写回闸门与本腿接的是同一条。</summary>
        private sealed class AlwaysEmptyPicker : IUiAsyncPathPickerService
        {
            /// <inheritdoc />
            public bool CanPick
            {
                get { return true; }
            }

            /// <inheritdoc />
            public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
            {
                callback(string.Empty);
                return true;
            }
        }

        /// <summary>
        /// 假的平台 provider：把"对话框什么时候回、回什么"整个交给测试攥着。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 为什么绕一圈运行时代理，而不是 <c>class FakeStorageProvider : IStorageProvider</c>：
        /// 实测那个写法直接 CS0535（见文件头，接口带 [NotClientImplementable]，
        /// Avalonia 的构建任务往接口的 IL 里塞了一个 C# 说不出名字的抽象成员）。
        /// DispatchProxy 生成的类型由 IL 实现全部成员，宿主拿到的就是一个真 IStorageProvider，
        /// 调用走接口的虚调用——替身与被测代码之间没有后门，测的还是那条链本来的形状。
        /// </para>
        /// <para>
        /// 为什么非要自己造 provider：整条链是异步的，不给它一份能扣住的 TaskCompletionSource，
        /// 就断不出"已发起但回调未到 ⇒ 模型一个字没动"那一段；而为了这份扣住去引 Avalonia.Headless
        /// （新包）+ 一个不可见窗口，代价是把无头测试变成窗口测试。
        /// </para>
        /// <para>
        /// Dispatch 那份 switch 只接住这条链会用到的成员，其余成员当场抛 NotImplementedException。
        /// 理由不是省事：保存、书签、按路径取文件、常用目录都不在这条契约里，
        /// 与其写十几份面面俱到的假行为，不如让"哪天链子多问了一口"当场炸出来——
        /// 那是要改契约的信号，不该由替身悄悄兜住。
        /// </para>
        /// </remarks>
        internal sealed class FakeStorageProvider
        {
            // RunContinuationsAsynchronously 是关键：默认 TrySetResult 会把续体就地跑在**调用者线程**上，
            // 那与真平台（完成在线程池）恰好相反，跨线程那两条断言就会变成假绿。
            private TaskCompletionSource<IReadOnlyList<IStorageFile>> _fileGate = NewFileGate();
            private TaskCompletionSource<IReadOnlyList<IStorageFolder>> _folderGate = NewFolderGate();

            private readonly object _gate = new object();
            private readonly List<Uri> _startRequests = new List<Uri>();
            private readonly object _instance;

            public FakeStorageProvider()
            {
                _instance = DispatchProxy.Create<IStorageProvider, StorageProviderProxy>();
                ((StorageProviderProxy)_instance).Behavior = this;
            }

            /// <summary>挂给宿主的替身（运行时类型确实实现了 IStorageProvider）。</summary>
            public IStorageProvider Provider
            {
                get { return (IStorageProvider)_instance; }
            }

            /// <summary>最近一次文件对话框的 option（参数映射断言取这一份）。</summary>
            public FilePickerOpenOptions? LastFileOptions { get; private set; }

            /// <summary>最近一次目录对话框的 option。</summary>
            public FolderPickerOpenOptions? LastFolderOptions { get; private set; }

            /// <summary>起始目录解析请求（平台收到的是 Uri，不是字符串）。</summary>
            public IReadOnlyList<Uri> StartLocationRequests
            {
                get { lock (_gate) return _startRequests.ToArray(); }
            }

            /// <summary>起始目录解析的答复。</summary>
            public FakeStorageFolder? StartFolder { get; set; }

            /// <summary>起始目录解析要抛的异常；null = 正常回。</summary>
            public Exception? StartFolderError { get; set; }

            /// <summary>开文件对话框的次数。</summary>
            public int OpenFileCalls { get; private set; }

            /// <summary>开目录对话框的次数。</summary>
            public int OpenFolderCalls { get; private set; }

            /// <summary>清掉"已发起"的痕迹，并换一对新的待回任务（同一对任务只能完成一次）。</summary>
            public void Reset()
            {
                LastFileOptions = null;
                LastFolderOptions = null;
                OpenFileCalls = 0;
                OpenFolderCalls = 0;
                lock (_gate) _startRequests.Clear();
                StartFolderError = null;
                _fileGate = NewFileGate();
                _folderGate = NewFolderGate();
            }

            /// <summary>让挂着的文件对话框回这个文件。</summary>
            /// <param name="file">结果项。</param>
            public void CompleteFilePick(FakeStorageFile file)
            {
                _fileGate.TrySetResult(new List<IStorageFile> { file.File });
            }

            /// <summary>让挂着的文件对话框回空集合（= 用户按了取消）。</summary>
            public void CancelFilePick()
            {
                _fileGate.TrySetResult(new List<IStorageFile>());
            }

            /// <summary>让挂着的目录对话框回这个目录。</summary>
            /// <param name="folder">结果项。</param>
            public void CompleteFolderPick(FakeStorageFolder folder)
            {
                _folderGate.TrySetResult(new List<IStorageFolder> { folder.Folder });
            }

            /// <summary>让挂着的文件对话框抛异常。</summary>
            /// <param name="error">异常。</param>
            public void FailFilePick(Exception error)
            {
                _fileGate.TrySetException(error);
            }

            /// <summary>接口调用落点（由 StorageProviderProxy 转来）。</summary>
            /// <param name="member">成员名。</param>
            /// <param name="args">实参。</param>
            /// <returns>返回值。</returns>
            internal object? Dispatch(string member, object?[]? args)
            {
                switch (member)
                {
                    case "get_CanOpen":
                        return true;
                    case "get_CanPickFolder":
                        return true;
                    case "get_CanSave":
                        return false;

                    case "OpenFilePickerAsync":
                        LastFileOptions = (FilePickerOpenOptions?)args?[0];
                        OpenFileCalls++;
                        return _fileGate.Task;

                    case "OpenFolderPickerAsync":
                        LastFolderOptions = (FolderPickerOpenOptions?)args?[0];
                        OpenFolderCalls++;
                        return _folderGate.Task;

                    case "TryGetFolderFromPathAsync":
                        var folderUri = (Uri?)args?[0];
                        if (folderUri != null) lock (_gate) _startRequests.Add(folderUri);
                        Exception? startError = StartFolderError;
                        if (startError != null) throw startError;
                        FakeStorageFolder? start = StartFolder;
                        return Task.FromResult<IStorageFolder?>(start == null ? null : start.Folder);

                    default:
                        throw new NotImplementedException("路径选择器这条链不该问 IStorageProvider." + member);
                }
            }

            private static TaskCompletionSource<IReadOnlyList<IStorageFile>> NewFileGate()
            {
                return new TaskCompletionSource<IReadOnlyList<IStorageFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            private static TaskCompletionSource<IReadOnlyList<IStorageFolder>> NewFolderGate()
            {
                return new TaskCompletionSource<IReadOnlyList<IStorageFolder>>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        /// <summary>把接口调用转给 <see cref="FakeStorageProvider"/> 的代理基类。</summary>
        /// <remarks>
        /// 不能是 sealed（实测：DispatchProxy 当场报 ArgumentException "The base type … cannot be sealed"）。
        /// 之所以行为体另开一个普通类而不是把成员直接写在基类上：代理生成类型会覆盖基类的虚成员，
        /// 写在基类上的"实现"到底有没有被走到，反射看不出来——普通类里那份才是唯一的一份。
        /// </remarks>
        internal class StorageProviderProxy : DispatchProxy
        {
            /// <summary>行为体。</summary>
            internal FakeStorageProvider? Behavior;

            /// <inheritdoc />
            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                FakeStorageProvider? behavior = Behavior;
                if (behavior == null) throw new InvalidOperationException("provider 代理没绑上行为体");
                return behavior.Dispatch(targetMethod == null ? string.Empty : targetMethod.Name, args);
            }
        }

        /// <summary>假结果项：这条链只读它的 Path，问第二口就当场炸。</summary>
        /// <remarks>
        /// <para>
        /// 模型里存的就是一个普通路径字符串，属性、书签、父目录都不在契约里。
        /// 实测 <c>TryGetLocalPath()</c> 在整个适配层里只落到一次 <c>get_Path</c>
        /// （file:// 回 Uri.LocalPath，非 file 协议回 null 而不是抛），
        /// 所以这份替身只需要 Path——TouchedMembers 把那一次读取钉成断言。
        /// </para>
        /// <para>
        /// 目录与文件要分成两个代理实例：option 的 SuggestedStartLocation 收 IStorageFolder、
        /// 结果列表收 IStorageFile，把哪个错挂到另一个位置上应当当场 InvalidCastException，
        /// 而不是被一份"两个都装得下"的替身糊过去。
        /// </para>
        /// </remarks>
        internal class FakeStorageItem
        {
            private readonly object _instance;
            private readonly Uri _path;
            private readonly List<string> _touched = new List<string>();

            protected FakeStorageItem(string pathUri, bool isFolder)
            {
                _path = new Uri(pathUri);
                _instance = isFolder
                    ? DispatchProxy.Create<IStorageFolder, StorageItemProxy>()
                    : DispatchProxy.Create<IStorageFile, StorageItemProxy>();
                ((StorageItemProxy)_instance).Owner = this;
            }

            /// <summary>挂成文件形态（只有真装着文件代理的实例取得到）。</summary>
            public IStorageFile File
            {
                get { return (IStorageFile)_instance; }
            }

            /// <summary>挂成目录形态（只有真装着目录代理的实例取得到）。</summary>
            public IStorageFolder Folder
            {
                get { return (IStorageFolder)_instance; }
            }

            /// <summary>这条链读过的成员名。</summary>
            public IReadOnlyList<string> TouchedMembers
            {
                get { lock (_touched) return _touched.ToArray(); }
            }

            /// <summary>接口调用落点（由 StorageItemProxy 转来）。</summary>
            /// <param name="member">成员名。</param>
            /// <returns>返回值。</returns>
            internal object? Dispatch(string member)
            {
                lock (_touched) _touched.Add(member);
                if (member == "get_Path") return _path;
                throw new NotImplementedException("路径选择器这条链不该问 IStorageItem." + member);
            }
        }

        /// <summary>假文件。</summary>
        internal sealed class FakeStorageFile : FakeStorageItem
        {
            public FakeStorageFile(string pathUri) : base(pathUri, false)
            {
            }
        }

        /// <summary>假目录。</summary>
        internal sealed class FakeStorageFolder : FakeStorageItem
        {
            public FakeStorageFolder(string pathUri) : base(pathUri, true)
            {
            }
        }

        /// <summary>把接口调用转给 <see cref="FakeStorageItem"/> 的代理基类。</summary>
        internal class StorageItemProxy : DispatchProxy
        {
            /// <summary>行为体。</summary>
            internal FakeStorageItem? Owner;

            /// <inheritdoc />
            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                FakeStorageItem? owner = Owner;
                if (owner == null) throw new InvalidOperationException("结果项代理没绑上行为体");
                return owner.Dispatch(targetMethod == null ? string.Empty : targetMethod.Name);
            }
        }
    }
}
