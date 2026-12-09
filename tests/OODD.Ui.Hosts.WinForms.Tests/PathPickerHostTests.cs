// 增量七：路径选择器在 WinForms 宿主腿上的接线验收。
//
// 守的是"至少有一条腿真的把原生选择器接上了"，而不只是内核里立了个接口：
//   · 纯逻辑宿主（netstandard2.0，无壳层）实现了 IUiPathPickerService，
//     但没注入处理函数时 CanPick=false → 网格里的路径编辑器不画假按钮；
//   · 框架壳层把处理函数注入后，同一批已物化的格子立刻长出按钮，
//     选择结果经网格写回模型。
//
// 无头测试只调委托，不 new 任何对话框、不启动 GUI。

using System;
using Xunit;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>路径选择器的 WinForms 宿主接线验收。</summary>
    public sealed class PathPickerHostTests
    {
        private static PathEditor EditorOf(WinFormsHarness harness)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName("LogFile")) as PathEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        [Fact]
        public void 没有壳层时不画假按钮()
        {
            using var harness = new WinFormsHarness(new DeviceModel());
            harness.Render();

            Assert.False(harness.Host.CanPick);
            Assert.Null(harness.Host.PathPickerHandler);

            PathEditor editor = EditorOf(harness);
            Assert.NotNull(editor.PickerResolver);      // 网格挂的是延迟解析器，不是实例快照
            Assert.Same(harness.Host, editor.PickerResolver!());   // 解析确实落到宿主
            Assert.False(editor.HasButton);             // 但服务不可用，所以不画
            Assert.False(editor.PickPath());
        }

        [Fact]
        public void 注入壳层处理函数后按钮出现且选择写回模型()
        {
            var model = new DeviceModel();
            using var harness = new WinFormsHarness(model);
            harness.Render();

            UiPathPickerRequest? seen = null;
            harness.Host.PathPickerHandler = request =>
            {
                seen = request;
                return @"D:\logs\picked.log";
            };

            Assert.True(harness.Host.CanPick);
            PathEditor editor = EditorOf(harness);
            Assert.True(editor.HasButton, "服务可用后按钮必须出现（无需重建行控件）");

            harness.Render();
            Assert.True(editor.ValueInsetRight > 0f, "值文本必须给按钮让位");

            Assert.True(editor.PickPath());
            Assert.Equal(@"D:\logs\picked.log", model.LogFile);
            Assert.NotNull(seen);
            Assert.Equal(UiPathPickerKind.File, seen!.Kind);
            Assert.Equal(@"C:\logs\device.log", seen.CurrentPath);
        }

        [Fact]
        public void 处理函数返回空串等同取消_模型不动()
        {
            var model = new DeviceModel();
            using var harness = new WinFormsHarness(model);
            harness.Render();
            harness.Host.PathPickerHandler = _ => string.Empty;

            Assert.False(EditorOf(harness).PickPath());
            Assert.Equal(@"C:\logs\device.log", model.LogFile);
        }
    }
}
