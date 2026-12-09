// 路径选择器的 MAUI 宿主接线验收（A 层委托 + 纯逻辑映射）。
//
// 分工（本文件的核心纪律，与 tests/OODD.Ui.Hosts.Uno.Tests/PathPickerHostTests.cs 同形状）：
//   · 委托契约在 **A 层**（MauiPropertyGridHost）测：CanPick 活判据、BeginPick 的返回值语义、
//     callback 恰好一次、结果投回发起线程——这些全是 netstandard2.0 的纯逻辑，无窗口即可测；
//   · 平台映射在 **纯逻辑类**（MauiPathPickerLogic，见本文件末尾的 MauiPathPickerLogicTests）测：
//     WinForms 过滤器 → MAUI PickOptions 的退化/丢弃规则逐条钉死，落差以 Omissions 数据形式断言；
//   · B 层（MauiPropertyGridControl.BeginPathPick，真 new FilePicker / WinUI FolderPicker）
//     无头**测不到**：那要求真窗口 + MAUI 运行时 + 活的调度器，而本腿启动即崩（D13，0xC000027B）。
//     所以无头这边一律用假委托 / 纯逻辑，绝不在测试里碰真选择器；
//     **B 层只能靠编译证明**——测试工程只引 A 层（csproj 注释写明了原因：引 B 层会把
//     WindowsAppSDK 的 buildTransitive 目标拖进无头测试），这不是缺口，是本腿的分工上限。
//
// "回调后恰好领一帧"这条断言看的是 **RequestFrame 通道**：
//   内核（PropertyGridWidget.OnEditorValueChanged）在写回出口上请一帧，走
//   UiFrameScheduler.ScheduleRepaint——那是一帧只请一次的合并逻辑，可观测计数器是
//   Frames.RequestRepaintCount，宿主事件是 RepaintRequested。
//   InvalidateRequested 是**帧尾报告脏区**那条独立的路，无头环境里投递回调之后没人画帧，
//   拿它数重绘永远是 0——那是看错通道，不是缺陷（本文件不数它）。
//   反向对照就在时序里：投回**前**基线断 0（队列只挂了一次投递），投回**后**恰好 +1。
//
// 期望值全部现场量取；每条"没有"的断言都配一条"有"的反向对照（最好落在同一块表面上）。

using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    /// <summary>路径选择器的 MAUI 宿主接线验收（A 层委托契约 + 无头可测的全部行为面）。</summary>
    public sealed class PathPickerHostTests
    {
        // 样例模型里文件行与目录行的现值（从被测对象上读，这里只留字面量做对照说明：
        // DeviceModel.LogFile = C:\logs\device.log，DeviceModel.DataDirectory = C:\data）。
        private const string LogFileRow = "LogFile";
        private const string InitialLog = @"C:\logs\device.log";

        // 装置统一取 1000 高：样例模型在「路径与字体」分类里有文件与目录两行，
        // 默认 640 会被行铺满（见 MauiHostPointerTests 的同类注释），行必须先进物化窗口才谈得上断言。
        private static MauiHostFixture NewFixture(object model)
        {
            return new MauiHostFixture(model, 480, 1000, 1f);
        }

        private static PathEditor FileEditorOf(MauiHostFixture fixture)
        {
            var editor = fixture.Grid.GetEditor(PropertyPath.Root.AppendName(LogFileRow)) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        // 记录型投递钩子：把待办排进队列而不执行，用来证明"回调确实过了一趟 UI 线程投递"。
        // 签名对 A 层的 Func<Action, bool>：返回 true = 投进去了（本钩子永远投得进）。
        private sealed class RecordingPost
        {
            public List<Action> Queued { get; } = new List<Action>();
            public int Count { get { return Queued.Count; } }
            public bool Enqueue(Action action) { Queued.Add(action); return true; }
            public void DrainAll() { foreach (Action a in Queued.ToList()) a(); }
        }

        // 假委托载体：记下请求，把结果出口存起来（不自己调用），返回"发起成功"。
        // 不能把 out/ref 参数塞进 lambda（CS1628），所以用一个小类持有。
        private sealed class FakePicker
        {
            public UiPathPickerRequest? Seen;
            private Action<string?>? _callback;

            public void Install(MauiPropertyGridHost host)
            {
                host.PathPickerHandler = (request, callback) =>
                {
                    Seen = request;
                    _callback = callback;
                    return true;
                };
            }

            public void Deliver(string? path)
            {
                Assert.NotNull(_callback);
                _callback!(path);
            }
        }

        /// <summary>
        /// 值格右端"按钮该出现的竖条"里，颜色**严格等于** theme.FocusColor 的像素数。
        /// 判据取自 PathEditor.Paint 的纪律（按钮底色就是纯 FocusColor，不混合），
        /// 竖条内缩避开单元格边界线；坐标从行控件自己的 Bounds 现场取。
        /// </summary>
        private static int FocusInkInButtonStrip(MauiHostFixture fixture)
        {
            SKRect cell = MauiGridLocator.ValueCell(fixture.Grid, LogFileRow);
            SKColor focus = fixture.Host.Root.Theme.FocusColor;
            SKPixmap pixmap = fixture.Pixels();

            int left = Math.Max(0, (int)Math.Floor(cell.Right - 22));
            int right = Math.Min(pixmap.Width, (int)Math.Ceiling(cell.Right - 2));
            int top = Math.Max(0, (int)Math.Ceiling(cell.Top + 1));
            int bottom = Math.Min(pixmap.Height, (int)Math.Floor(cell.Bottom - 1));

            int count = 0;
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    if (pixmap.GetPixelColor(x, y) == focus) count++;
                }
            }

            return count;
        }

        // ---------- 一、没有注入委托 ⇒ CanPick 假 ⇒ 不画假按钮、发起失败且不碰 callback ----------

        [Fact]
        public void 没有注入委托时不画按钮且发起失败不回调()
        {
            using MauiHostFixture fixture = NewFixture(new DeviceModel());
            fixture.Render();

            Assert.False(fixture.Host.CanPick);                  // 活判据：委托为 null ⇒ 挑不了
            Assert.Null(fixture.Host.PathPickerHandler);

            PathEditor editor = FileEditorOf(fixture);
            Assert.NotNull(editor.AsyncPickerResolver);          // 网格挂的是延迟解析器，不是实例快照
            Assert.Same(fixture.Host, editor.AsyncPickerResolver!()); // 解析确实落到宿主身上
            Assert.False(editor.HasButton);                      // 挑不了，所以不画
            Assert.False(editor.PickPath());                     // 连发起都没发生
            Assert.Null(editor.LastRequest);                     // 没发起就不该留下请求快照

            // BeginPick 直接问宿主：委托为 null 时返回 false 且不得调用 callback。
            int callbackHits = 0;
            bool started = fixture.Host.BeginPick(
                new UiPathPickerRequest(UiPathPickerKind.File, "x"),
                _ => callbackHits++);
            Assert.False(started);
            Assert.Equal(0, callbackHits);

            // 像素反证（同一块表面上）：没注入时按钮竖条里没有焦点色"墨"；
            // 注入同一份像素立刻有——"不画按钮"不是"整条腿没画东西"。
            Assert.Equal(0, FocusInkInButtonStrip(fixture));

            fixture.Host.PathPickerHandler = (request, callback) => true;   // 反向对照：注入后……
            fixture.Render();
            Assert.True(fixture.Host.CanPick);
            Assert.True(editor.HasButton);
            Assert.True(FocusInkInButtonStrip(fixture) > 0, "注入委托后按钮必须真画出来（纯色底=FocusColor）。");

            // 活判据的另一半：摘掉委托 CanPick 必须立刻翻回 false（B 层 Dispose 就是这么闸死迟到回调的）。
            fixture.Host.PathPickerHandler = null;
            Assert.False(fixture.Host.CanPick);
            Assert.False(editor.HasButton);
        }

        // ---------- 二、注入后按钮出现、点击发起、投递前不动、投回后写回且恰好领一帧 ----------

        [Fact]
        public void 注入委托后按钮出现点击发起投递后写回且只领一帧()
        {
            var model = new DeviceModel();
            using MauiHostFixture fixture = NewFixture(model);
            fixture.Render();

            var post = new RecordingPost();
            fixture.Host.PathPickerThreadPost = post.Enqueue;    // 只入队、不执行：把"投回"与"兑现"拆开

            var fake = new FakePicker();
            fake.Install(fixture.Host);

            Assert.True(fixture.Host.CanPick);                   // 反向对照：注入后 CanPick 翻真
            PathEditor editor = FileEditorOf(fixture);
            editor.Filter = "文本 (*.txt)|*.txt";
            editor.Title = "挑日志";
            Assert.True(editor.HasButton, "服务可用后按钮必须出现（不需要重建行控件——解析是活的）。");

            fixture.Render();
            Assert.True(editor.ValueInsetRight > 0f, "值文本必须给按钮让位。");

            // 点击：坐标取自按钮自己算出来的 ButtonBounds（内容坐标 → 表面坐标同一套换算）。
            SKRect button = MauiGridLocator.ToSurface(fixture.Grid, editor.ButtonBounds);
            Assert.True(button.Width > 0f, "HasButton 为真时 ButtonBounds 不该是空矩形。");
            float x = (button.Left + button.Right) * 0.5f;
            float y = (button.Top + button.Bottom) * 0.5f;
            fixture.Host.PointerDown(x, y, PointerButton.Primary);
            fixture.Host.PointerUp(x, y);

            UiPathPickerRequest? seen = fake.Seen;
            Assert.NotNull(seen);                                // 委托真的被这一次点击发起了
            Assert.Equal(UiPathPickerKind.File, seen!.Kind);
            Assert.Equal(model.LogFile, seen.CurrentPath);       // 起点取编辑器当前文本
            Assert.Equal("文本 (*.txt)|*.txt", seen.Filter);     // 竖线串原样递给委托，映射留给逻辑类
            Assert.Equal("挑日志", seen.Title);

            int repaintKicks = 0;
            fixture.Host.RepaintRequested += () => repaintKicks++;

            int commits = 0;
            editor.ValueChanged += _ => commits++;

            // 结果出口被调用，但只是投进队列，还没执行：模型一个字都不能动。
            fake.Deliver(@"D:\logs\picked.log");
            Assert.Equal(1, post.Count);                         // 确实过了一趟 UI 线程投递
            Assert.Equal(InitialLog, model.LogFile);             // 投递前原值不动
            Assert.Equal(0, commits);

            // 先画一帧清掉"点击派发尾部补的那一帧"，把合并计数器的基线摆平，
            // 否则下面量到的会是"点击 + 回调"两笔，判不了"回调自己领了几帧"。
            fixture.Render();
            int repaintBase = fixture.Host.Root.Frames.RequestRepaintCount;
            int kicksBase = repaintKicks;

            post.DrainAll();                                     // 模拟调度器把待办投回 UI 线程执行
            Assert.Equal(@"D:\logs\picked.log", model.LogFile);  // 投回后才写回
            Assert.Equal(1, commits);                            // 提交只发一次
            Assert.Equal(1, fixture.Host.Root.Frames.RequestRepaintCount - repaintBase); // 恰好领一帧（内核写回出口负责）
            Assert.Equal(1, repaintKicks - kicksBase);           // 同一条通道的事件计数也是恰好一次
        }

        // ---------- 三、回调幂等：投两遍只认第一次 ----------

        [Fact]
        public void 回调投两次编辑器只写一次()
        {
            var model = new DeviceModel();
            using MauiHostFixture fixture = NewFixture(model);
            fixture.Render();
            fixture.Host.PathPickerThreadPost = a => { a(); return true; }; // 不测投递跳，直投即可

            var fake = new FakePicker();
            fake.Install(fixture.Host);

            PathEditor editor = FileEditorOf(fixture);
            int commits = 0;
            editor.ValueChanged += _ => commits++;

            Assert.True(editor.PickPath());
            fake.Deliver(@"D:\a.log");
            fake.Deliver(@"D:\b.log");                           // 第二次：幂等闸门吃掉

            Assert.Equal(@"D:\a.log", model.LogFile);            // 只认第一次
            Assert.Equal(1, commits);                            // 没有第二笔提交，也就没有第二笔撤销记录
        }

        [Fact]
        public void 宿主投递盒本身也只兑现一次()
        {
            // 不过编辑器，直接钉 A 层 Delivery 的那道闸：平台把同一个发起投两遍时，
            // 用户给的 callback 必须只响一次（"返回 true ⇒ 恰好一次"是宿主的承诺，不许依赖编辑器）。
            using MauiHostFixture fixture = NewFixture(new DeviceModel());
            fixture.Render();

            Action<string?>? stored = null;
            fixture.Host.PathPickerHandler = (request, callback) =>
            {
                stored = callback;
                return true;
            };

            int hits = 0;
            Assert.True(fixture.Host.BeginPick(new UiPathPickerRequest(UiPathPickerKind.File, "x"), _ => hits++));
            Assert.NotNull(stored);
            stored!(@"D:\one.log");
            stored!(@"D:\two.log");                              // 迟到重复的第二次必须被丢掉
            Assert.Equal(1, hits);
        }

        // ---------- 四、投线程钩子缺失/投不进时的行为定死：就地兑现，绝不静默丢结果 ----------

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void 投线程钩子缺失或投不进时结果就地兑现(bool postMissing)
        {
            // 契约的落法在这里定死：钩子为 null（无头环境）或钩子说"投不进去"（返回 false）时，
            // 宿主**就地执行**而不是把结果吞掉——"返回 true ⇒ 恰好一次"比"线程亲和"更硬。
            // 反向对照：谁要是把这里改成"投不进就干脆不兑现"，这两条都会红。
            using MauiHostFixture fixture = NewFixture(new DeviceModel());
            fixture.Render();
            fixture.Host.PathPickerThreadPost = postMissing ? null : (_ => false);

            Action<string?>? stored = null;
            fixture.Host.PathPickerHandler = (request, callback) =>
            {
                stored = callback;
                return true;
            };

            int hits = 0;
            Assert.True(fixture.Host.BeginPick(new UiPathPickerRequest(UiPathPickerKind.File, "x"), p =>
            {
                hits++;
                Assert.Equal(@"D:\x.log", p);
            }));

            stored!(@"D:\x.log");                                // 没有队列可排队——必须在调用的当下就兑现
            Assert.Equal(1, hits);
        }

        // ---------- 五、取消 / 同值：不写回、不留撤销记录 ----------

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(InitialLog)]                                 // 与当前值同值：脏值闸门不发事件
        public void 取消或同值不写回不留撤销(string? picked)
        {
            var model = new DeviceModel();
            using MauiHostFixture fixture = NewFixture(model);
            fixture.Render();
            fixture.Host.PathPickerThreadPost = a => { a(); return true; };

            var fake = new FakePicker();
            fake.Install(fixture.Host);

            PathEditor editor = FileEditorOf(fixture);
            int commits = 0;
            editor.ValueChanged += _ => commits++;

            Assert.True(editor.PickPath());
            fake.Deliver(picked);

            Assert.Equal(InitialLog, model.LogFile);             // 原值不动
            Assert.Equal(0, commits);                            // 不写回，也就不留撤销记录
        }

        // ---------- 六、发起失败：不得回调，也不许留下挂死的闸门 ----------

        [Fact]
        public void 委托返回false时不回调且幂等闸门不残留()
        {
            var model = new DeviceModel();
            using MauiHostFixture fixture = NewFixture(model);
            fixture.Render();
            fixture.Host.PathPickerThreadPost = a => { a(); return true; };

            // 第一段：委托"发起失败"，但平台把结果出口留下了（真实世界里这对应"任务起来了又报失败"）。
            Action<string?>? lateCallback = null;
            fixture.Host.PathPickerHandler = (request, callback) =>
            {
                lateCallback = callback;
                return false;
            };

            PathEditor editor = FileEditorOf(fixture);
            int commits = 0;
            editor.ValueChanged += _ => commits++;

            Assert.True(editor.HasButton);                       // CanPick 只看委托存不存在，不看它会不会成功
            Assert.False(editor.PickPath());                     // 发起失败 ⇒ PickPath false
            Assert.Equal(0, commits);
            Assert.Equal(InitialLog, model.LogFile);

            // 宿主级直证（不经编辑器）：编辑器的 _pickPending 闸门会掩盖"作废盒子"这一步，
            // 所以这里拿裸 callback 问宿主——发起失败后被投递的续体必须哑火（Delivery.Abandon 的落点）。
            int hits = 0;
            Action<string?>? leaked = null;
            fixture.Host.PathPickerHandler = (request, callback) =>
            {
                leaked = callback;
                return false;
            };
            Assert.False(fixture.Host.BeginPick(new UiPathPickerRequest(UiPathPickerKind.File, "x"), _ => hits++));
            Assert.NotNull(leaked);
            leaked!(@"D:\late.log");                             // 平台在发起失败之后又投了一回
            Assert.Equal(0, hits);                               // 盒子已作废，用户回调一次都没被调用

            lateCallback!(@"D:\late.log");                       // 迟到的续体：发起失败的盒子必须已作废
            Assert.Equal(0, commits);
            Assert.Equal(InitialLog, model.LogFile);             // 什么都不许写进模型

            // 第二段：闸门没有被第一次挂死——换一个能发起的委托，下一次点击照常走通并写回。
            var fake = new FakePicker();
            fake.Install(fixture.Host);
            Assert.True(editor.PickPath());
            fake.Deliver(@"D:\ok.log");
            Assert.Equal(@"D:\ok.log", model.LogFile);
            Assert.Equal(1, commits);
        }

        [Fact]
        public void 委托发起阶段抛异常按发起失败处理且不回调()
        {
            // 口径（A 层 BeginPick 的注释写了理由）：委托在发起阶段就炸 = 发起失败 ⇒
            // BeginPick 返回 false，callback 一次都不许碰——补投 null 会把"false ⇒ 不调回调"变成假话。
            // 续体里抛的异常是另一条口径（按取消投 null），那发生在 B 层，无头测不到，由 B 层编译与注释钉住。
            using MauiHostFixture fixture = NewFixture(new DeviceModel());
            fixture.Render();

            Action<string?>? preCall = null;
            fixture.Host.PathPickerHandler = (request, callback) =>
            {
                // 先递一次结果再炸——对应"平台把对话框开起来了、发起方却当场抛"。
                // 口径不变：抛在发起阶段就按发起失败算，盒子必须作废，先前那一下不许落地。
                preCall = callback;
                callback(@"D:\pre.log");
                throw new InvalidOperationException("炸在发起阶段");
            };

            int hits = 0;
            Assert.False(fixture.Host.BeginPick(new UiPathPickerRequest(UiPathPickerKind.File, "x"), _ => hits++));
            Assert.Equal(0, hits);
            Assert.NotNull(preCall);
            preCall!(@"D:\post.log");                            // 炸之后的迟到续体同样哑火
            Assert.Equal(0, hits);
        }

        // ---------- 七、目录行（Directory 编辑器）在同一个宿主上也接通 ----------

        [Fact]
        public void 目录请求带着Directory种类交给委托()
        {
            var model = new DeviceModel();
            using MauiHostFixture fixture = NewFixture(model);
            fixture.Render();
            fixture.Host.PathPickerThreadPost = a => { a(); return true; };

            var fake = new FakePicker();
            fake.Install(fixture.Host);

            var editor = fixture.Grid.GetEditor(PropertyPath.Root.AppendName("DataDirectory")) as PathEditor;
            Assert.NotNull(editor);
            Assert.Equal(UiPathPickerKind.Directory, editor!.Kind);   // 样例模型的目录行挂的就是 DirectoryPathEditor

            Assert.True(editor.PickPath());
            Assert.Equal(UiPathPickerKind.Directory, fake.Seen!.Kind); // 种类原样递下去
            Assert.Equal(model.DataDirectory, fake.Seen.CurrentPath);

            fake.Deliver(@"D:\data2");
            Assert.Equal(@"D:\data2", model.DataDirectory);            // 目录写回与文件同一条出口
        }
    }

    /// <summary>
    /// MauiPathPickerLogic 的纯逻辑断言：请求 → MAUI 能表达的东西，丢掉什么以 Omissions 数据核对。
    /// 期望值全部来自包核对与上一代理的实测结论（8.0.82 没有 Microsoft.Maui.Storage.FolderPicker——
    /// 本代理在 NuGet 缓存 microsoft.maui.essentials/8.0.82 的全部 lib 资产里搜 FolderPicker/FolderResult
    /// 均为 0 命中，同资产里 FilePicker 有命中，读数通道有效）。
    /// </summary>
    public sealed class MauiPathPickerLogicTests
    {
        private static UiPathPickerRequest FileRequest(string filter, string current = "")
        {
            return new UiPathPickerRequest(UiPathPickerKind.File, current) { Filter = filter };
        }

        [Fact]
        public void 文件请求映射出点号模式并把落差记成数据()
        {
            var req = new UiPathPickerRequest(UiPathPickerKind.File, @"C:\logs\device.log")
            {
                Filter = "文本|*.txt|图片|*.png;*.jpg",
                Title = "挑日志",
            };
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(req, platformFolderPickerAvailable: true);

            Assert.True(plan.CanServe);
            Assert.False(plan.IsDirectory);
            Assert.Equal("挑日志", plan.PickerTitle);              // 槽位照填（显不显示是另一条，记进 Omissions）
            Assert.Equal(new[] { ".txt", ".png", ".jpg" }, plan.Extensions.ToArray());
            Assert.True(plan.HasOmission(MauiPathPickerLogic.OmissionTitle));
            Assert.True(plan.HasOmission(MauiPathPickerLogic.OmissionCurrentPath));
            Assert.True(plan.HasOmission(MauiPathPickerLogic.OmissionFilterNames));
        }

        [Theory]
        [InlineData("全部文件|*.*")]
        [InlineData("全部文件|*")]
        [InlineData("怪写法|.*")]
        public void 全文件模式整条限制不给而不是塞个怪过滤器(string filter)
        {
            // 实测规则（见 MauiPathPickerLogic 文件头）：MAUI 的 Windows 实现把 "*.*" 清洗成 ".*"，
            // 变成"只能挑带点文件名"。正确做法是**整张表清空**，让后端自己补裸 "*"。
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(FileRequest(filter), true);

            Assert.True(plan.CanServe);
            Assert.Empty(plan.Extensions);
            Assert.True(plan.HasOmission(MauiPathPickerLogic.OmissionAllFilesPattern));
        }

        [Fact]
        public void 全文件混在普通模式里也是整表作废()
        {
            // "文本|*.txt|全部文件|*.*"：只丢 "*.*" 留 ".txt" 会把对话框限死成 txt ——
            // 用户说了"全部文件"，就必须真的全部（整表不给，后端兜底 *）。
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(
                FileRequest("文本|*.txt|全部文件|*.*"), true);

            Assert.Empty(plan.Extensions);
            Assert.True(plan.HasOmission(MauiPathPickerLogic.OmissionAllFilesPattern));
        }

        [Fact]
        public void 没给过滤器时不予服务以外的东西都不丢()
        {
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(FileRequest(string.Empty), true);

            Assert.True(plan.CanServe);
            Assert.Null(plan.PickerTitle);
            Assert.Empty(plan.Extensions);
            Assert.False(plan.HasOmission(MauiPathPickerLogic.OmissionAllFilesPattern)); // 没过滤器 ≠ 丢弃了过滤器
            Assert.False(plan.HasOmission(MauiPathPickerLogic.OmissionFilterNames));     // 连组都没有，名字无从丢
        }

        [Fact]
        public void 大小写不同的同一扩展名只留先到的一条()
        {
            // Windows 扩展名不分大小写；扁平列表里出现 ".txt" 与 ".TXT" 两行是肉眼可见的怪相。
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(FileRequest("A|*.txt|B|*.TXT"), true);

            Assert.Equal(new[] { ".txt" }, plan.Extensions.ToArray());
        }

        [Fact]
        public void 目录请求在有平台选择器时服务且过滤器整条丢弃()
        {
            var req = new UiPathPickerRequest(UiPathPickerKind.Directory, @"C:\data")
            {
                Filter = "文本|*.txt",
            };
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(req, platformFolderPickerAvailable: true);

            Assert.True(plan.CanServe);
            Assert.True(plan.IsDirectory);
            Assert.Empty(plan.Extensions);                       // 目录选择器不吃扩展名
            Assert.True(plan.HasOmission("Filter"));
        }

        [Fact]
        public void 目录请求在平台层没有选择器时不予服务而不是画死按钮()
        {
            // 这就是"如实丢弃且不假装支持"那条：MAUI 8.0.82 没有 Microsoft.Maui.Storage.FolderPicker
            // （CS0103 实测 + 包资产核对），平台层开不出目录选择器时 CanServe 必须是 false，
            // 壳层据此报"发起失败"。谁哪天改成"给个 null 假装取消了事"，这条会红。
            var req = new UiPathPickerRequest(UiPathPickerKind.Directory, @"C:\data");
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(req, platformFolderPickerAvailable: false);

            Assert.False(plan.CanServe);
            Assert.True(plan.IsDirectory);
            Assert.True(plan.HasOmission(MauiPathPickerLogic.OmissionDirectoryUnsupported));
        }

        [Fact]
        public void 空请求不可服务()
        {
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(null, platformFolderPickerAvailable: true);

            Assert.False(plan.CanServe);
            Assert.True(plan.HasOmission("Request"));
        }

        [Theory]
        [InlineData("*.txt", ".txt")]
        [InlineData(".txt", ".txt")]
        [InlineData("txt", ".txt")]
        [InlineData("*.TXT", ".TXT")]                            // 大小写原样（MAUI 的清洗不动大小写；去重另算）
        [InlineData("*.*", "")]                                  // 全文件级：不该走到这里，走到也变不成合法模式
        [InlineData("a*b.txt", "")]                              // 中间带通配：平台过滤器表达不了，丢
        [InlineData("?.txt", "")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void 模式清洗与平台口径一致(string? raw, string expected)
        {
            Assert.Equal(expected, MauiPathPickerLogic.NormalizePattern(raw));
        }

        [Theory]
        [InlineData("*.*", true)]
        [InlineData("*", true)]
        [InlineData(".*", true)]
        [InlineData(" *.* ", true)]                              // 两侧空白先剥（过滤器串里人手写常有）
        [InlineData("*.txt", false)]
        [InlineData("txt", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void 全文件级别模式认得准(string? raw, bool expected)
        {
            Assert.Equal(expected, MauiPathPickerLogic.IsAllFilesPattern(raw));
        }
    }
}
