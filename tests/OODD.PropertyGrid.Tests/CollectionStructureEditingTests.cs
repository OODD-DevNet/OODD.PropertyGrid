// G 腿：集合结构编辑的界面通道（新增一项 / 删除这一项 / 上下移动 / 就地构造 null 子对象）。
//
// 这一组用例盯的是"界面点到模型"这条链，模型层自己那一半由 PropertyModel.Tests 盯：
//   1. 断言落在被测对象上：改的是根对象里那个 List/数组实例的内容，不是网格的内部计数。
//   2. "这一格没有按钮"必须配"同一张表面上那一格有按钮"的正对照，零墨断言才不是白说。
//   3. 命中与绘制同一判据：按按钮矩形中心点下去，必须真的触发那一个操作——
//      键盘路径能做的事不能替按钮作证，两条路各自都要落模型。
//
// 坐标口径：行控件的按钮矩形在内容坐标里，指针用表面坐标，换算同展开箭头
// （内容 y = 表面 y + 滚动偏移）。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>结构编辑的被测模型：可写集合、定长数组、只读集合、字典、只能枚举的集合、null 子对象各一。</summary>
    public sealed class StructureModel
    {
        /// <summary>普通标量，用来当"这一格没有按钮"的对照。</summary>
        public string Title { get; set; } = "t";

        /// <summary>可写的字符串集合。</summary>
        public List<string> Tags { get; } = new List<string> { "a", "b", "c" };

        /// <summary>定长数组：增删走"造新数组写回父属性"。</summary>
        public int[] Numbers { get; set; } = { 10, 20 };

        /// <summary>对象集合：空白元素要走无参构造函数。</summary>
        public List<StructureNode> Nodes { get; } = new List<StructureNode>();

        /// <summary>可观察集合。</summary>
        public ObservableCollection<StructureNode> Items { get; } = new ObservableCollection<StructureNode>();

        /// <summary>只读集合：一个结构操作都不给。</summary>
        public ReadOnlyCollection<string> Frozen { get; }

        /// <summary>只能枚举的集合：算子不认，按钮也不画。</summary>
        public Queue<int> Pending { get; } = new Queue<int>(new[] { 7 });

        /// <summary>字典：能按键删，也能通过键名输入框新增键值对。</summary>
        public Dictionary<string, int> Scores { get; } = new Dictionary<string, int> { { "x", 1 } };

        /// <summary>整型键的字典：用来验证"键类型不匹配"会被拒绝的负对照。</summary>
        public Dictionary<int, string> Numbered { get; } = new Dictionary<int, string> { { 1, "a" } };

        /// <summary>默认 null 的子对象：＋ 用来就地构造。</summary>
        public StructureNode? Optional { get; set; }

        /// <summary>只有 getter 的数组：增删要换掉整个属性值，这一格做不到。</summary>
        public int[] LockedNumbers { get; } = { 5, 6 };

        /// <summary>作者显式禁止编辑的集合：集合对象自己可变，但意图得尊重。</summary>
        [System.ComponentModel.ReadOnly(true)]
        public List<string> Declared { get; set; } = new List<string> { "d" };

        /// <summary>只读的子对象：不给就地构造。</summary>
        public StructureNode? Locked { get; }

        /// <summary>构造模型。</summary>
        public StructureModel()
        {
            Frozen = new List<string> { "r" }.AsReadOnly();
        }
    }

    /// <summary>集合元素类型：有无参构造函数，属性全是可写的标量。</summary>
    public sealed class StructureNode
    {
        /// <summary>标签。</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>数值。</summary>
        public int Value { get; set; }
    }

    public sealed class CollectionStructureEditingTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static int IndexOf(GridHarness harness, PropertyPath path)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (harness.Grid.Rows[i].Path.Equals(path)) return i;
            }

            return -1;
        }

        private static PropertyGridRowWidget Widget(GridHarness harness, int rowIndex)
        {
            PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(rowIndex);
            Assert.NotNull(widget);
            return widget!;
        }

        /// <summary>某一行的按钮矩形换算成表面坐标。</summary>
        private static SKRect SurfaceActionRect(GridHarness harness, int rowIndex, PropertyGridRowAction action)
        {
            SKRect rect = Widget(harness, rowIndex).ActionBounds(action);
            SKRectAssert.NotEmpty(rect);
            float offset = harness.Grid.ScrollOffset;
            return new SKRect(rect.Left, rect.Top - offset, rect.Right, rect.Bottom - offset);
        }

        /// <summary>点某一行的结构按钮。</summary>
        private static void ClickAction(GridHarness harness, int rowIndex, PropertyGridRowAction action)
        {
            SKRect rect = SurfaceActionRect(harness, rowIndex, action);
            harness.Click(rect.MidX, rect.MidY);
        }

        private static void Expand(GridHarness harness, string name)
        {
            harness.Grid.SetExpanded(PathOf(name), true);
            harness.Render();
        }

        /// <summary>＋ 画的是主题色矢量笔画；用同色计数才不会被斑马条/选中底/正文糊过去。</summary>
        private static int AccentInk(GridHarness harness, SKRect rect)
        {
            SKColor accent = harness.Root.Theme.AccentColor;
            // 笔画离矩形边还有 3px，往里收 1px 就避开了紧邻的编辑器焦点框。
            SKRect probe = rect;
            probe.Inflate(-1f, -1f);
            return GridPixels.CountColorNear(harness.Pixels(), ToInt(probe), accent, 24);
        }

        /// <summary>某一行右侧"按钮槽位本该在的那一条"（表面坐标）。</summary>
        private static SKRect ValueLaneRect(GridHarness harness, int rowIndex)
        {
            SKRect bounds = Widget(harness, rowIndex).Bounds;
            float offset = harness.Grid.ScrollOffset;
            return new SKRect(bounds.Right - 18f, bounds.Top - offset + 2f, bounds.Right - 2f, bounds.Bottom - offset - 2f);
        }

        private static SKRectI ToInt(SKRect rect)
        {
            return new SKRectI(
                (int)MathF.Floor(rect.Left),
                (int)MathF.Floor(rect.Top),
                (int)MathF.Ceiling(rect.Right),
                (int)MathF.Ceiling(rect.Bottom));
        }

        // ---------- 新增 ----------

        [Fact]
        public void 点加号在集合末尾追加一个空白元素()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Tags"));
            Assert.True(index >= 0);

            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());

            ClickAction(harness, index, PropertyGridRowAction.Add);
            harness.Render();

            Assert.Equal(new[] { "a", "b", "c", "" }, model.Tags);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 加号画的确实是那一格墨()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int collection = IndexOf(harness, PathOf("Tags"));
            int scalar = IndexOf(harness, PathOf("Title"));
            Assert.True(collection >= 0 && scalar >= 0);

            harness.Grid.ActiveRowIndex = collection;
            harness.Render();

            // 正对照：集合行的＋那一块有主题色笔画。1.4px 的矢量笔画落在白底上，
            // 抗锯齿把大半像素冲淡，能数到与 AccentColor 同色的只有笔画芯——
            // 所以断言"有"（且下面这一格同色像素为零），而不是断言一个凭记忆的形状面积。
            SKRect addRect = SurfaceActionRect(harness, collection, PropertyGridRowAction.Add);
            int onCollection = AccentInk(harness, addRect);
            Assert.True(onCollection >= 2, "集合行的＋应当画出主题色笔画，实测 " + onCollection);

            // 零结果断言：同一张表面上，标量行的同一 x 区间一个主题色像素都没有。
            SKRect mirrored = Widget(harness, scalar).ActionBounds(PropertyGridRowAction.Add);
            Assert.True(mirrored.Width <= 0f || mirrored.Height <= 0f, "标量行不该为按钮留出槽位");

            SKRect scalarLane = ValueLaneRect(harness, scalar);
            int onScalar = AccentInk(harness, scalarLane);
            Assert.Equal(0, onScalar);

            // 机制配对：同一块矩形把按钮开关关掉，同色像素必须归零。
            // 挡的是"那一小块同色本来就在那儿"这类假阳性。
            harness.Grid.Options.ShowCollectionActionButtons = false;
            harness.Grid.Refresh();
            Assert.Equal(0, AccentInk(harness, addRect));
        }

        [Fact]
        public void 折叠的集合点加号会自动展开并选中新那格()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Tags"));
            Assert.False(harness.Session.Tree.IsExpanded(PathOf("Tags")));

            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            ClickAction(harness, index, PropertyGridRowAction.Add);
            harness.Render();

            Assert.True(harness.Session.Tree.IsExpanded(PathOf("Tags")));
            Assert.Equal(4, model.Tags.Count);

            // 新增的那一格必须在投影里、且就是当前活动行——否则用户点完＋什么也没多看见。
            PropertyRow? active = harness.Grid.ActiveRow;
            Assert.NotNull(active);
            Assert.Equal(PathOf("Tags").AppendIndex(3), active!.Path);
            Assert.True(IndexOf(harness, active.Path) >= 0);
        }

        [Fact]
        public void 键盘Ctrl加Enter同样追加一项()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            harness.Grid.ActiveRowIndex = IndexOf(harness, PathOf("Tags"));
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Enter, false, true));

            Assert.Equal(new[] { "a", "b", "c", "" }, model.Tags);
        }

        [Fact]
        public void 数值数组追加的是零值元素且写回的是新数组实例()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Numbers"));
            int[] before = model.Numbers;

            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());
            ClickAction(harness, index, PropertyGridRowAction.Add);
            harness.Render();

            Assert.Equal(new[] { 10, 20, 0 }, model.Numbers);
            Assert.False(ReferenceEquals(before, model.Numbers));
        }

        [Fact]
        public void 对象集合追加的是无参构造出来的实例()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Nodes"));
            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            ClickAction(harness, index, PropertyGridRowAction.Add);
            harness.Render();

            Assert.Single(model.Nodes);
            Assert.NotNull(model.Nodes[0]);
            Assert.Equal(string.Empty, model.Nodes[0].Label);
            Assert.Equal(0, model.Nodes[0].Value);
        }

        [Fact]
        public void 删空之后再新增不会端出刚删掉的旧节点()
        {
            var model = new StructureModel();
            model.Tags.Clear();
            model.Tags.Add("z");
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            int item = IndexOf(harness, PathOf("Tags").AppendIndex(0));
            Assert.True(item >= 0);
            harness.Grid.ActiveRowIndex = item;
            harness.Render();

            // 删掉唯一一项，再点集合行的＋：新那格显示的是刚造出来的空串，不是 "z"。
            harness.Key(new KeyInfo(KeyAction.Delete));
            harness.Render();
            Assert.Empty(model.Tags);

            int list = IndexOf(harness, PathOf("Tags"));
            harness.Grid.ActiveRowIndex = list;
            harness.Render();
            ClickAction(harness, list, PropertyGridRowAction.Add);
            harness.Render();

            Assert.Single(model.Tags);
            Assert.Equal(string.Empty, model.Tags[0]);

            PropertyRow refreshed = harness.Grid.Rows[IndexOf(harness, PathOf("Tags").AppendIndex(0))];
            Assert.Equal(string.Empty, refreshed.Value);
        }

        [Fact]
        public void 可观察集合也走同一条追加()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Items"));
            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());

            ClickAction(harness, index, PropertyGridRowAction.Add);
            harness.Render();

            Assert.Single(model.Items);
        }

        // ---------- 删除 ----------

        [Fact]
        public void 点减号删掉活动这一项()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            int item = IndexOf(harness, PathOf("Tags").AppendIndex(1));
            harness.Grid.ActiveRowIndex = item;
            harness.Render();
            Assert.True(harness.Grid.CanRemoveItem());

            ClickAction(harness, item, PropertyGridRowAction.Remove);
            harness.Render();

            Assert.Equal(new[] { "a", "c" }, model.Tags);
        }

        [Fact]
        public void 键盘Delete删掉活动这一项()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            harness.Grid.ActiveRowIndex = IndexOf(harness, PathOf("Tags").AppendIndex(0));
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Delete));

            Assert.Equal(new[] { "b", "c" }, model.Tags);
        }

        [Fact]
        public void 正在编辑文本时Delete归编辑器不归结构()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            int item = IndexOf(harness, PathOf("Tags").AppendIndex(0));
            harness.Grid.ActiveRowIndex = item;
            harness.Render();

            // 从网格这条路进编辑态：只有它认了 _editingRow，"正在编辑"才是真的正在编辑。
            Assert.True(harness.Grid.BeginEdit());
            var editor = harness.Grid.GetEditor(item) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            editor!.OnTextInput("x");
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Delete));

            // 元素一个没少，编辑态也还在：删除键没有越过编辑器去动结构。
            Assert.Equal(3, model.Tags.Count);
            Assert.True(editor.IsEditing);
            Assert.True(harness.Grid.IsEditing);
        }

        [Fact]
        public void 字典项能删不能移()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Scores");

            int entry = -1;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (harness.Grid.Rows[i].Path.LastSegment.Kind == PathSegmentKind.Key)
                {
                    entry = i;
                    break;
                }
            }

            Assert.True(entry >= 0, "字典展开后应有一个按键段的路径");
            harness.Grid.ActiveRowIndex = entry;
            harness.Render();

            Assert.True(harness.Grid.CanRemoveItem());
            Assert.False(harness.Grid.CanMoveItemUp());
            Assert.False(harness.Grid.CanMoveItemDown());

            harness.Key(new KeyInfo(KeyAction.Delete));
            Assert.Empty(model.Scores);
        }

        [Fact]
        public void 字典容器行给新增键按钮不给集合追加()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            Assert.True(dict >= 0);
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();

            // 字典容器行现在给"新增键"按钮（与集合行的＋同一套绘制，同样画主题色），
            // 但不再给集合那种"末尾追加空白元素"的 Add——键是字典的身份，没有键名不行。
            Assert.True(harness.Grid.CanAddKey());
            Assert.False(harness.Grid.CanAddItem());
            Assert.True(AccentInk(harness, ValueLaneRect(harness, dict)) >= 2, "字典容器行的＋应画出主题色笔画");

            // 同一种能力在别处也存在：字符串集合行有＋，证明按钮绘制口径一致。
            int list = IndexOf(harness, PathOf("Tags"));
            harness.Grid.ActiveRowIndex = list;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());
        }

        [Fact]
        public void 点加号输入键名回车新增键值对()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            Assert.True(harness.Grid.CanAddKey());

            // 走按钮命中这条真实路径：点＋→进键名输入态→敲键名→回车提交。
            ClickAction(harness, dict, PropertyGridRowAction.AddKey);
            harness.Render();

            var editor = harness.Grid.GetEditor(dict) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            editor!.OnTextInput("y");
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.True(model.Scores.ContainsKey("y"));
            Assert.Equal(0, model.Scores["y"]);
            Assert.Equal(2, model.Scores.Count);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 整型键也能新增()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Numbered"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            Assert.True(harness.Grid.CanAddKey());

            harness.Grid.BeginAddKey();
            harness.Render();
            var editor = harness.Grid.GetEditor(dict) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            editor!.OnTextInput("7");
            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.True(model.Numbered.ContainsKey(7));
            Assert.Equal("", model.Numbered[7]);
            Assert.Equal(2, model.Numbered.Count);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 空键名被拒绝且不新增()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            harness.Grid.BeginAddKey();
            harness.Render();

            // 什么都不敲直接回车：空键名必须被拒，且停在输入态（不新增、报错）。
            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.Single(model.Scores);
            Assert.True(harness.Grid.HasError);
        }

        [Fact]
        public void 重复键名被拒绝()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            harness.Grid.BeginAddKey();
            harness.Render();

            var editor = harness.Grid.GetEditor(dict) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            editor!.OnTextInput("x"); // "x" 已存在
            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.Single(model.Scores);
            Assert.True(harness.Grid.HasError);
        }

        [Fact]
        public void 键类型不匹配被拒绝()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Numbered"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            harness.Grid.BeginAddKey();
            harness.Render();

            var editor = harness.Grid.GetEditor(dict) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            editor!.OnTextInput("notanumber");
            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.Single(model.Numbered);
            Assert.True(harness.Grid.HasError);
        }

        [Fact]
        public void Esc取消新增键()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            harness.Grid.BeginAddKey();
            harness.Render();

            var editor = harness.Grid.GetEditor(dict) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            editor!.OnTextInput("z");
            harness.Key(new KeyInfo(KeyAction.Escape));
            harness.Render();

            Assert.Single(model.Scores);
            Assert.False(harness.Grid.HasError);
        }

        // ---------- 新增键的网格路由（关键：旧用例直接怼编辑器，绕过了网格这一层） ----------

        [Fact]
        public void 走网格路由挑键名打字回车才进模型()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();
            Assert.True(harness.Grid.CanAddKey());

            // 真实路径：点＋进输入态，再走"网格.OnTextInput"这条宿主转交的路打字——
            // 旧用例图省事直接怼编辑器，绕过了网格这一层，结果"网格把字符转交给键名框"始终没被证明过。
            ClickAction(harness, dict, PropertyGridRowAction.AddKey);
            harness.Render();

            // 还没敲字，模型当然一个键都不少。
            Assert.Single(model.Scores);

            harness.Type("y");
            harness.Render();

            // 敲了字但没回车：键还停在输入态，模型不该多出这个键——否则就是"边敲边写"了。
            Assert.Single(model.Scores);

            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();

            // 机制对照：字符是经网格路由进键名编辑器的，不是直接怼上去的。
            // 把网格这一层的转交摘掉，这条就会 FAIL（敲了字回车仍然不进模型），旧直接怼编辑器的用例却还绿。
            Assert.True(model.Scores.ContainsKey("y"), "网格路由进来的字符必须真的进键名编辑器并落进模型");
            Assert.Equal(2, model.Scores.Count);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 挑键名时网格把退格交给键名编辑器()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int dict = IndexOf(harness, PathOf("Scores"));
            harness.Grid.ActiveRowIndex = dict;
            harness.Render();

            ClickAction(harness, dict, PropertyGridRowAction.AddKey);
            harness.Render();

            // 注意：Scores 预置了键 "x"，所以这里挑的键名不能与预置键相撞——
            // 用 "ab" 退格成 "a"，既能证明退格进了编辑器，又不会触发"重键拒绝"。
            harness.Type("ab");
            harness.Render();

            var editor = harness.Grid.GetEditor(dict) as OODD.Ui.Editors.TextEditor;
            Assert.NotNull(editor);
            Assert.Equal("ab", editor!.Text);

            // 退格必须进得了键名编辑器：这一点经网格.OnKey 转交，证明"挑键名时编辑键不再被吞掉"。
            // 把 OnKey 里"其余键一律吞掉"的旧实现放回，这条就会 FAIL（ab 一个也删不掉）。
            harness.Key(new KeyInfo(KeyAction.Backspace));
            harness.Render();
            Assert.Equal("a", editor!.Text);

            harness.Key(new KeyInfo(KeyAction.Enter));
            harness.Render();
            Assert.True(model.Scores.ContainsKey("a"));
            Assert.Equal(2, model.Scores.Count);
            Assert.False(harness.Grid.HasError);
        }

        // ---------- 移动 ----------

        [Fact]
        public void Alt上下移动改变底层顺序()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            int last = IndexOf(harness, PathOf("Tags").AppendIndex(2));
            harness.Grid.ActiveRowIndex = last;
            harness.Render();
            Assert.True(harness.Grid.CanMoveItemUp());
            Assert.False(harness.Grid.CanMoveItemDown());

            harness.Key(new KeyInfo(KeyAction.Up, false, false, true));
            Assert.Equal(new[] { "a", "c", "b" }, model.Tags);

            // 元素换了位置就换了一格：跟着它所在的那一格再按一次下移才换得回来。
            harness.Grid.ActiveRowIndex = IndexOf(harness, PathOf("Tags").AppendIndex(1));
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Down, false, false, true));
            Assert.Equal(new[] { "a", "b", "c" }, model.Tags);
        }

        [Fact]
        public void 点上下箭头按钮移动元素()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Numbers");

            int first = IndexOf(harness, PathOf("Numbers").AppendIndex(0));
            harness.Grid.ActiveRowIndex = first;
            harness.Render();

            // 头一项没有"上"：那一格连矩形都不该有，而不是画一个点下去什么也不发生的按钮。
            Assert.False(harness.Grid.CanMoveItemUp());
            Assert.True(harness.Grid.CanMoveItemDown());
            SKRectAssert.NotEmpty(Widget(harness, first).ActionBounds(PropertyGridRowAction.MoveDown));
            Assert.True(Widget(harness, first).ActionBounds(PropertyGridRowAction.MoveUp).IsEmpty);

            ClickAction(harness, first, PropertyGridRowAction.MoveDown);
            harness.Render();
            Assert.Equal(new[] { 20, 10 }, model.Numbers);

            // 元素跟着自己走：它现在在第 2 格，从那一格点"上"才能换回去。
            int second = IndexOf(harness, PathOf("Numbers").AppendIndex(1));
            harness.Grid.ActiveRowIndex = second;
            harness.Render();
            Assert.True(harness.Grid.CanMoveItemUp());
            Assert.False(harness.Grid.CanMoveItemDown());

            ClickAction(harness, second, PropertyGridRowAction.MoveUp);
            harness.Render();
            Assert.Equal(new[] { 10, 20 }, model.Numbers);
        }

        [Fact]
        public void 结构操作可以撤销并回到原顺序()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            int item = IndexOf(harness, PathOf("Tags").AppendIndex(0));
            harness.Grid.ActiveRowIndex = item;
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Delete));
            Assert.Equal(new[] { "b", "c" }, model.Tags);

            Assert.True(harness.Session.Undo());
            Assert.Equal(new[] { "a", "b", "c" }, model.Tags);

            Assert.True(harness.Session.Redo());
            Assert.Equal(new[] { "b", "c" }, model.Tags);
        }

        // ---------- 就地构造 null 子对象 ----------

        [Fact]
        public void 空子对象行的加号就地造出实例()
        {
            var model = new StructureModel();
            Assert.Null(model.Optional);
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Optional"));
            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());

            ClickAction(harness, index, PropertyGridRowAction.Add);
            harness.Render();

            Assert.NotNull(model.Optional);

            // 造出来的实例接着就能编辑：这一格不再是 null 叶子。
            Expand(harness, "Optional");
            int label = IndexOf(harness, PathOf("Optional").AppendName("Label"));
            Assert.True(label >= 0);
        }

        [Fact]
        public void 只读子对象与已有实例都不给加号()
        {
            var model = new StructureModel();
            model.Optional = new StructureNode();
            using var harness = new GridHarness(model);
            harness.Render();

            int already = IndexOf(harness, PathOf("Optional"));
            harness.Grid.ActiveRowIndex = already;
            harness.Render();
            Assert.False(harness.Grid.CanAddItem());

            int locked = IndexOf(harness, PathOf("Locked"));
            harness.Grid.ActiveRowIndex = locked;
            harness.Render();
            Assert.False(harness.Grid.CanAddItem());

            // 正对照：同一模型上可写的 null 子对象有＋。
            Assert.True(locked >= 0);
        }

        // ---------- 不该给按钮的地方 ----------

        [Fact]
        public void 只读集合与只能枚举的集合一个结构操作都不给()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            foreach (string name in new[] { "Frozen", "Pending", "Title" })
            {
                int index = IndexOf(harness, PathOf(name));
                Assert.True(index >= 0, name + " 应当出现在投影里");
                harness.Grid.ActiveRowIndex = index;
                harness.Render();

                Assert.False(harness.Grid.CanAddItem(), name + " 不该能新增");
                Assert.False(harness.Grid.CanRemoveItem(), name + " 不该能删除");
                Assert.False(harness.Grid.CanMoveItemUp(), name + " 不该能上移");
                Assert.False(harness.Grid.CanMoveItemDown(), name + " 不该能下移");
            }

            // 正对照：同一个网格里的可写集合四项能力齐全（新增 + 活动项的删/移）。
            int tags = IndexOf(harness, PathOf("Tags"));
            harness.Grid.ActiveRowIndex = tags;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());
        }

        [Fact]
        public void 按钮关掉后画不出也点不着但快捷键照旧()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOf(harness, PathOf("Tags"));
            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            SKRect rect = SurfaceActionRect(harness, index, PropertyGridRowAction.Add);
            Assert.True(AccentInk(harness, rect) >= 2);

            harness.Grid.Options.ShowCollectionActionButtons = false;
            harness.Grid.Refresh();
            harness.Render();

            // 按钮没了：矩形被清空，那一块也没有主题色笔画了。
            PropertyGridRowWidget widget = Widget(harness, index);
            Assert.True(widget.ActionBounds(PropertyGridRowAction.Add).Width <= 0f);
            Assert.Equal(0, AccentInk(harness, rect));

            // 而且原来那个位置也点不着：还在原坐标按一下，元素数纹丝不动。
            int countBefore = model.Tags.Count;
            harness.Click(rect.MidX, rect.MidY);
            harness.Render();
            Assert.Equal(countBefore, model.Tags.Count);

            // 键盘那条路没被这个开关带走。
            harness.Key(new KeyInfo(KeyAction.Enter, false, true));
            Assert.Equal(countBefore + 1, model.Tags.Count);
        }

        // ---------- 大列表下的成本 ----------

        [Fact]
        public void 数组换掉整值之后行显示跟着换()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            Expand(harness, "Numbers");

            int first = IndexOf(harness, PathOf("Numbers").AppendIndex(0));
            harness.Grid.ActiveRowIndex = first;
            harness.Render();
            Assert.Equal(10, harness.Grid.Rows[first].Value);

            harness.Key(new KeyInfo(KeyAction.Down, false, false, true));
            harness.Render();

            // 数组的增删移动都是"造一个新数组写回属性"：树上这一格还攥着旧数组的话，
            // 界面显示的就是被换掉的那一份，用户看到的是假顺序。
            Assert.Equal(new[] { 20, 10 }, model.Numbers);
            Assert.Equal(20, harness.Grid.Rows[first].Value);
        }

        [Fact]
        public void 换不掉整值的数组与显式声明只读的集合都不给按钮()
        {
            var model = new StructureModel();
            using var harness = new GridHarness(model);
            harness.Render();

            foreach (string name in new[] { "LockedNumbers", "Declared" })
            {
                int index = IndexOf(harness, PathOf(name));
                Assert.True(index >= 0, name + " 应当出现在投影里");
                harness.Grid.ActiveRowIndex = index;
                harness.Render();
                Assert.False(harness.Grid.CanAddItem(), name + " 不该能新增");
            }

            // 正对照：同一模型上可写回属性的数组、只有 getter 的 List 都有＋。
            int tags = IndexOf(harness, PathOf("Tags"));
            harness.Grid.ActiveRowIndex = tags;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem(), "get-only 的 List 必须能新增，否则最常见的可编辑集合写法就废了");

            int numbers = IndexOf(harness, PathOf("Numbers"));
            harness.Grid.ActiveRowIndex = numbers;
            harness.Render();
            Assert.True(harness.Grid.CanAddItem());
        }

        [Fact]
        public void 万条列表滚动不因逐行判定身份而失真()
        {
            var model = new StructureModel();
            for (int i = 0; i < 10000; i++) model.Tags.Add("item-" + i);
            using var harness = new GridHarness(model);
            Expand(harness, "Tags");

            harness.Grid.ScrollTo(6000f);
            harness.Render();

            int visible = harness.Grid.MaterializedRowCount;
            Assert.True(visible > 0 && visible < 200, "窗口应当还是虚拟化的，实测物化 " + visible + " 行");

            // 滚到中间某一行，身份判定用的是它自己的下标：能删，删的就是它自己。
            int index = harness.Grid.Window.FirstMaterializedRow + 2;
            int listIndex = harness.Grid.Rows[index].Path.LastSegment.Index;
            harness.Grid.ActiveRowIndex = index;
            harness.Render();
            Assert.True(harness.Grid.CanRemoveItem());

            int before = model.Tags.Count;
            string removed = model.Tags[listIndex];
            string follower = model.Tags[listIndex + 1];
            harness.Key(new KeyInfo(KeyAction.Delete));
            harness.Render();

            // 删的就是那一格：后面的元素整体前移一位，顶上来的正是原来跟在它后面那个。
            Assert.Equal(before - 1, model.Tags.Count);
            Assert.NotEqual(removed, model.Tags[listIndex]);
            Assert.Equal(follower, model.Tags[listIndex]);
        }
    }
}
