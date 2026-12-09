// 增量七：路径 / 字体编辑器接到网格上的验收（装配 + 端到端写回 + 服务注入）。
//
// 负对照：
//   · 宿主没接选择器 → 编辑器 Picker 为 null、按钮不画、PickPath 不写回；
//   · 服务存在但 CanPick=false → 同样不画按钮；
//   · 非法字体 → 模型原值不动、状态面板有说明；
//   · 运行时注入选择器若不同步已物化的行，按钮不会长出来（SyncPathPickers 的负对照）；
//   · 异步选择器（四条只能异步完成的腿用的形状）：回调晚到之前模型一个字都不动，
//     取消 / 空串 / 同值三种结果都不留撤销记录，闸门复位后换真路径照样写得进去。

using System;
using System.ComponentModel;
using Xunit;
using OODD.PropertyModel;
using OODD.Ui.Editors;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>路径 / 字体编辑器的网格接线验收用例。</summary>
    public class PathAndFontEditingTests
    {
        /// <summary>带路径与字体属性的模型。</summary>
        public sealed class PathFontModel
        {
            /// <summary>日志文件。</summary>
            [DisplayName("日志文件")]
            [EditorType(typeof(FilePathEditor))]
            public string LogFile { get; set; } = @"C:\a.txt";

            /// <summary>数据目录。</summary>
            [DisplayName("数据目录")]
            [EditorType(typeof(DirectoryPathEditor))]
            public string DataDirectory { get; set; } = @"C:\data";

            /// <summary>标题字体。</summary>
            [DisplayName("标题字体")]
            public FontSpec CaptionFont { get; set; } = new FontSpec("sans-serif", 12);
        }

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

        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static PathEditor PathEditorOf(GridHarness harness, string name)
        {
            var editor = harness.Grid.GetEditor(PathOf(name)) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        private static FontEditor FontEditorOf(GridHarness harness)
        {
            var editor = harness.Grid.GetEditor(PathOf("CaptionFont")) as FontEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        [Fact]
        public void 注册表按描述符与值类型装配三种编辑器()
        {
            using var harness = new GridHarness(new PathFontModel());
            harness.Render();

            Assert.IsType<FilePathEditor>(harness.Grid.GetEditor(PathOf("LogFile")));
            Assert.IsType<DirectoryPathEditor>(harness.Grid.GetEditor(PathOf("DataDirectory")));
            Assert.IsType<FontEditor>(harness.Grid.GetEditor(PathOf("CaptionFont")));
        }

        [Fact]
        public void 没接选择器时不画浏览按钮也不写回()
        {
            using var harness = new GridHarness(new PathFontModel());
            harness.Render();

            PathEditor editor = PathEditorOf(harness, "LogFile");
            Assert.Null(editor.Picker);
            Assert.Null(editor.AsyncPicker);
            Assert.False(editor.HasButton);
            Assert.Equal(0f, editor.ValueInsetRight);
            Assert.False(editor.PickPath());
        }

        // ---------- 异步选择器（Avalonia / WinUI / Uno / MAUI 四条腿用的形状） ----------

        /// <summary>假异步选择器：结果由测试自己"稍后"投，模拟原生对话框的完成时机。</summary>
        private sealed class FakeAsyncPicker : IUiAsyncPathPickerService
        {
            public bool Available = true;
            public int BeginCount;
            public UiPathPickerRequest? LastRequest;
            public Action<string?>? Callback;

            public bool CanPick { get { return Available; } }

            public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
            {
                BeginCount++;
                LastRequest = request;
                Callback = callback;
                return true;
            }

            public void Complete(string? path)
            {
                Assert.NotNull(Callback);
                Callback!(path);
            }
        }

        [Fact]
        public void 注入异步选择器_长出按钮_回调晚到才写模型()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var picker = new FakeAsyncPicker();
            harness.Grid.AsyncPathPicker = picker;
            harness.Render();

            PathEditor editor = PathEditorOf(harness, "LogFile");
            Assert.True(editor.HasButton, "只给异步服务也必须长出按钮——这条腿确实挑得了");

            Assert.True(editor.PickPath());           // true 的含义是"已发起"
            Assert.Equal(1, picker.BeginCount);
            Assert.Equal(@"C:\a.txt", model.LogFile); // 原生对话框还没关，模型一个字都不该动

            picker.Complete(@"D:\async\new.txt");
            Assert.Equal(@"D:\async\new.txt", model.LogFile);
            Assert.Equal(UiPathPickerKind.File, picker.LastRequest!.Kind);
            Assert.Equal(@"C:\a.txt", picker.LastRequest!.CurrentPath);
        }

        [Fact]
        public void 网格把弹层服务递到了路径格()
        {
            // 内核里 PathEditor 有了收弹层这一面，注册表不递服务就是"只有形状没有消费者"。
            // 递的必须是解析器：context 在首帧布局之前造的，那时取实例恒为 null
            // （实测：断言 editor.PopupService 非空当场就红）。
            // 这条只证接线在且真给得出东西；时序本身归内核那两条断言。
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            PathEditor editor = PathEditorOf(harness, "LogFile");
            Assert.NotNull(editor.PopupServiceResolver);
            Assert.Same(harness.Events.Popups, editor.PopupServiceResolver!());
        }

        [Fact]
        public void 异步回调写回后内核要领到一帧()
        {
            // 守的是内核那条契约，不是某条腿的补丁：值一旦进模型，就必须有一帧把它画出来。
            // 同步腿蹭得到输入派发尾部那一踢，看不出这条契约缺了会怎样；异步回调落在派发之外，
            // 缺了就表现为"选了文件格子不动"。所以判据立在写回出口本身。
            // 通道也要看对：RequestFrame 经调度器合并成"请宿主排一次绘制"，可观测的是
            // Frames.RequestRepaintCount；帧尾那条脏区报告在无头环境里走不到。
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var picker = new FakeAsyncPicker();
            harness.Grid.AsyncPathPicker = picker;
            harness.Render();

            PathEditor editor = PathEditorOf(harness, "LogFile");
            int before = harness.Root.Frames.RequestRepaintCount;

            Assert.True(editor.PickPath());
            Assert.Equal(0, harness.Root.Frames.RequestRepaintCount - before);   // 结果还没到手，催帧是白醒一帧

            picker.Complete(@"D:\async\new.txt");
            Assert.Equal(1, harness.Root.Frames.RequestRepaintCount - before);   // 写回了，恰好一帧
        }

        [Fact]
        public void 异步选择器取消时模型原值不动也不留撤销记录()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var picker = new FakeAsyncPicker();
            harness.Grid.AsyncPathPicker = picker;
            harness.Render();
            Assert.False(harness.Session.History.CanUndo);

            PathEditor editor = PathEditorOf(harness, "DataDirectory");
            Assert.True(editor.PickPath());
            Assert.Equal(UiPathPickerKind.Directory, picker.LastRequest!.Kind);

            picker.Complete(null);                       // 取消：一个字都不该动
            Assert.Equal(@"C:\data", model.DataDirectory);
            Assert.Equal(@"C:\data", editor.Text);
            Assert.False(harness.Session.History.CanUndo);

            picker.Complete(string.Empty);               // 空串等同取消
            Assert.False(harness.Session.History.CanUndo);

            picker.Complete(@"C:\data");                 // 与已提交值相同：脏值闸门
            Assert.False(harness.Session.History.CanUndo);

            // 闸门必须还开着：真正换一个新路径要能写进去。
            Assert.True(editor.PickPath());
            picker.Complete(@"D:\data");
            Assert.Equal(@"D:\data", model.DataDirectory);
            Assert.True(harness.Session.History.CanUndo);
        }

        [Fact]
        public void 异步选择器与同步选择器同时在场时用同步那条()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var sync = new FakePicker { Result = @"D:\sync.txt" };
            var async = new FakeAsyncPicker();
            harness.Grid.PathPicker = sync;
            harness.Grid.AsyncPathPicker = async;
            harness.Render();

            Assert.True(PathEditorOf(harness, "LogFile").PickPath());
            Assert.Equal(1, sync.PickCount);
            Assert.Equal(0, async.BeginCount);                       // 当场能拿到就不该走"稍后再说"
            Assert.Equal(@"D:\sync.txt", model.LogFile);
        }

        [Fact]
        public void 服务不可用时不画按钮()
        {
            using var harness = new GridHarness(new PathFontModel());
            harness.Render();
            harness.Grid.PathPicker = new FakePicker { Available = false, Result = @"D:\x.txt" };
            harness.Render();

            PathEditor editor = PathEditorOf(harness, "LogFile");
            Assert.False(editor.HasButton);
            Assert.False(editor.PickPath());
        }

        [Fact]
        public void 运行时注入选择器_已物化的格子长出按钮且选路径写回模型()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();                       // 行已经物化，编辑器已经造好

            var picker = new FakePicker { Result = @"D:\logs\new.txt" };
            harness.Grid.PathPicker = picker;
            harness.Render();

            PathEditor editor = PathEditorOf(harness, "LogFile");
            Assert.True(editor.HasButton, "注入后已存在的格子也必须长出按钮");
            Assert.True(editor.ValueInsetRight > 0f);

            Assert.True(editor.PickPath());
            Assert.Equal(@"D:\logs\new.txt", model.LogFile);
            Assert.Equal(1, picker.PickCount);
            Assert.Equal(UiPathPickerKind.File, picker.LastRequest!.Kind);
            Assert.Equal(@"C:\a.txt", picker.LastRequest.CurrentPath);
        }

        [Fact]
        public void 目录编辑器的请求标成目录且写回模型()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();
            harness.Grid.PathPicker = new FakePicker { Result = @"D:\data" };
            harness.Render();

            Assert.True(PathEditorOf(harness, "DataDirectory").PickPath());
            Assert.Equal(@"D:\data", model.DataDirectory);
        }

        [Fact]
        public void 字体编辑后端到端写回模型()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            FontEditor editor = FontEditorOf(harness);
            editor.BeginEdit();
            editor.SetFieldText(0, "Segoe UI");
            editor.SetFieldText(1, "16");
            editor.SetFieldText(2, "Bold Italic");
            editor.CommitEdit();

            Assert.Equal(new FontSpec("Segoe UI", 16, true, true), model.CaptionFont);
        }

        [Fact]
        public void 非法字体被拦_模型不动且状态面板有说明()
        {
            var model = new PathFontModel();
            using var harness = new GridHarness(model);
            harness.Render();

            FontEditor editor = FontEditorOf(harness);
            editor.BeginEdit();
            editor.SetFieldText(1, "0");            // 字号必须 > 0
            editor.CommitEdit();

            Assert.Equal(new FontSpec("sans-serif", 12), model.CaptionFont);
            Assert.True(harness.Grid.HasError, "校验失败必须报错，不能只把值弹回去");
            Assert.Contains("字号", harness.Grid.StatusText ?? string.Empty, StringComparison.Ordinal);

            // 正对照：换成合法值，模型必须跟着变。
            editor.BeginEdit();
            editor.SetFieldText(1, "13");
            editor.CommitEdit();
            Assert.Equal(new FontSpec("sans-serif", 13), model.CaptionFont);
        }

        [Fact]
        public void 字体文本在转换器里双向一致()
        {
            var font = new FontSpec("Segoe UI", 14.5, true, true);
            string text = PropertyValueConverter.Format(font);
            Assert.Equal("Segoe UI, 14.5, Bold Italic", text);

            Assert.True(PropertyValueConverter.TryConvert(text, typeof(FontSpec), out object? value));
            Assert.Equal(font, Assert.IsType<FontSpec>(value));

            // 负对照：四段（族名带逗号）、零字号、未知样式一律拒收。
            Assert.False(PropertyValueConverter.TryConvert("A,B, 12, Bold", typeof(FontSpec), out _));
            Assert.False(PropertyValueConverter.TryConvert("sans-serif, 0, Bold", typeof(FontSpec), out _));
            Assert.False(PropertyValueConverter.TryConvert("sans-serif, 12, Weird", typeof(FontSpec), out _));
        }
    }
}
