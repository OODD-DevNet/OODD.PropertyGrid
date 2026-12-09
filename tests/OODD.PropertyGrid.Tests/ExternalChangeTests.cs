// G 腿：并发修改提示。
//
// 现状缺口：外部改「正在编辑的那一行」时，RefreshRowValue 刻意跳过编辑行
// （保住用户正在打的字），但全程没有任何提示——用户回车提交就静默覆盖了外部值。
// 更糟的相邻缺陷：这种场景下按 Esc 取消，编辑器回滚到「编辑开始前」的旧快照，
// 而模型已经是外部新值，屏幕与模型分家。
//
// 本批两件事：
//   1. 编辑行被外部改值 → 状态面板出冲突提示（含属性名与外部新值），用户文本不被抢改；
//      提交语义不变（用户显式提交赢），提交/取消后提示清除。
//   2. Esc 取消后把这一格拉回模型真值（屏幕/模型同源）。
//
// 自有写回的回波不能误报成冲突：通知是合流延迟的，写回旗标挡不住，
// 用「网格最后一次成功写入的路径+值」与通知值比对来抑制。
//
// 边界（诚实记录）：外部改值检测依赖 INotifyPropertyChanged。普通 POCO 不发通知，
// 网格无从得知外部改值——那条路不在本批范围，用例一律用可观察模型。

using System;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class ExternalChangeTests
    {
        private static readonly PropertyPath ChildPath = PropertyPath.Root.AppendName("Child");
        private static readonly PropertyPath ChildTextPath = ChildPath.AppendName("Text");

        private static int IndexOfPath(GridHarness harness, PropertyPath path)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].Path.Equals(path)) return i;
            }

            return -1;
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        /// <summary>展开 Child，进 Child.Text 编辑态，全选后打上用户文本。返回编辑器。</summary>
        private static TextEditor BeginChildTextEdit(GridHarness harness, string userText)
        {
            harness.Grid.SetExpanded(ChildPath, true);
            harness.Render();

            int index = IndexOfPath(harness, ChildTextPath);
            Assert.True(index >= 0, "取证前提：Child.Text 行必须可见");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            Assert.True(harness.Grid.BeginEdit(), "取证前提：Child.Text 必须能进编辑态");

            var editor = (TextEditor)harness.Grid.GetEditor(index)!;
            editor.Cell.SelectAll();
            harness.Type(userText);
            Assert.True(editor.IsEditing, "取证前提：编辑器已在编辑态");
            return editor;
        }

        [Fact]
        public void 编辑中外部改值_状态面板出冲突提示_用户文本不被抢改()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            var editor = BeginChildTextEdit(harness, "user");
            Assert.False(harness.Grid.HasError, "取证前提：外部改值之前不该有错误");

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();

            Assert.True(harness.Grid.HasError, "编辑行被外部改值，必须出冲突提示");
            Assert.Contains("外部", harness.Grid.StatusText);
            Assert.Contains("Text", harness.Grid.StatusText);
            Assert.Contains("external", harness.Grid.StatusText);
            Assert.Equal("user", editor.Text);
            Assert.True(editor.IsEditing, "提示归提示，用户正在打的字不能被抢改");
        }

        [Fact]
        public void 冲突提示后回车提交_用户值覆盖外部值_提示清除()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            var editor = BeginChildTextEdit(harness, "user");

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();
            Assert.True(harness.Grid.HasError, "取证前提：提交前冲突提示必须在");

            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.Equal("user", model.Child.Text);
            Assert.False(harness.Grid.HasError, "提交成功后提示必须清除");
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void 冲突提示后Esc取消_编辑器显示外部新值而非旧快照_提示清除()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            var editor = BeginChildTextEdit(harness, "user");
            Assert.Equal("child", model.Child.Text);

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();
            Assert.True(harness.Grid.HasError, "取证前提：取消前冲突提示必须在");

            harness.Key(new KeyInfo(KeyAction.Escape));
            harness.Render();

            // 取消＝回到模型真值。未修树上这里会停在编辑前的 "child"（屏幕/模型分家）。
            Assert.Equal("external", editor.Text);
            Assert.Equal("external", model.Child.Text);
            Assert.False(harness.Grid.HasError, "取消后提示必须清除");
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void 冲突提示后调用公开CancelEdit_编辑器显示外部新值_提示清除()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            var editor = BeginChildTextEdit(harness, "user");

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();
            Assert.True(harness.Grid.HasError, "取证前提：取消前冲突提示必须在");

            Assert.True(harness.Grid.CancelEdit(), "公开取消口必须真的退出编辑态");
            harness.Render();

            Assert.Equal("external", editor.Text);
            Assert.Equal("external", model.Child.Text);
            Assert.False(harness.Grid.HasError, "公开取消口与 Esc 同口径：取消后提示清除");
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void 正常编辑提交无外部改_全程不误报冲突()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            var editor = BeginChildTextEdit(harness, "user");

            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Grid.DrainNotifications();
            harness.Render();

            Assert.Equal("user", model.Child.Text);
            Assert.False(harness.Grid.HasError, "自有写回的回波不能被误报成外部冲突");
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void 外部改非编辑行_那一行刷新且无冲突提示()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(ChildPath, true);
            harness.Render();

            // 编辑「名称」（另一个行），外部改的是 Child.Text。
            int nameIndex = IndexOfDisplayName(harness, "名称");
            harness.Grid.ActiveRowIndex = nameIndex;
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Enter));
            var nameEditor = (TextEditor)harness.Grid.GetEditor(nameIndex)!;
            nameEditor.Cell.SelectAll();
            harness.Type("user");

            var childEditor = (TextEditor)harness.Grid.GetEditor(ChildTextPath)!;
            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();

            Assert.Equal("external", childEditor.Text);
            Assert.False(harness.Grid.HasError, "改的不是编辑行，不该出冲突提示");
            Assert.Equal("user", nameEditor.Text);
            Assert.True(nameEditor.IsEditing);
        }

        [Fact]
        public void 冲突提示后点另一格_失焦提交用户值赢_提示清除()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            var editor = BeginChildTextEdit(harness, "user");

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();
            Assert.True(harness.Grid.HasError, "取证前提：点走前冲突提示必须在");

            int nameIndex = IndexOfDisplayName(harness, "名称");
            PropertyGridRowWidget? row = harness.Grid.RowWidgetAt(nameIndex);
            Assert.NotNull(row);
            harness.Click(row!.Bounds.MidX, row.Bounds.MidY);
            harness.Render();

            Assert.Equal("user", model.Child.Text);
            Assert.False(harness.Grid.HasError, "失焦提交成功后提示必须清除");
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void 换根对象后冲突旗标复位()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            BeginChildTextEdit(harness, "user");

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();
            Assert.True(harness.Grid.HasError, "取证前提：换根前冲突提示必须在");

            harness.Grid.SetRoot(new SampleModel());
            harness.Render();

            Assert.False(harness.Grid.HasError, "换根之后旧模型的冲突提示不能残留");
            Assert.False(harness.Grid.IsEditing);
        }

        [Fact]
        public void 未在编辑时外部改值_无冲突提示()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Grid.SetExpanded(ChildPath, true);
            harness.Render();
            var editor = (TextEditor)harness.Grid.GetEditor(ChildTextPath)!;

            model.Child.Text = "external";
            harness.Grid.DrainNotifications();
            harness.Render();

            Assert.Equal("external", editor.Text);
            Assert.False(harness.Grid.HasError, "没在编辑就没有冲突，不该出提示");
        }
    }
}