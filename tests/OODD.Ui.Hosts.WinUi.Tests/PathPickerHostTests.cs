// 增量七 · U6 尾项：路径选择器在 WinUI 3 宿主腿上的接线验收（异步契约那条腿）。
//
// 分工必须写明白，否则这份测试看着像"没测到点对话框"的半成品：
//   · **委托契约在 A 层测**：A 层编在 netstandard2.0，本工程连 WinUI 运行时都不加载
//     （WinUiHarness.cs 文件头 + BoundaryTests.cs 那条引用表断言就是这条界）。
//     "点一下真的弹出原生对话框"在这里永远测不到，也不假装测到了；
//   · **平台映射在 WinUiPathPickerLogic 上测**：本腿最有价值的一层。它翻错的表现不是报错，
//     而是对话框里筛不出东西 / 发起即抛，只有直接打这个类的断言拦得住；
//   · 真正 new 选择器 + InitializeWithWindow + await 那一段在 B 层（WinUiPropertyGridControl），
//     无头进程里跑不了，属真机项。
//
// 异步契约要钉的四件事（与内核 PathEditorTests 那组同源，但这里是**从宿主侧**钉）：
//   1. 没注入委托 ⇒ CanPick=false ⇒ 不画按钮、PickPath() 返回 false；
//   2. 注入委托 ⇒ 已物化的格子立刻长出按钮（不需要重建行控件）；点击只发起、不写回；
//      结果经"回发起线程"的钩子投回来才写回，且重绘恰好领一次；
//   3. 回调投两次只写一次；null / 空串 / 同值 ⇒ 不写回、不留撤销记录；
//   4. 委托返回 false ⇒ 回调一次都不许被调用（B 层"拿不到窗口句柄"走的就是这一支）。
//
// 第 2 条里那个"投递"环节靠**可注入的钩子**取证：测试给一个"只入队、不执行"的假钩子，
// 于是"当场给结果"与"编辑器收到结果"是两件事，能被分开断言。
// 钩子返回 false（WinUI 那边 = DispatcherQueue 已关）时 A 层必须就地执行，
// 否则契约的"恰好一次"就破了——这条也有对应断言。

using System;
using System.Collections.Generic;
using System.ComponentModel;
using SkiaSharp;
using Xunit;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    /// <summary>异步路径选择器的 WinUI 宿主接线验收（A 层委托 + 内核写回）。</summary>
    public sealed class PathPickerHostTests
    {
        /// <summary>只给这几条用例用的模型：一格文件、一格目录，行数少到不会因为虚拟化窗口而取不到编辑器。</summary>
        private sealed class PathProbeModel
        {
            /// <summary>日志文件。</summary>
            [DisplayName("日志文件")]
            [EditorType(typeof(FilePathEditor))]
            public string LogFile { get; set; } = @"C:\logs\device.log";

            /// <summary>数据目录。</summary>
            [DisplayName("数据目录")]
            [EditorType(typeof(DirectoryPathEditor))]
            public string DataDirectory { get; set; } = @"C:\data";
        }

        /// <summary>假委托：记录收到的请求，回调攥在手里由测试自己"稍后"投。</summary>
        private sealed class PickerHandlerSpy
        {
            /// <summary>是否"发起成功"。false 对应 B 层"拿不到窗口句柄"那一支。</summary>
            public bool StartResult = true;

            /// <summary>被调用次数。</summary>
            public int BeginCount;

            /// <summary>收到的请求。</summary>
            public List<UiPathPickerRequest> Requests { get; } = new List<UiPathPickerRequest>();

            /// <summary>攥着的回调。</summary>
            public List<Action<string?>> Callbacks { get; } = new List<Action<string?>>();

            /// <summary>把回调投给第 index 次发起（index 从 0 起）。</summary>
            /// <param name="index">第几次发起。</param>
            /// <param name="path">结果路径。</param>
            public void Deliver(int index, string? path)
            {
                Callbacks[index](path);
            }

            public bool Handle(UiPathPickerRequest request, Action<string?> callback)
            {
                BeginCount++;
                Requests.Add(request);
                if (!StartResult) return false;

                // 契约第一条：返回 false 的那一支**不得**留下回调，所以这里才往里记。
                Callbacks.Add(callback);
                return true;
            }
        }

        /// <summary>假投递钩子：只入队不执行，执行由测试决定时机；Accept=false 模拟调度器已关。</summary>
        private sealed class DeferredThreadPost
        {
            public List<Action> Queue { get; } = new List<Action>();

            /// <summary>钩子被问了几次。</summary>
            public int Attempts;

            /// <summary>是否投得进去。</summary>
            public bool Accept = true;

            public bool Post(Action work)
            {
                Attempts++;
                if (!Accept) return false;
                Queue.Add(work);
                return true;
            }

            /// <summary>把已入队的工作执行掉（模拟回到 UI 线程的那一轮派发）。</summary>
            public void Drain()
            {
                List<Action> snapshot = new List<Action>(Queue);
                Queue.Clear();
                foreach (Action work in snapshot) work();
            }
        }

        /// <summary>
        /// 数宿主的"安排一次重绘"信号（A 层 <c>RepaintRequested</c>，kick 通道，不带脏区）。
        /// 用它而不是脏区计数：<c>InvalidateRequested</c> 是帧尾报告脏区那条独立的路，
        /// 写回领的是"把绘制排上队"这一条，两者混在一起量就会恒等于 0。
        /// </summary>
        private sealed class RepaintCounter
        {
            public int Value;

            public RepaintCounter(WinUiHarness harness)
            {
                harness.Host.RepaintRequested += () => Value++;
            }
        }

        private static PathEditor EditorOf(WinUiHarness harness, string name)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName(name)) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        /// <summary>把委托与投递钩子一起接上，返回两份取证器。</summary>
        private static void Wire(WinUiHarness harness, PickerHandlerSpy handler, DeferredThreadPost post)
        {
            harness.Host.PathPickerHandler = handler.Handle;
            harness.Host.PathPickerThreadPost = post.Post;
        }

        [Fact]
        public void 没有注入委托时CanPick为假且不画按钮不发起()
        {
            using WinUiHarness harness = new WinUiHarness(new PathProbeModel());
            harness.Render();

            Assert.False(harness.Host.CanPick);
            Assert.Null(harness.Host.PathPickerHandler);

            PathEditor editor = EditorOf(harness, "LogFile");

            // 网格挂的是延迟解析器而不是实例快照——异步那条也要接上，否则永远解析不到宿主。
            Assert.NotNull(editor.AsyncPickerResolver);
            Assert.Same(harness.Host, editor.AsyncPickerResolver!());

            Assert.False(editor.HasButton, "委托不在就是挑不了，画按钮属于点了没反应的假功能");
            Assert.Equal(SKRect.Empty, editor.ButtonBounds);
            Assert.False(editor.PickPath());
        }

        [Fact]
        public void 注入委托后按钮真的画出来_摘掉后同一块像素不再有墨()
        {
            using WinUiHarness harness = new WinUiHarness(new PathProbeModel());
            var handler = new PickerHandlerSpy();
            var post = new DeferredThreadPost();
            harness.Render();

            PathEditor editor = EditorOf(harness, "LogFile");
            Assert.False(editor.HasButton);

            Wire(harness, handler, post);
            harness.Render();
            Assert.True(editor.HasButton, "接上委托后已物化的格子必须立刻长出按钮（不需要重建行控件）");

            // 按钮矩形是树坐标；离屏表面没滚动，取表面矩形与它一一对应。
            SKRectI button = harness.ToSurfaceRect(editor.ButtonBounds);
            Assert.True(button.Width > 0 && button.Height > 0);
            int withHandler = harness.Ink(button);
            Assert.True(withHandler > 0, "正对照：接上委托后按钮那块必须有墨，否则下面的负对照是空判据");

            // 负对照：把机制关掉（摘掉委托），同一块像素必须回到没有墨。
            harness.Host.PathPickerHandler = null;
            harness.Host.PathPickerThreadPost = null;
            harness.Render();
            Assert.False(editor.HasButton);
            Assert.Equal(0, harness.Ink(button));
        }

        [Fact]
        public void 点击按钮只发起不写回_投递之后模型才写回且重绘恰好一次()
        {
            var model = new PathProbeModel();
            using WinUiHarness harness = new WinUiHarness(model);
            var handler = new PickerHandlerSpy();
            var post = new DeferredThreadPost();

            harness.Render();
            PathEditor editor = EditorOf(harness, "LogFile");
            editor.Filter = "文本 (*.txt)|*.txt|所有文件 (*.*)|*.*";
            editor.Title = "挑日志文件";

            Wire(harness, handler, post);
            harness.Render();

            var repaints = new RepaintCounter(harness);

            // 从宿主的指针入口打进去：这条才是"用户点了按钮"，直接调 PickPath() 会绕过命中。
            SKRectI button = harness.ToSurfaceRect(editor.ButtonBounds);
            float x = button.Left + button.Width * 0.5f;
            float y = button.Top + button.Height * 0.5f;
            int beforeClick = handler.BeginCount;
            harness.Host.PointerDown(x, y, PointerButton.Primary);
            harness.Host.PointerUp(x, y);

            Assert.Equal(beforeClick + 1, handler.BeginCount);

            // 请求带对了四件事。
            UiPathPickerRequest seen = handler.Requests[0];
            Assert.Equal(UiPathPickerKind.File, seen.Kind);
            Assert.Equal(@"C:\logs\device.log", seen.CurrentPath);
            Assert.Equal("挑日志文件", seen.Title);
            Assert.Equal("文本 (*.txt)|*.txt|所有文件 (*.*)|*.*", seen.Filter);

            // 原生对话框还开着：一个字都不该动，投递钩子也一次都没被走过。
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.Equal(@"C:\logs\device.log", editor.Text);
            Assert.Equal(0, post.Attempts);
            Assert.Empty(post.Queue);

            // 点击这一次交互本身领走一记唤醒（内核在输入派发末尾补的 Kick）。
            // 先画一帧把它结掉：调度器对"请宿主排一次绘制"是**一帧至多一次**去重的
            // （UiFrameScheduler.ScheduleRepaint），不结掉的话下面写回那记会被并进点击这一记，
            // 量出来恒为 0——那条断言就变成只会红的假判据。
            harness.Render();
            Assert.Equal(1, repaints.Value);

            int beforeDeliver = repaints.Value;
            handler.Deliver(0, @"D:\logs\picked.log");

            // 委托在续体里投回调；A 层把这一次投递排回发起线程——**还没执行**，
            // 所以既没写回、也不该领重绘：结果没到手就把画面催一帧，是白醒一次绘制回调。
            Assert.Equal(1, post.Attempts);
            Assert.Single(post.Queue);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.Equal(0, repaints.Value - beforeDeliver);

            int beforeDrain = repaints.Value;
            post.Drain();
            Assert.Equal(@"D:\logs\picked.log", model.LogFile);
            Assert.Equal(@"D:\logs\picked.log", editor.Text);

            // 写回之后恰好领一次重绘。这一记是 A 层在回调跑完后补的（见 BeginPick 的注释）：
            // 异步回调落在任何输入派发**之外**，没人替它 Kick，不补的话实测恒为 0，
            // 表现就是"选了文件但格子还停在旧路径，动一下鼠标才更新"。
            Assert.Equal(1, repaints.Value - beforeDrain);
            Assert.True(harness.Grid.Session.History.CanUndo);
        }

        [Fact]
        public void 同一次发起的回调投两次只写一次()
        {
            var model = new PathProbeModel();
            using WinUiHarness harness = new WinUiHarness(model);
            var handler = new PickerHandlerSpy();
            var post = new DeferredThreadPost();
            harness.Render();

            Wire(harness, handler, post);
            harness.Render();

            var repaints = new RepaintCounter(harness);
            PathEditor editor = EditorOf(harness, "LogFile");
            int commits = 0;
            editor.ValueChanged += _ => commits++;

            Assert.True(editor.PickPath());

            // 后端把同一次选择回报两遍（原生对话框的重复续体就是这么表现的）。
            handler.Deliver(0, @"D:\one.log");
            handler.Deliver(0, @"D:\two.log");
            Assert.Equal(2, post.Attempts);                 // 两次都规规矩矩走了投递钩子
            Assert.Equal(2, post.Queue.Count);
            Assert.Equal(0, commits);                       // 还没回到发起线程，一个字都不该动

            int beforeDrain = repaints.Value;
            post.Drain();
            Assert.Equal(@"D:\one.log", model.LogFile);      // 只认第一次
            Assert.Equal(1, commits);                        // 第二次连提交事件都没发出去
            Assert.Equal(1, harness.Grid.Session.History.UndoCount);   // 撤销栈也没多一笔

            // 两记回调落在同一帧里（中间没画帧）→ 唤醒宿主恰好一次：
            // 重复回调不补帧是 A 层那记 RequestFrame 写的，但合并是调度器做的（一帧至多一次），
            // 所以这里的判据取"投完两次之后的总唤醒数"，而不是"每次回调各一次"。
            Assert.Equal(1, repaints.Value - beforeDrain);
        }

        [Fact]
        public void 取消与空串与同值都不写回也不留撤销记录()
        {
            var model = new PathProbeModel();
            using WinUiHarness harness = new WinUiHarness(model);
            var handler = new PickerHandlerSpy();
            var post = new DeferredThreadPost();
            harness.Render();

            Wire(harness, handler, post);
            harness.Render();
            Assert.False(harness.Grid.Session.History.CanUndo);

            PathEditor editor = EditorOf(harness, "LogFile");

            Assert.True(editor.PickPath());
            handler.Deliver(0, null);                       // 取消
            post.Drain();
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
            Assert.False(harness.Grid.Session.History.CanUndo);

            Assert.True(editor.PickPath());
            handler.Deliver(1, string.Empty);               // 空串等同取消
            post.Drain();
            Assert.False(harness.Grid.Session.History.CanUndo);

            Assert.True(editor.PickPath());
            handler.Deliver(2, @"C:\logs\device.log");      // 与已提交值同值：脏值闸门
            post.Drain();
            Assert.False(harness.Grid.Session.History.CanUndo);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);

            // 正对照：闸门没被上面三次"什么都不写"卡住，换一个真路径照样写得进去。
            Assert.True(editor.PickPath());
            handler.Deliver(3, @"D:\logs\new.log");
            post.Drain();
            Assert.Equal(@"D:\logs\new.log", model.LogFile);
            Assert.True(harness.Grid.Session.History.CanUndo);
        }

        [Fact]
        public void 委托返回发起失败时回调一次都不许被调用()
        {
            var model = new PathProbeModel();
            using WinUiHarness harness = new WinUiHarness(model);
            var handler = new PickerHandlerSpy { StartResult = false };
            var post = new DeferredThreadPost();
            harness.Render();

            Wire(harness, handler, post);
            harness.Render();

            // B 层那一支的形状：拿不到窗口句柄 ⇒ BeginPick 返回 false 且一个回调都不留。
            Assert.True(EditorOf(harness, "LogFile").HasButton, "CanPick 只看委托在不在，句柄是发起那一刻才判的");
            Assert.False(EditorOf(harness, "LogFile").PickPath());
            Assert.Equal(1, handler.BeginCount);
            Assert.Empty(handler.Callbacks);
            Assert.Equal(0, post.Attempts);
            Assert.Equal(@"C:\logs\device.log", model.LogFile);

            // 发起失败不能落下半截状态：换成能发起之后，这一次照样走得通。
            handler.StartResult = true;
            Assert.True(EditorOf(harness, "LogFile").PickPath());
            handler.Deliver(0, @"D:\logs\after-retry.log");
            post.Drain();
            Assert.Equal(@"D:\logs\after-retry.log", model.LogFile);
        }

        [Fact]
        public void 投递钩子投不进去时回调仍然恰好一次()
        {
            var model = new PathProbeModel();
            using WinUiHarness harness = new WinUiHarness(model);
            var handler = new PickerHandlerSpy();
            var post = new DeferredThreadPost { Accept = false };     // DispatcherQueue 已关
            harness.Render();

            Wire(harness, handler, post);
            harness.Render();

            Assert.True(EditorOf(harness, "LogFile").PickPath());
            handler.Deliver(0, @"D:\logs\last.log");

            // 投不进去也必须兑现"恰好一次"：A 层就地执行，模型照样写回。
            Assert.Equal(1, post.Attempts);
            Assert.Empty(post.Queue);
            Assert.Equal(@"D:\logs\last.log", model.LogFile);
        }

        [Fact]
        public void 目录请求把Kind标成目录()
        {
            var model = new PathProbeModel();
            using WinUiHarness harness = new WinUiHarness(model);
            var handler = new PickerHandlerSpy();
            var post = new DeferredThreadPost();
            harness.Render();

            Wire(harness, handler, post);
            harness.Render();

            PathEditor editor = EditorOf(harness, "DataDirectory");
            Assert.True(editor.PickPath());
            Assert.Equal(UiPathPickerKind.Directory, handler.Requests[0].Kind);

            handler.Deliver(0, @"D:\data");
            post.Drain();
            Assert.Equal(@"D:\data", model.DataDirectory);
        }
    }
}
