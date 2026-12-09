// 增量五：多字段编辑器在 WinForms 宿主腿上的验收。
//
// 守的是"多字段编辑器在**真实宿主**上也没断"：
// 内核里写回对了不等于宿主里写回对了——宿主有自己的画布缩放与贴图管线。
//
// 正对照：在宿主上编辑点属性，模型里的 Point 真的变成新值。
// 像素正对照：点属性的值格确实画出了内容（不是一片空白）。

using System;
using System.Collections.Generic;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>多字段编辑器的 WinForms 宿主验收。</summary>
    public sealed class MultiFieldEditorHostTests
    {
        [Fact]
        public void 点编辑器_宿主上编辑后写回模型()
        {
            var model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName("Location")) as MultiFieldEditor;
            Assert.NotNull(editor);

            editor!.BeginEdit();
            editor.SetFieldText(0, "5");
            editor.SetFieldText(1, "9");
            editor.CommitEdit();

            Assert.Equal(new Point(5, 9), model.Location);
        }

        [Fact]
        public void 区间编辑器_宿主上Min大于Max被拦()
        {
            var model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName("PressureRange")) as RangeEditor;
            Assert.NotNull(editor);

            editor!.BeginEdit();
            editor.SetFieldText(0, "50");
            editor.SetFieldText(1, "20"); // Min > Max
            editor.CommitEdit();

            // 校验拦住：模型原值不动。
            Assert.Equal(new IntRange(10, 90), model.PressureRange);
        }

        [Fact]
        public void 点编辑器_值格确实画出了内容()
        {
            var model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(Point));
            Assert.True(rowIndex >= 0, "样例模型里没有 Point 属性行");

            SKRectI valueRect = harness.ValueRect(rowIndex);
            Assert.True(valueRect.Width > 4 && valueRect.Height > 4, "值格太小，取不到像素");

            var pixels = harness.Pixels();
            var seen = new HashSet<uint>();
            for (int y = valueRect.Top; y < valueRect.Bottom; y += 2)
            {
                for (int x = valueRect.Left; x < valueRect.Right; x += 2)
                {
                    SKColor c = pixels.GetPixelColor(x, y);
                    seen.Add((uint)((c.Alpha << 24) | (c.Red << 16) | (c.Green << 8) | c.Blue));
                    if (seen.Count >= 3) break;
                }

                if (seen.Count >= 3) break;
            }

            // 正对照：值格里至少有文本与背景两种颜色——若编辑器没画任何东西，必 FAIL。
            Assert.True(seen.Count >= 2, "点编辑器的值格是一片空白，没有画出字段文本");
        }
    }
}
