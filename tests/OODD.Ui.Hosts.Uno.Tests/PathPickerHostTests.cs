// 增量七 · Uno（异步腿）：路径选择器在本宿主腿上的接线验收。
//
// 分工（本文件的核心纪律，别为凑数写假断言）：
//   · 委托契约在 **A 层**（UnoPropertyGridHost）测：CanPick 活判据、BeginPick 的返回值语义、
//     callback 恰好一次、结果投回发起线程——这些全是 netstandard2.0 的纯逻辑，无窗口即可测；
//   · 平台映射在 **纯逻辑类**（UnoPathPickerLogic）测：WinForms 过滤器 → WinRT FileTypeFilter 的
//     退化/丢弃规则逐条钉死，同样是纯逻辑；
//   · B 层（UnoPropertyGridControl.BeginPickPath，真 new FileOpenPicker/FolderPicker）无头**测不到**：
//     Skia.Wpf 头走的是 win32 原生对话框，要真窗口 + 运行中的调度器才能弹，点了就阻塞。
//     所以无头这边一律用假委托 / 纯逻辑，绝不在测试里碰真选择器（那既会弹窗也会挂死 CI）。
//   · 第一步取证结论（本头能不能挑）由文件末尾那条反射断言钉住——它能防止将来 Uno 升级后
//     悄悄从"支持"变"不支持"，或反之。
//
// 期望值全部现场量取；每条"没有"的断言都配一条"有"的反向对照。

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Uno.Tests
{
    /// <summary>路径选择器的 Uno 宿主接线验收（A 层委托 + 纯逻辑映射 + 取证反射）。</summary>
    public sealed class PathPickerHostTests
    {
        private static PathEditor FileEditorOf(UnoHarness harness)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName("LogFile")) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        // 记录型投递钩子：把待办排进队列而不执行，用来证明"回调确实过了一趟 UI 线程投递"。
        private sealed class RecordingPost
        {
            public List<Action> Queued { get; } = new List<Action>();
            public int Count { get { return Queued.Count; } }
            public void Enqueue(Action action) { Queued.Add(action); }
            public void DrainAll() { foreach (Action a in Queued.ToList()) a(); }
        }

        // 假委托载体：记下请求，把结果出口存起来（不自己调用），返回"发起成功"。
        // 不能把 out/ref 参数塞进 lambda（CS1628），所以用一个小类持有。
        private sealed class FakePicker
        {
            public UiPathPickerRequest? Seen;
            private Action<string?>? _callback;

            public void Install(UnoHarness harness, bool startResult = true)
            {
                harness.Host.PathPickerHandler = (request, callback) =>
                {
                    Seen = request;
                    _callback = callback;
                    return startResult;
                };
            }

            public void Deliver(string? path)
            {
                Assert.NotNull(_callback);
                _callback!(path);
            }
        }

        // ---------- 一、没有注入委托 ⇒ 不画假按钮 ----------

        [Fact]
        public void 没有注入委托时不画按钮且发起失败不回调()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());
            harness.Render();

            Assert.False(harness.Host.CanPick);                 // 活判据：委托为 null ⇒ 挑不了
            Assert.Null(harness.Host.PathPickerHandler);

            PathEditor editor = FileEditorOf(harness);
            Assert.NotNull(editor.AsyncPickerResolver);         // 网格挂的是延迟解析器，不是实例快照
            Assert.Same(harness.Host, editor.AsyncPickerResolver!()); // 解析确实落到宿主身上
            Assert.False(editor.HasButton);                     // 挑不了，所以不画
            Assert.False(editor.PickPath());                    // 连发起都没发生
            Assert.Null(editor.LastRequest);                    // 没发起就不该留下请求快照

            // BeginPick 直接问宿主：委托为 null 时返回 false 且不得调用 callback。
            int callbackHits = 0;
            bool started = harness.Host.BeginPick(
                new UiPathPickerRequest(UiPathPickerKind.File, "x"),
                _ => callbackHits++);
            Assert.False(started);
            Assert.Equal(0, callbackHits);
        }

        // ---------- 二、注入后按钮出现、点击发起、回调前不动、投递后写回且重绘一次 ----------

        [Fact]
        public void 注入委托后按钮出现点击发起投递后写回且只重绘一次()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            var post = new RecordingPost();
            harness.Host.UiThreadPost = post.Enqueue;

            var fake = new FakePicker();
            fake.Install(harness);

            Assert.True(harness.Host.CanPick);                  // 反向对照：注入后 CanPick 翻真
            PathEditor editor = FileEditorOf(harness);
            editor.Filter = "文本 (*.txt)|*.txt";
            editor.Title = "挑日志";
            Assert.True(editor.HasButton, "服务可用后按钮必须出现（无需重建行控件）");

            harness.Render();
            Assert.True(editor.ValueInsetRight > 0f, "值文本必须给按钮让位");

            Assert.True(editor.PickPath());                     // 异步语义：true = 已发起
            UiPathPickerRequest? seen = fake.Seen;
            Assert.NotNull(seen);
            Assert.Equal(UiPathPickerKind.File, seen!.Kind);
            Assert.Equal(model.LogFile, seen.CurrentPath);      // 起点取编辑器当前文本
            Assert.Equal("文本 (*.txt)|*.txt", seen.Filter);    // 竖线串原样递给委托，映射留给逻辑类
            Assert.Equal("挑日志", seen.Title);

            int commits = 0;
            editor.ValueChanged += _ => commits++;
            int invalidatesBefore = harness.RepaintKickCount;

            // 结果出口被调用，但只是投进队列，还没执行：模型一个字都不能动。
            fake.Deliver(@"D:\logs\picked.log");
            Assert.Equal(1, post.Count);                        // 确实过了一趟 UI 线程投递
            Assert.Equal(@"C:\logs\device.log", model.LogFile); // 投递前原值不动
            Assert.Equal(0, commits);

            post.DrainAll();                                    // 模拟调度器把待办投回 UI 线程执行
            Assert.Equal(@"D:\logs\picked.log", model.LogFile); // 投递后写回
            Assert.Equal(1, commits);                           // 只发了一次提交
            Assert.Equal(1, harness.RepaintKickCount - invalidatesBefore); // 恰好领一次重绘
        }

        // ---------- 三、回调幂等 / 取消 / 同值 / 发起失败 ----------

        [Fact]
        public void 回调投两次只认第一次()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();
            harness.Host.UiThreadPost = a => a();                // 不测投递跳，直投即可

            var fake = new FakePicker();
            fake.Install(harness);

            PathEditor editor = FileEditorOf(harness);
            int commits = 0;
            editor.ValueChanged += _ => commits++;

            Assert.True(editor.PickPath());
            fake.Deliver(@"D:\a.log");
            fake.Deliver(@"D:\b.log");                               // 第二次：幂等闸门吃掉

            Assert.Equal(@"D:\a.log", model.LogFile);            // 只认第一次
            Assert.Equal(1, commits);                           // 没有第二笔撤销记录
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(@"C:\logs\device.log")]                      // 与当前值同值：脏值闸门不发事件
        public void 取消或同值不写回不留撤销(string? picked)
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();
            harness.Host.UiThreadPost = a => a();

            var fake = new FakePicker();
            fake.Install(harness);

            PathEditor editor = FileEditorOf(harness);
            int commits = 0;
            editor.ValueChanged += _ => commits++;

            Assert.True(editor.PickPath());
            fake.Deliver(picked);

            Assert.Equal(@"C:\logs\device.log", model.LogFile);  // 原值不动
            Assert.Equal(0, commits);                            // 不写回，也就不留撤销记录
        }

        [Fact]
        public void 委托返回false时不回调()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int callbackHits = 0;
            harness.Host.PathPickerHandler = (request, callback) => false; // 发起失败，且故意不碰 callback

            PathEditor editor = FileEditorOf(harness);
            Assert.True(editor.HasButton);                        // CanPick 只看委托存不存在，不看它会不会成功
            Assert.False(editor.PickPath());                      // 发起失败 ⇒ PickPath false
            Assert.Equal(0, callbackHits);                        // 委托没调，宿主也不会替它调
            Assert.Equal(@"C:\logs\device.log", model.LogFile);   // 模型不动

            // 直接问宿主：委托返回 false ⇒ BeginPick 返回 false 且 callback 零次。
            bool started = harness.Host.BeginPick(
                new UiPathPickerRequest(UiPathPickerKind.File, "x"),
                _ => callbackHits++);
            Assert.False(started);
            Assert.Equal(0, callbackHits);
        }

        // ---------- 四、纯逻辑映射（WinForms 过滤器 → WinRT FileTypeFilter） ----------

        private static UiPathPickerRequest FileRequest(string filter, string current = "")
        {
            return new UiPathPickerRequest(UiPathPickerKind.File, current) { Filter = filter };
        }

        [Fact]
        public void 名称丢弃_带点扩展名_全文件翻成星号()
        {
            // 实测口径：Skia.Wpf 的 FileOpenPickerExtension 把每项拼成 "|text|*text"，
            // 名字（UiPathFilter.Name）无处安放，只能丢；"*.txt" 要褪成 ".txt"（星号由实现补）；
            // "*.*"（所有文件）不是原样塞进去，而是这头特有的哨兵 "*"。
            UnoPathPickerOptions options = UnoPathPickerLogic.Map(
                FileRequest("文本 (*.txt)|*.txt|全部文件|*.*"));

            Assert.Equal(UiPathPickerKind.File, options.Kind);
            Assert.True(options.IsFile);
            Assert.Equal(new[] { ".txt", "*" }, options.FileTypeFilter.ToArray());
        }

        [Fact]
        public void 一条模式里的分号拆成多项并去重()
        {
            // WinRT FileTypeFilter 每项只认不带 ';' 的单模式，而 WinForms 允许 "*.txt;*.log" 并列。
            UnoPathPickerOptions options = UnoPathPickerLogic.Map(
                FileRequest("混|*.txt;*.log|又混|*.txt;*.txt"));

            Assert.Equal(new[] { ".txt", ".log" }, options.FileTypeFilter.ToArray());
        }

        [Fact]
        public void 没给过滤器时兜底成全文件()
        {
            // 实测：FileOpenPicker.ValidateConfiguration 对空 FileTypeFilter 抛
            // InvalidOperationException("You must provide at least a general file type filter ('*)")。
            // 所以文件选择器永远不能交空表，缺省就补一个 "*"。
            UnoPathPickerOptions options = UnoPathPickerLogic.Map(FileRequest(string.Empty));

            Assert.Equal(new[] { "*" }, options.FileTypeFilter.ToArray());
        }

        [Fact]
        public void 目录选择忽略过滤器且起点即路径本身()
        {
            var req = new UiPathPickerRequest(UiPathPickerKind.Directory, @"D:\data")
            {
                Filter = "文本 (*.txt)|*.txt",
            };
            UnoPathPickerOptions options = UnoPathPickerLogic.Map(req);

            Assert.False(options.IsFile);
            Assert.Empty(options.FileTypeFilter);      // FolderPicker 不读过滤器
            Assert.Equal(@"D:\data", options.StartFolderPath);
        }

        [Fact]
        public void 文件起点取所在目录_标题透传()
        {
            var req = new UiPathPickerRequest(UiPathPickerKind.File, @"C:\logs\device.log")
            {
                Title = "挑日志",
            };
            UnoPathPickerOptions options = UnoPathPickerLogic.Map(req);

            // 算出目录仅为让内核意图可见；本头无法喂进去（无任意路径入口），B 层刻意不用。
            Assert.Equal(@"C:\logs", options.StartFolderPath);
            Assert.Equal("挑日志", options.Title);
        }

        // ---------- 五、第一步取证结论（反射钉死"这条 head 能不能挑"） ----------

        // 取证：本腿引用的是 Uno.WinUI 5.6.99（WinUI flavor），head 是 Uno.WinUI.Runtime.Skia.Wpf，
        // TFM net9.0-windows。反编译 uno.winui.runtime.skia.wpf 的 FileOpenPickerExtension 走
        // Microsoft.Win32.OpenFileDialog、FolderPickerExtension 走原生文件夹对话框 ⇒ 挑得了。
        // 下面这条反射断言把这个结论落成一个会红的钉子：若哪天 Uno 把 PickSingleFileAsync 也标上
        // [NotImplemented]（变成"不支持"），或把哨兵方法 PickSingleFileAndContinue 撤掉（reader 失灵），
        // 它都会翻红。正/负对照成对出现，读者无法误判。
        private const string NotImplementedAttrName = "NotImplementedAttribute";

        [Fact]
        public void 取证_PickSingleAsync在本头是实现而续体接口才NotImplemented()
        {
            Type filePicker = typeof(Windows.Storage.Pickers.FileOpenPicker);
            Type folderPicker = typeof(Windows.Storage.Pickers.FolderPicker);

            // 反证：这条反射读取器认得出 [NotImplemented]（含 __SKIA__），所以"下面没有"才有意义。
            Assert.True(
                HasNotImplemented(filePicker, "PickSingleFileAndContinue", out string[] contPlatforms)
                && contPlatforms.Contains("__SKIA__"),
                "哨兵续体接口本应被标 [NotImplemented] 含 __SKIA__，否则说明 attribute 读不到，本组断言失去意义");

            // 本头能不能挑的正断言：真正要用的异步方法未被 [NotImplemented] 标记。
            Assert.False(HasNotImplemented(filePicker, "PickSingleFileAsync", out _),
                "FileOpenPicker.PickSingleFileAsync 在本腿 head 上被标成了 [NotImplemented]——桌面 head 变了，须重做取证并撤掉 B 层注入");
            Assert.False(HasNotImplemented(folderPicker, "PickSingleFolderAsync", out _),
                "FolderPicker.PickSingleFolderAsync 在本腿 head 上被标成了 [NotImplemented]——须重做取证");

            // 目录续体接口同样 NotImplemented（含 __SKIA__），与文件那条对称，堵住"只测了一半"。
            Assert.True(
                HasNotImplemented(folderPicker, "PickFolderAndContinue", out string[] folderCont)
                && folderCont.Contains("__SKIA__"));
        }

        /// <summary>反射：某公开方法是否挂着名含 NotImplementedAttribute 的特性；顺带取回其 Platforms 串。</summary>
        private static bool HasNotImplemented(Type type, string methodName, out string[] platforms)
        {
            platforms = Array.Empty<string>();
            MethodInfo? method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == methodName);
            Assert.NotNull(method);

            object? attr = method!.GetCustomAttributes(inherit: false)
                .FirstOrDefault(a => a.GetType().Name == NotImplementedAttrName);
            if (attr == null) return false;

            PropertyInfo? prop = attr.GetType().GetProperty("Platforms");
            object? value = prop?.GetValue(attr);
            platforms = (value as string[]) ?? Array.Empty<string>();
            return true;
        }
    }
}
