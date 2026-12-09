// 下拉编辑器的验收：整值替换、取消不写、锚点下标。
//
// 整值替换那条的正对照是长度：旧值 5 个字符，新项 4 个字符，
// 追加写会得到 9 个字符的串——长度一量就知道是替换还是拼接。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Editors;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>下拉编辑器的验收用例。</summary>
    public class DropdownEditorTests
    {
        private static TestScene NewScene(out DropdownEditor dropdown)
        {
            TestScene scene = new TestScene(new LegTestHost());
            dropdown = new DropdownEditor(new[] { "Alpha", "Beta", "Gamma" });
            scene.Stack.AddAt(dropdown, new SKRect(0f, 0f, 120f, 20f));
            scene.Layout();
            dropdown.PopupService = scene.Handler.Popups;
            return scene;
        }

        [Fact]
        public void Selection_ReplacesTheWholeValue_NotAppends()
        {
            using TestScene scene = NewScene(out DropdownEditor dropdown);
            dropdown.Value = "Alpha";
            List<string> events = new List<string>();
            dropdown.ValueChanged += v => events.Add(v);

            Assert.True(dropdown.OpenPopup());
            Assert.True(scene.Handler.Popups.IsOpen);

            // 弹层矩形 (10,30,70,90)，项高 20：y=50 落在第 1 项
            scene.Handler.OnPointerDown(new PointerPoint(20f, 50f, 96f));

            Assert.Equal("Beta", dropdown.Value);
            Assert.Equal(4, dropdown.Value.Length);      // 追加写会得到 9 个字符
            Assert.Equal(1, dropdown.SelectedIndex);
            Assert.Single(events);
            Assert.Equal("Beta", events[0]);
            Assert.False(scene.Handler.Popups.IsOpen);

            // 反证：再选一次同一个值 → 脏值闸门沉默
            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnPointerDown(new PointerPoint(20f, 50f, 96f));
            Assert.Single(events);
            Assert.Equal("Beta", dropdown.Value);
        }

        [Fact]
        public void Cancel_WritesNothing_WhileSelectingReallyWrites()
        {
            using TestScene scene = NewScene(out DropdownEditor dropdown);
            dropdown.Value = "Alpha";
            List<string> events = new List<string>();
            dropdown.ValueChanged += v => events.Add(v);

            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Escape));

            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.Equal("Alpha", dropdown.Value);
            Assert.Empty(events);

            // 正对照：同样的一次打开，点中某一项就真的写回了
            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnPointerDown(new PointerPoint(20f, 50f, 96f));
            Assert.Equal("Beta", dropdown.Value);
            Assert.Single(events);
        }

        [Fact]
        public void OpeningThroughTheEditor_SendsTheAnchorCellIndexToTheHost()
        {
            using TestScene scene = NewScene(out DropdownEditor dropdown);
            dropdown.OwnerCellIndex = 7;

            // 走真实路径：点在格子上 → 编辑器开弹层 → 请求带锚点下标
            scene.Handler.OnPointerDown(new PointerPoint(20f, 10f, 96f));

            Assert.True(scene.Handler.Popups.IsOpen);
            Assert.NotNull(scene.Host.Popups.LastRequest);
            Assert.Equal(7, scene.Host.Popups.LastRequest.Value.OwnerCellIndex);
            Assert.Equal(dropdown.Items.Count, scene.Host.Popups.LastRequest.Value.Items.Count);   // 候选项也随请求走
        }

        [Fact]
        public void ExternalWrite_IsTreatedAsCommitted_AndRaisesNothing()
        {
            using TestScene scene = NewScene(out DropdownEditor dropdown);
            List<string> events = new List<string>();
            dropdown.ValueChanged += v => events.Add(v);

            dropdown.Value = "Gamma";
            Assert.Equal("Gamma", dropdown.Value);
            Assert.Equal(2, dropdown.SelectedIndex);
            Assert.Empty(events);

            // 反证：同样的值走选中那条路就会发事件——说明上面的沉默不是事件机制坏了
            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnPointerDown(new PointerPoint(20f, 50f, 96f));
            Assert.Single(events);
        }
    }
}
