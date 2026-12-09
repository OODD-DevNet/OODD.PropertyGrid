// 增量五：多字段编辑器接到网格上的验收（接线 + 端到端写回）。
//
// 守的是"网格确实按注册表装配了多字段编辑器、且回车/提交之后模型真的变成新值"。
// 区间的 Min ≤ Max 校验也在网格路径上验一遍（不只是内核）。

using System;
using System.ComponentModel;
using System.Drawing;
using Xunit;
using OODD.PropertyModel;
using OODD.Ui.Editors;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>多字段编辑器的网格接线验收用例。</summary>
    public class MultiFieldEditingTests
    {
        /// <summary>带几何与区间属性的模型。</summary>
        public sealed class GeometryModel
        {
            /// <summary>位置。</summary>
            [DisplayName("位置")]
            public Point Location { get; set; } = new Point(3, 4);

            /// <summary>尺寸。</summary>
            [DisplayName("尺寸")]
            public Size ViewSize { get; set; } = new Size(30, 40);

            /// <summary>矩形。</summary>
            [DisplayName("矩形")]
            public Rectangle CalibRect { get; set; } = new Rectangle(1, 2, 3, 4);

            /// <summary>区间。</summary>
            [DisplayName("区间")]
            public IntRange PressureRange { get; set; } = new IntRange(10, 90);

            /// <summary>速度向量。</summary>
            [DisplayName("速度向量")]
            public Vector2D Velocity { get; set; } = new Vector2D(1.25, -3.5);
        }

        private static MultiFieldEditor EditorOf(GridHarness harness, string propertyName)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName(propertyName)) as MultiFieldEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        [Fact]
        public void 点编辑器_编辑后写回模型()
        {
            var model = new GeometryModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = EditorOf(harness, "Location");
            editor.BeginEdit();
            editor.SetFieldText(0, "5");
            editor.SetFieldText(1, "9");
            editor.CommitEdit();

            Assert.Equal(new Point(5, 9), model.Location);
        }

        [Fact]
        public void 矩形编辑器_四个字段都写回()
        {
            var model = new GeometryModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = EditorOf(harness, "CalibRect");
            editor.BeginEdit();
            editor.SetFieldText(0, "10");
            editor.SetFieldText(1, "20");
            editor.SetFieldText(2, "30");
            editor.SetFieldText(3, "40");
            editor.CommitEdit();

            Assert.Equal(new Rectangle(10, 20, 30, 40), model.CalibRect);
        }

        [Fact]
        public void 区间编辑器_有效区间写回_无效区间被拦()
        {
            var model = new GeometryModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = EditorOf(harness, "PressureRange");

            // 负对照：Min > Max 必须被校验挡住，模型原值不动，且状态面板要说明原因。
            editor.BeginEdit();
            editor.SetFieldText(0, "50");
            editor.SetFieldText(1, "20");
            editor.CommitEdit();
            Assert.Equal(new IntRange(10, 90), model.PressureRange);
            Assert.True(harness.Grid.HasError, "校验失败却没报错，用户只会看到值被弹回去");
            Assert.NotNull(harness.Grid.StatusText);
            Assert.True(harness.Grid.StatusText!.IndexOf("Min", StringComparison.Ordinal) >= 0);

            // 正对照：重新进入编辑、给出合法区间，写回并清掉错误。
            editor.BeginEdit();
            editor.SetFieldText(0, "50");
            editor.SetFieldText(1, "99");
            editor.CommitEdit();
            Assert.Equal(new IntRange(50, 99), model.PressureRange);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 多字段编辑器确实被安装到几何类型上()
        {
            using var harness = new GridHarness(new GeometryModel());
            harness.Render();

            Assert.IsType<PointEditor>(EditorOf(harness, "Location"));
            Assert.IsType<SizeEditor>(EditorOf(harness, "ViewSize"));
            Assert.IsType<RectangleEditor>(EditorOf(harness, "CalibRect"));
            Assert.IsType<RangeEditor>(EditorOf(harness, "PressureRange"));
            Assert.IsType<VectorEditor>(EditorOf(harness, "Velocity"));
        }

        [Fact]
        public void 向量编辑器_编辑后写回模型()
        {
            var model = new GeometryModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = EditorOf(harness, "Velocity");
            Assert.Equal("1.25, -3.5", editor.DisplayText);

            editor.BeginEdit();
            editor.SetFieldText(0, "2.5");
            editor.SetFieldText(1, "8.75");
            editor.CommitEdit();

            Assert.Equal(new Vector2D(2.5, 8.75), model.Velocity);
        }

        [Fact]
        public void 数值字段非法_模型原值不动且报错()
        {
            var model = new GeometryModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = EditorOf(harness, "Location");
            editor.BeginEdit();
            editor.SetFieldText(0, "not-a-number");
            editor.CommitEdit();

            // 负对照：IsNumber 没有消费者时，转换器会收到 "not-a-number, 4"，
            // 网格报的是"不是合法的 Point"，而这里要求更早、更准的字段级报错。
            Assert.Equal(new Point(3, 4), model.Location);
            Assert.True(harness.Grid.HasError);
            Assert.True(harness.Grid.StatusText!.IndexOf("X", StringComparison.Ordinal) >= 0);
        }
    }
}
