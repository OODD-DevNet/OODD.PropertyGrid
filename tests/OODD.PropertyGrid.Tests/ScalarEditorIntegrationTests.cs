// 标量类型编辑器接到网格上的验收：日期时间、时间跨度、GUID、Uri 各自有各自的编辑器。
//
// 这一腿只验"接线对不对"——编辑器自己的行为在 OODD.Ui.Tests 的 ScalarEditorTests 里。

using System;
using System.ComponentModel;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>标量类型编辑器的接线验收用例。</summary>
    public class ScalarEditorIntegrationTests
    {
        /// <summary>各种标量类型各一。</summary>
        public sealed class ScalarModel
        {
            /// <summary>日期时间。</summary>
            [DisplayName("出厂日期")]
            public DateTime ManufacturedOn { get; set; } = new DateTime(2024, 3, 1);

            /// <summary>带偏移的日期时间。</summary>
            [DisplayName("上次维护")]
            public DateTimeOffset LastServiceAt { get; set; } =
                new DateTimeOffset(2024, 3, 1, 8, 0, 0, TimeSpan.FromHours(8));

            /// <summary>运行时长。</summary>
            [DisplayName("运行时长")]
            public TimeSpan Uptime { get; set; } = TimeSpan.FromHours(72);

            /// <summary>标识。</summary>
            [DisplayName("标识")]
            public Guid Id { get; set; } = new Guid("6f9619ff-8b86-d011-b42d-00cf4fc964ff");

            /// <summary>回传地址。</summary>
            [DisplayName("回传地址")]
            public Uri Endpoint { get; set; } = new Uri("http://127.0.0.1:8080/report");
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        private static UiWidget? EditorOf(GridHarness harness, string displayName)
        {
            int index = IndexOfDisplayName(harness, displayName);
            Assert.True(index >= 0, "没找到行：" + displayName);
            return harness.Grid.RowWidgetAt(index)!.Editor;
        }

        [Fact]
        public void 每种标量类型装上各自的编辑器()
        {
            using var harness = new GridHarness(new ScalarModel());
            harness.Render();

            Assert.IsType<DateTimeEditor>(EditorOf(harness, "出厂日期"));
            Assert.IsType<DateTimeEditor>(EditorOf(harness, "上次维护"));
            Assert.IsType<DurationEditor>(EditorOf(harness, "运行时长"));
            Assert.IsType<GuidEditor>(EditorOf(harness, "标识"));
            Assert.IsType<UriEditor>(EditorOf(harness, "回传地址"));
        }

        [Fact]
        public void 日期时间编辑器按模型的值显示()
        {
            using var harness = new GridHarness(new ScalarModel());
            harness.Render();

            var editor = EditorOf(harness, "出厂日期") as DateTimeEditor;
            Assert.NotNull(editor);
            Assert.Equal("2024-03-01 00:00:00", editor!.Text);
            Assert.Equal(SKTextAlign.Right, editor.AlignValue);
        }

        [Fact]
        public void 带偏移的日期时间保留偏移()
        {
            using var harness = new GridHarness(new ScalarModel());
            harness.Render();

            var editor = EditorOf(harness, "上次维护") as DateTimeEditor;
            Assert.NotNull(editor);
            Assert.True(editor!.IsOffset);
            Assert.Equal("2024-03-01 08:00:00 +08:00", editor.Text);
        }

        [Fact]
        public void 时间跨度显示成友好中文()
        {
            using var harness = new GridHarness(new ScalarModel());
            harness.Render();

            var editor = EditorOf(harness, "运行时长") as DurationEditor;
            Assert.NotNull(editor);
            Assert.Equal("3天0小时0分0秒", editor!.Text);
        }

        [Fact]
        public void GUID显示成规范写法()
        {
            using var harness = new GridHarness(new ScalarModel());
            harness.Render();

            var editor = EditorOf(harness, "标识") as GuidEditor;
            Assert.NotNull(editor);
            Assert.Equal("6F9619FF-8B86-D011-B42D-00CF4FC964FF", editor!.Text);
        }
    }
}
