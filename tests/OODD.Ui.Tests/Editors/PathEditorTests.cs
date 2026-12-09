// 增量七：路径编辑器的内核验收。
//
// 负对照（每一条都证明"把机制关掉就 FAIL"）：
//   · 摘掉选择器服务（或 CanPick=false）→ 按钮矩形消失、那一块像素不再是焦点色、点击不触发；
//   · 只读 / 禁用 → 按钮不画、PickPath 直接拒绝；
//   · 用户取消 → 不发写回事件；
//   · 选了与当前相同的路径 → 脏值闸门不发事件；
//   · 点按钮外 → 不触发选择器；
//   · 粘贴带换行 → 提交文本里不能留 CR/LF。
//
// 按钮像素只做严格比对：底色用主题焦点色直接填，不混合不近似。
// SKSurface 是 Premul，但焦点色 alpha=255，严格比对成立。
//
// 异步形状（IUiAsyncPathPickerService）那几条守的是"发起 ≠ 写回"这条分界：
// 点击后缓冲区必须一个字都没变、回调到了才写；回调投两次只认第一次；
// 发起失败必须把幂等闸门复位，否则下一次点击永远写不进去。
// 过滤器拆分是六腿共用的口径，所以规则本身也要有断言，不能只写在注释里。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>路径编辑器的验收用例。</summary>
    public class PathEditorTests
    {
        /// <summary>假选择器：记录调用次数与请求，结果可预设。</summary>
        private sealed class FakePicker : IUiPathPickerService
        {
            public string? Result;
            public bool Available = true;
            public int PickCount;
            public UiPathPickerRequest? LastRequest;

            public bool CanPick { get { return Available; } }

            public string? Pick(UiPathPickerRequest request)
            {
                PickCount++;
                LastRequest = request;
                return Result;
            }
        }

        private static TestScene NewScene(out PathEditor editor, string initial, FakePicker? picker)
        {
            var scene = new TestScene(new LegTestHost(240, 40, 1f));
            editor = new FilePathEditor("路径", initial);
            editor.Picker = picker;
            editor.Filter = "文本文件 (*.txt)|*.txt";
            editor.Title = "挑一个文件";
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 200f, 20f));
            scene.Layout();
            return scene;
        }

        private static SKColor PixelAt(TestScene scene, float x, float y)
        {
            SKPixmap? pixels = scene.Host.PeekPixels();
            Assert.NotNull(pixels);
            return pixels!.GetPixelColor((int)x, (int)y);
        }

        [Fact]
        public void 按钮像素严格等于主题焦点色()
        {
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", new FakePicker());
            scene.Layout();

            SKRect button = editor.ButtonBounds;
            Assert.True(button.Width > 0f, "有可用选择器时按钮必须画出来");

            // 取左上角内侧一点：描边在 Left+0.5，三个白点在中线，这一块是纯色底。
            SKColor pixel = PixelAt(scene, button.Left + 4f, button.Top + 3f);
            SKColor expected = scene.Root.Theme.FocusColor;
            Assert.Equal(expected.Red, pixel.Red);
            Assert.Equal(expected.Green, pixel.Green);
            Assert.Equal(expected.Blue, pixel.Blue);
            Assert.Equal(255, pixel.Alpha);
        }

        [Fact]
        public void 摘掉选择器_按钮消失且像素不再有焦点色()
        {
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", new FakePicker());
            scene.Layout();

            SKRect button = editor.ButtonBounds;
            float x = button.Left + 4f;
            float y = button.Top + 3f;
            SKColor colored = PixelAt(scene, x, y);
            SKColor expected = scene.Root.Theme.FocusColor;
            Assert.Equal(expected.Red, colored.Red);

            // 关掉机制：把服务摘掉，重画一帧。同一位置必须不再是那个颜色。
            editor.Picker = null;
            scene.Layout();
            Assert.Equal(SKRect.Empty, editor.ButtonBounds);
            Assert.Equal(0f, editor.ValueInsetRight);

            SKColor plain = PixelAt(scene, x, y);
            Assert.True(plain.Red != expected.Red || plain.Green != expected.Green || plain.Blue != expected.Blue,
                "服务摘掉后按钮还画着，就是点了没反应的假功能");
        }

        [Fact]
        public void 服务存在但不可用时不画按钮也不发请求()
        {
            var picker = new FakePicker { Available = false, Result = @"C:\picked.txt" };
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            Assert.False(editor.HasButton);
            Assert.Equal(SKRect.Empty, editor.ButtonBounds);
            Assert.False(editor.PickPath());
            Assert.Equal(0, picker.PickCount);
        }

        [Fact]
        public void 选中路径写回且请求带上当前值与过滤条件()
        {
            var picker = new FakePicker { Result = @"D:\logs\out.txt" };
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", picker);
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            Assert.True(editor.PickPath());
            Assert.Equal(@"D:\logs\out.txt", committed);
            Assert.Equal(@"D:\logs\out.txt", editor.Text);
            Assert.Equal(1, picker.PickCount);

            UiPathPickerRequest? request = picker.LastRequest;
            Assert.NotNull(request);
            Assert.Equal(UiPathPickerKind.File, request!.Kind);
            Assert.Equal(@"C:\a.txt", request.CurrentPath);
            Assert.Equal("文本文件 (*.txt)|*.txt", request.Filter);
            Assert.Equal("挑一个文件", request.Title);
        }

        [Fact]
        public void 点按钮命中_点按钮外不触发()
        {
            var picker = new FakePicker { Result = @"D:\picked.txt" };
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            SKRect button = editor.ButtonBounds;
            Assert.True(editor.OnPointerDown(new PointerPoint(button.Left + 6f, button.Top + 4f, 96.0)));
            Assert.Equal(1, picker.PickCount);

            // 负对照：点文本区不该再打开一次选择器。
            editor.OnPointerDown(new PointerPoint(4f, 4f, 96.0));
            Assert.Equal(1, picker.PickCount);
        }

        [Fact]
        public void 用户取消与脏值闸门都不发事件()
        {
            var picker = new FakePicker { Result = null };
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", picker);
            int events = 0;
            editor.ValueChanged += _ => events++;

            Assert.False(editor.PickPath());          // 取消
            Assert.Equal(0, events);

            picker.Result = @"C:\a.txt";            // 选了与当前已提交值完全相同
            Assert.False(editor.PickPath());
            Assert.Equal(0, events);

            // 正对照：换一个值必须放行。
            picker.Result = @"C:\b.txt";
            Assert.True(editor.PickPath());
            Assert.Equal(1, events);
        }

        [Fact]
        public void 只读与禁用时不画按钮也不接受选择()
        {
            var picker = new FakePicker { Result = @"D:\picked.txt" };
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", picker);

            editor.IsReadOnly = true;
            scene.Layout();
            Assert.False(editor.HasButton);
            Assert.False(editor.PickPath());
            Assert.Equal(0, picker.PickCount);

            editor.IsReadOnly = false;
            editor.IsEnabled = false;
            scene.Layout();
            Assert.False(editor.HasButton);
            Assert.False(editor.PickPath());
            Assert.Equal(0, picker.PickCount);

            // 正对照：恢复可编辑，按钮与选择都回来了。
            editor.IsEnabled = true;
            scene.Layout();
            Assert.True(editor.HasButton);
            Assert.True(editor.PickPath());
        }

        [Fact]
        public void 粘贴带换行的路径提交时剥掉换行()
        {
            using TestScene scene = NewScene(out PathEditor editor, @"C:\a.txt", new FakePicker());
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            editor.BeginEdit();
            editor.OnTextInput("X\r\nY");
            editor.CommitEdit();

            Assert.NotNull(committed);
            Assert.DoesNotContain("\r", committed);
            Assert.DoesNotContain("\n", committed);
        }

        [Fact]
        public void 目录编辑器把请求标成目录()
        {
            var picker = new FakePicker { Result = @"D:\data" };
            var scene = new TestScene(new LegTestHost(240, 40, 1f));
            var editor = new DirectoryPathEditor("目录", @"C:\data");
            editor.Picker = picker;
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 200f, 20f));
            scene.Layout();

            using (scene)
            {
                Assert.True(editor.PickPath());
                Assert.NotNull(picker.LastRequest);
                Assert.Equal(UiPathPickerKind.Directory, picker.LastRequest!.Kind);
            }
        }

        // ---------- 异步选择器（Avalonia / WinUI / Uno / MAUI 那四条腿用的形状） ----------

        /// <summary>假异步选择器：只记住回调，结果由测试自己"稍后"投。</summary>
        private sealed class FakeAsyncPicker : IUiAsyncPathPickerService
        {
            public bool Available = true;
            public bool StartResult = true;
            public int BeginCount;
            public UiPathPickerRequest? LastRequest;
            public Action<string?>? Callback;

            /// <summary>与假弹层服务共用的时序记录（只为"先收层还是先发起"这一条断言而存在）。</summary>
            public List<string>? Log;

            public bool CanPick { get { return Available; } }

            public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
            {
                BeginCount++;
                LastRequest = request;
                Callback = callback;
                if (Log != null) Log.Add("begin");
                return StartResult;
            }

            public void Complete(string? path)
            {
                Assert.NotNull(Callback);
                Callback!(path);
            }
        }

        private static TestScene NewAsyncScene(out PathEditor editor, string initial, FakeAsyncPicker? picker)
        {
            var scene = new TestScene(new LegTestHost(240, 40, 1f));
            editor = new FilePathEditor("路径", initial);
            editor.AsyncPicker = picker;
            editor.Filter = "文本文件 (*.txt)|*.txt";
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 200f, 20f));
            scene.Layout();
            return scene;
        }

        /// <summary>
        /// 假弹层服务。只做三件事：报开没开、被关掉时记一笔、往共用的时序记录里写"close"。
        /// 它存在的意义就是那条时序断言——原生模态与自绘 topmost 弹层的冲突是可达性问题，
        /// 先发起再收层等于没解决。
        /// </summary>
        private sealed class FakePopups : IPopupService
        {
            public bool Open = true;
            public int CloseCount;
            public List<string>? Log;

            public bool IsOpen { get { return Open; } }

            public bool Show(IPopupContent content)
            {
                Open = true;
                return true;
            }

            public void Close()
            {
                CloseCount++;
                Open = false;
                if (Log != null) Log.Add("close");
            }
        }

        [Fact]
        public void 发起选择器前先把开着的弹层收掉()
        {
            // 独立重量弹层在这类腿上是 topmost 窗口，原生模态对话框不是：
            // 不先收层，用户面对的是"被自家弹层压住、看不见也点不着"的文件对话框。
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);

            var popups = new FakePopups();
            var log = new List<string>();
            popups.Log = log;
            picker.Log = log;
            editor.PopupService = popups;

            Assert.True(editor.PickPath());
            Assert.Equal(1, popups.CloseCount);
            Assert.Equal(new[] { "close", "begin" }, log);   // 顺序也是判据：收层必须在前
            Assert.False(popups.IsOpen);
            Assert.Equal(1, picker.BeginCount);
        }

        [Fact]
        public void 弹层服务走解析器也收得到()
        {
            // 装配期递实例拿不到东西（网格那侧的 context 在首帧布局之前就造好了），
            // 所以 PathEditor 也接受延迟解析器。这条证解析器那条腿真被消费：
            // 一旦 EffectivePopups 退回只看 PopupService 实例，CloseCount 就变 0。
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);

            var popups = new FakePopups();
            editor.PopupServiceResolver = () => popups;

            Assert.True(editor.PickPath());
            Assert.Equal(1, popups.CloseCount);
            Assert.Equal(1, picker.BeginCount);
        }

        [Fact]
        public void 没有弹层开着时不收层()
        {
            // 配对的反面：无条件 Close 会让"本来没弹层"的常规点击也去领一次收层通知，
            // 各腿"写回后恰好领一帧"那条判据就从 1 变 2。
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);

            var popups = new FakePopups { Open = false };
            editor.PopupService = popups;

            Assert.True(editor.PickPath());
            Assert.Equal(0, popups.CloseCount);
            Assert.Equal(1, picker.BeginCount);
        }

        [Fact]
        public void 只有异步服务时也画按钮_点击只发起不写回()
        {
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            var written = new List<string>();
            editor.ValueChanged += text => written.Add(text);

            Assert.True(editor.HasButton, "异步服务可用时按钮必须画出来（这条腿真的能挑）");
            SKRect button = editor.ButtonBounds;
            Assert.True(button.Width > 0f);

            // 关键差异：异步分支的 true 只表示"已发起"。此刻一个字都不许变。
            Assert.True(editor.PickPath());
            Assert.Equal(1, picker.BeginCount);
            Assert.Equal(@"C:\a.txt", editor.Text);
            Assert.Empty(written);

            // 结果稍后到，才走同一条写回出口。
            picker.Complete(@"D:\picked.txt");
            Assert.Equal(@"D:\picked.txt", editor.Text);
            Assert.Equal(new[] { @"D:\picked.txt" }, written);
        }

        [Fact]
        public void 异步回调投两次只认第一次()
        {
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            var written = new List<string>();
            editor.ValueChanged += text => written.Add(text);

            Assert.True(editor.PickPath());
            picker.Complete(@"D:\one.txt");
            picker.Complete(@"D:\two.txt");       // 后端重复投递：撤销栈不能多一笔

            Assert.Single(written);
            Assert.Equal(@"D:\one.txt", editor.Text);
        }

        [Fact]
        public void 异步取消与同值都不写回()
        {
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            var written = new List<string>();
            editor.ValueChanged += text => written.Add(text);

            Assert.True(editor.PickPath());
            picker.Complete(null);                    // 取消
            Assert.Empty(written);

            Assert.True(editor.PickPath());
            picker.Complete(string.Empty);            // 空串等同取消
            Assert.Empty(written);

            Assert.True(editor.PickPath());
            picker.Complete(@"C:\a.txt");             // 与已提交值相同：脏值闸门
            Assert.Empty(written);

            Assert.Equal(@"C:\a.txt", editor.Text);
        }

        [Fact]
        public void 异步发起失败时不落下幂等闸门()
        {
            var picker = new FakeAsyncPicker { StartResult = false };
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            var written = new List<string>();
            editor.ValueChanged += text => written.Add(text);

            Assert.False(editor.PickPath());          // 连发起都失败
            Assert.Equal(1, picker.BeginCount);

            // 契约说失败就不许调回调；万一某条腿违约投了一次，这次点击不能留下半截状态。
            picker.Complete(@"D:\late.txt");
            Assert.Empty(written);
            Assert.Equal(@"C:\a.txt", editor.Text);

            // 闸门必须已经复位：下一次发起照常生效。
            picker.StartResult = true;
            Assert.True(editor.PickPath());
            picker.Complete(@"D:\next.txt");
            Assert.Equal(new[] { @"D:\next.txt" }, written);
        }

        [Fact]
        public void 异步服务不可用时不画按钮也不发起()
        {
            var picker = new FakeAsyncPicker { Available = false };
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);
            scene.Layout();

            Assert.False(editor.HasButton);
            Assert.Equal(SKRect.Empty, editor.ButtonBounds);
            Assert.Equal(0f, editor.ValueInsetRight);
            Assert.False(editor.PickPath());
            Assert.Equal(0, picker.BeginCount);
        }

        [Fact]
        public void 同步与异步同时在场时用同步那条()
        {
            var sync = new FakePicker { Result = @"D:\sync.txt" };
            var async = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", async);
            editor.Picker = sync;
            scene.Layout();

            var written = new List<string>();
            editor.ValueChanged += text => written.Add(text);

            // 当场能拿到结果就不该走"稍后再说"那条：否则同一次点击有两个真相。
            Assert.True(editor.PickPath());
            Assert.Equal(1, sync.PickCount);
            Assert.Equal(0, async.BeginCount);
            Assert.Equal(@"D:\sync.txt", editor.Text);
            Assert.Equal(new[] { @"D:\sync.txt" }, written);
        }

        [Fact]
        public void 两种服务都摘掉时不画按钮()
        {
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", new FakeAsyncPicker());
            scene.Layout();
            Assert.True(editor.HasButton);

            editor.AsyncPicker = null;
            scene.Layout();
            Assert.False(editor.HasButton);
            Assert.False(editor.PickPath());
            Assert.Equal(SKRect.Empty, editor.ButtonBounds);
        }

        [Fact]
        public void 异步分支把请求的过滤器与标题带过去()
        {
            var picker = new FakeAsyncPicker();
            using TestScene scene = NewAsyncScene(out PathEditor editor, @"C:\a.txt", picker);
            editor.Title = "挑一个文件";
            scene.Layout();

            Assert.True(editor.PickPath());
            Assert.NotNull(picker.LastRequest);
            Assert.Equal("挑一个文件", picker.LastRequest!.Title);
            Assert.Equal(UiPathPickerKind.File, picker.LastRequest!.Kind);
            Assert.Equal(@"C:\a.txt", picker.LastRequest!.CurrentPath);
        }

        // ---------- 过滤器语法（六腿共用，拆分手写在契约上） ----------

        [Fact]
        public void 过滤器串按名称与模式成对拆开()
        {
            var request = new UiPathPickerRequest(UiPathPickerKind.File, @"C:\a")
            {
                Filter = "文本文件 (*.txt)|*.txt|全部文件|*.*",
            };

            IReadOnlyList<UiPathFilter> filters = request.ParseFilters();
            Assert.Equal(2, filters.Count);
            Assert.Equal("文本文件 (*.txt)", filters[0].Name);
            Assert.Equal("*.txt", filters[0].Pattern);
            Assert.Equal("全部文件", filters[1].Name);
            Assert.Equal("*.*", filters[1].Pattern);
        }

        [Fact]
        public void 过滤器拆分的三条丢弃规则()
        {
            // 落单的名称没有模式 → 丢
            var odd = new UiPathPickerRequest(UiPathPickerKind.File, string.Empty) { Filter = "只有名字" };
            Assert.Empty(odd.ParseFilters());

            // 模式为空串 → 丢（否则平台那边是个选不了的空白项）
            var blank = new UiPathPickerRequest(UiPathPickerKind.File, string.Empty) { Filter = "空的| " };
            Assert.Empty(blank.ParseFilters());

            // 名称为空 → 拿模式顶上，对话框里不许出现空白行
            var noName = new UiPathPickerRequest(UiPathPickerKind.File, string.Empty) { Filter = "|*.cs" };
            IReadOnlyList<UiPathFilter> only = noName.ParseFilters();
            Assert.Single(only);
            Assert.Equal("*.cs", only[0].Name);

            // 空过滤器 = 不给过滤器，六腿各自用平台默认
            var none = new UiPathPickerRequest(UiPathPickerKind.File, string.Empty);
            Assert.Empty(none.ParseFilters());
        }
    }
}
