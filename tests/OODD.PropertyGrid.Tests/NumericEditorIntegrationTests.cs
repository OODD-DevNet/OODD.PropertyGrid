// 数值编辑器接到网格上的验收：注册表装配、描述符透传、端到端写回。
//
// 这一腿验的是"接线"：编辑器本身的行为在 OODD.Ui.Tests 里验，
// 这里验的是网格有没有真的按注册表装配、描述符有没有真的透到编辑器、
// 回车之后模型里是不是真的变成了新值。

using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using SkiaSharp;
using Xunit;
using OODD.PropertyModel;
using OODD.PropertyGrid.Editors;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>数值编辑器的接线验收用例。</summary>
    public class NumericEditorIntegrationTests
    {
        /// <summary>带区间与单位的模型。</summary>
        public sealed class NumericModel
        {
            /// <summary>压力设定值。</summary>
            [DisplayName("压力")]
            [RangeAttribute(0, 100)]
            [Unit("kPa")]
            public double Pressure { get; set; } = 25.5;

            /// <summary>计数。</summary>
            [DisplayName("计数")]
            public int Count { get; set; } = 7;

            /// <summary>名字（文本，用来当负对照）。</summary>
            [DisplayName("名字")]
            public string Name { get; set; } = "abc";
        }

        /// <summary>自定义编辑器：描述符里点名要它。</summary>
        public sealed class MarkerEditor : TextEditor
        {
            /// <summary>构造。</summary>
            /// <param name="label">标签。</param>
            /// <param name="initialValue">初值。</param>
            public MarkerEditor(string label, string initialValue) : base(label, initialValue)
            {
            }
        }

        /// <summary>点名要 MarkerEditor 的模型。</summary>
        public sealed class MarkedModel
        {
            /// <summary>带自定义编辑器的数值属性。</summary>
            [DisplayName("标记")]
            [EditorType(typeof(MarkerEditor))]
            public int Marked { get; set; } = 3;
        }

        /// <summary>
        /// 先注册再显示的测试台：注册表在第一帧之前就要定下来，
        /// 所以这一台不预渲染，让用例自己决定什么时候第一次画。
        /// </summary>
        private sealed class LateHarness : IDisposable
        {
            private readonly GridHost _host;
            private readonly UiRoot _root;

            internal LateHarness(object root)
            {
                _host = new GridHost();
                _root = new UiRoot(_host);
                _root.Events = new UiEventHandler(_root);
                Session = new PropertyModelSession(root);
                Grid = new PropertyGridWidget(Session);
                _root.Root.Add(Grid);
            }

            internal PropertyModelSession Session { get; }

            internal PropertyGridWidget Grid { get; }

            internal void Render()
            {
                _root.Render();
            }

            public void Dispose()
            {
                Grid.Dispose();
                _root.Dispose();
                _host.Dispose();
            }
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        /// <summary>点某一行的值格（内容坐标换算到表面坐标再点）。</summary>
        private static void ClickValueCell(GridHarness harness, int rowIndex)
        {
            PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(rowIndex);
            Assert.NotNull(widget);
            UiWidget? editor = widget!.Editor;
            Assert.NotNull(editor);

            SKRect rect = editor!.Bounds;
            float offset = harness.Grid.ScrollOffset;
            harness.Click(rect.Right - 1f, rect.Top + rect.Height * 0.5f - offset);
        }

        /// <summary>选中某一行的值格并进入编辑态，缓冲区全选。</summary>
        private static TextEditor BeginReplace(GridHarness harness, int rowIndex)
        {
            ClickValueCell(harness, rowIndex);
            var editor = harness.Grid.GetEditor(rowIndex) as TextEditor;
            Assert.NotNull(editor);
            editor!.Cell.SelectAll();
            return editor;
        }

        [Fact]
        public void 数值属性装上数值编辑器_文本属性不装()
        {
            using var harness = new GridHarness(new NumericModel());
            harness.Render();

            int pressure = IndexOfDisplayName(harness, "压力");
            int name = IndexOfDisplayName(harness, "名字");
            Assert.True(pressure >= 0);
            Assert.True(name >= 0);

            PropertyGridRowWidget? numeric = harness.Grid.RowWidgetAt(pressure);
            PropertyGridRowWidget? textual = harness.Grid.RowWidgetAt(name);

            Assert.IsType<NumericEditor>(numeric!.Editor);

            // 负对照：文本属性不该被换成数值编辑器。
            Assert.IsType<TextEditor>(textual!.Editor);
            Assert.IsNotType<NumericEditor>(textual!.Editor);
        }

        [Fact]
        public void 描述符的区间与单位透到编辑器()
        {
            using var harness = new GridHarness(new NumericModel());
            harness.Render();

            int pressure = IndexOfDisplayName(harness, "压力");
            Assert.True(pressure >= 0);

            var editor = harness.Grid.RowWidgetAt(pressure)!.Editor as NumericEditor;
            Assert.NotNull(editor);
            Assert.Equal(0d, editor!.Minimum);
            Assert.Equal(100d, editor.Maximum);
            Assert.Equal("kPa", editor.Unit);
            Assert.Equal(SKTextAlign.Right, editor.AlignValue);
        }

        [Fact]
        public void 回车之后模型里真的是新值()
        {
            var model = new NumericModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int count = IndexOfDisplayName(harness, "计数");
            Assert.True(count >= 0);

            BeginReplace(harness, count);
            harness.Type("42");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(42, model.Count);
        }

        [Fact]
        public void 越界的输入被钳制后写回()
        {
            var model = new NumericModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int pressure = IndexOfDisplayName(harness, "压力");
            Assert.True(pressure >= 0);

            BeginReplace(harness, pressure);
            harness.Type("999");
            harness.Key(new KeyInfo(KeyAction.Enter));

            // 上限 100：写回的是钳制后的 100，不是 999。
            Assert.Equal(100d, model.Pressure);
        }

        [Fact]
        public void 上下键在编辑态给数值编辑器步进()
        {
            var model = new NumericModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int count = IndexOfDisplayName(harness, "计数");
            Assert.True(count >= 0);

            BeginReplace(harness, count);
            harness.Key(new KeyInfo(KeyAction.Up));

            // 计数从 7 加一步到 8，并立刻写回（步进是即改即见的）。
            Assert.Equal(8, model.Count);
        }

        [Fact]
        public void 注册表可以按值类型换掉编辑器()
        {
            using var harness = new LateHarness(new NumericModel());

            harness.Grid.Editors.RegisterValueType(typeof(int), context =>
            {
                var editor = new MarkerEditor(string.Empty, context.DisplayText);
                editor.Engine = context.Engine;
                editor.ValueChanged += context.WriteBack;
                return editor;
            });
            harness.Render();

            int count = -1;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == "计数") count = i;
            }

            Assert.True(count >= 0);
            Assert.IsType<MarkerEditor>(harness.Grid.RowWidgetAt(count)!.Editor);
        }

        [Fact]
        public void 描述符点名的编辑器类型命中注册表()
        {
            using var harness = new LateHarness(new MarkedModel());

            harness.Grid.Editors.RegisterEditorType(typeof(MarkerEditor), context =>
            {
                var editor = new MarkerEditor(string.Empty, context.DisplayText);
                editor.Engine = context.Engine;
                editor.ValueChanged += context.WriteBack;
                return editor;
            });
            harness.Render();

            int marked = -1;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == "标记") marked = i;
            }

            Assert.True(marked >= 0);
            Assert.IsType<MarkerEditor>(harness.Grid.RowWidgetAt(marked)!.Editor);
        }
    }
}
