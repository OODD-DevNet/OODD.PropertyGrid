// 增量七 · U6 尾项：路径选择器在 Eto 宿主腿上的接线验收。
//
// Eto 也是「同步组」：`OpenFileDialog.ShowDialog` 直接给 DialogResult + FileName，
// 内核那条同步契约接得上，不需要异步形状。
//
// 分层约束在这条腿上最硬：A 层（EtoPropertyGridHost.cs）编在 netstandard2.0，
// csproj 用 Compile Remove 把带 Eto 类型的文件全剔掉，所以 A 层只能挂委托——
// 本文件因此**只调委托**，不开对话框（真正 new 对话框的那段在
// EtoPropertyGridControl.PickPath，只在 net8.0-windows 上编译，属真机项）。
//
// 三条判据与 WinForms / WPF 腿完全同形：没注入 ⇒ 不画假按钮；注入 ⇒ 长出按钮并写回；
// 空串 ⇒ 等同取消。

using System;
using System.ComponentModel;
using Xunit;
using OODD.PropertyModel;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Eto.Tests
{
    /// <summary>路径选择器的 Eto 宿主接线验收。</summary>
    public sealed class PathPickerHostTests
    {
        /// <summary>只给这几条用例用的模型（不动 EtoProbeModel，免得撑破别的用例的几何假设）。</summary>
        private sealed class PathModel
        {
            /// <summary>配置文件。</summary>
            [DisplayName("配置文件")]
            [EditorType(typeof(FilePathEditor))]
            public string ConfigFile { get; set; } = @"C:\cfg\app.ini";
        }

        private static PathEditor EditorOf(EtoHarness harness)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName("ConfigFile")) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        [Fact]
        public void 没有壳层注入时不画假按钮()
        {
            using var harness = new EtoHarness(new PathModel());
            harness.Render();

            Assert.False(harness.Host.CanPick);
            Assert.Null(harness.Host.PathPickerHandler);

            PathEditor editor = EditorOf(harness);
            Assert.NotNull(editor.PickerResolver);
            Assert.Same(harness.Host, editor.PickerResolver!());
            Assert.False(editor.HasButton);
            Assert.False(editor.PickPath());
        }

        [Fact]
        public void 注入后按钮出现且选择写回模型()
        {
            var model = new PathModel();
            using var harness = new EtoHarness(model);
            harness.Render();

            UiPathPickerRequest? seen = null;
            harness.Host.PathPickerHandler = request =>
            {
                seen = request;
                return @"D:\cfg\app.ini";
            };

            Assert.True(harness.Host.CanPick);
            PathEditor editor = EditorOf(harness);
            Assert.True(editor.HasButton, "服务可用后按钮必须出现（无需重建行控件）");

            harness.Render();
            Assert.True(editor.ValueInsetRight > 0f, "值文本必须给按钮让位");

            Assert.True(editor.PickPath());
            Assert.Equal(@"D:\cfg\app.ini", model.ConfigFile);
            Assert.Equal(UiPathPickerKind.File, seen!.Kind);
            Assert.Equal(@"C:\cfg\app.ini", seen.CurrentPath);
        }

        [Fact]
        public void 处理函数返回空串等同取消_模型不动()
        {
            var model = new PathModel();
            using var harness = new EtoHarness(model);
            harness.Render();
            harness.Host.PathPickerHandler = _ => string.Empty;

            Assert.False(EditorOf(harness).PickPath());
            Assert.Equal(@"C:\cfg\app.ini", model.ConfigFile);
        }
    }
}
