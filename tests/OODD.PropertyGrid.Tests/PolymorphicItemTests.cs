// G 腿：多态项类型选择器（元素类型是抽象类/接口的集合，＋点下去先挑类型再造元素）。
//
// 模型层那一半（候选目录、指定类型插入）由 PropertyModel.Tests 盯；
// 这里盯"界面点到弹层再到模型"这条链：
//   1. 未登记的抽象集合不给＋（与"画一个点下去只会报错的按钮"的红线同一回事）。
//   2. 多候选必弹层、模型在选型前一个字都不动——＋不能替用户猜类型。
//   3. 挑型态是模态的：弹层开着时键盘（Delete/字母）不许在背后改集合。
//   4. 单候选不弹层直接插——具体元素类型集合的老行为必须原样保留。
//
// 坐标口径同集合结构编辑用例：按钮矩形在内容坐标，指针用表面坐标。

using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class PolymorphicItemTests
    {
        /// <summary>按显示名找行下标。</summary>
        private static int RowIndexOf(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        private static PropertyGridRowWidget Widget(GridHarness harness, int rowIndex)
        {
            PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(rowIndex);
            Assert.NotNull(widget);
            return widget!;
        }

        /// <summary>按按钮矩形中心点下去（内容坐标换算成表面坐标）。</summary>
        private static void ClickAdd(GridHarness harness, int rowIndex)
        {
            SKRect rect = Widget(harness, rowIndex).ActionBounds(PropertyGridRowAction.Add);
            Assert.False(rect.IsEmpty, "这一行应当画着＋按钮");
            float offset = harness.Grid.ScrollOffset;
            harness.Click(rect.MidX, rect.MidY - offset);
        }

        /// <summary>构造登记了两个候选的测试台。</summary>
        private static GridHarness CreateHarness(PolyModel model, bool registerBoth)
        {
            var options = new PropertyModelOptions();
            if (registerBoth)
            {
                options.RegisterCreatableItemTypes(typeof(GridShape), typeof(GridCircle), typeof(GridRect));
            }

            return new GridHarness(model, options);
        }

        [Fact]
        public void 未登记的抽象元素集合没有新增按钮()
        {
            using var harness = CreateHarness(new PolyModel(), registerBoth: false);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            Assert.True(shapes >= 0);

            Assert.True(Widget(harness, shapes).ActionBounds(PropertyGridRowAction.Add).IsEmpty);
            Assert.False(harness.Session.CanCreateItemValue(PropertyPath.Root.AppendName("Shapes")));

            // 正对照：同一张表面上具体元素类型的集合有＋。
            int circles = RowIndexOf(harness, "圆们");
            Assert.False(Widget(harness, circles).ActionBounds(PropertyGridRowAction.Add).IsEmpty);
        }

        [Fact]
        public void 登记后点击新增弹出候选且模型先不动()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            harness.Render();

            Assert.True(harness.Events.Popups.IsOpen);
            var content = harness.Events.Popups.Content!;
            Assert.Equal(new[] { "GridCircle", "GridRect" }, content.Items);
            // 选型之前模型一个字都不动：＋不能替用户猜类型。
            Assert.Empty(model.Shapes);
        }

        [Fact]
        public void 选第一个候选插入圆并收层选中新行()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            harness.Render();

            var content = harness.Events.Popups.Content!;
            SKRect surface = content.SurfaceBounds;
            harness.Click(surface.Left + 20f, surface.Top + content.ItemHeight * 0.5f);
            harness.Render();

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.Single(model.Shapes);
            Assert.IsType<GridCircle>(model.Shapes[0]);

            // 新行被自动选中并物化（与＋按钮同一条收尾）。
            PropertyPath expected = PropertyPath.Root.AppendName("Shapes").AppendIndex(0);
            int active = harness.Grid.ActiveRowIndex;
            Assert.True(active >= 0);
            Assert.Equal(expected, harness.Grid.Rows[active].Path);
            Assert.NotNull(harness.Grid.RowWidgetAt(active));
        }

        [Fact]
        public void 选第二个候选插入矩形()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            harness.Render();

            var content = harness.Events.Popups.Content!;
            SKRect surface = content.SurfaceBounds;
            harness.Click(surface.Left + 20f, surface.Top + content.ItemHeight * 1.5f);
            harness.Render();

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.Single(model.Shapes);
            Assert.IsType<GridRect>(model.Shapes[0]);
        }

        [Fact]
        public void 点外面收层不写模型()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            Assert.True(harness.Events.Popups.IsOpen);

            harness.Click(210f, 300f);
            harness.Render();

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.Empty(model.Shapes);
        }

        [Fact]
        public void Esc收层不写模型()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            Assert.True(harness.Events.Popups.IsOpen);

            harness.Key(new KeyInfo(KeyAction.Escape));
            harness.Render();

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.Empty(model.Shapes);
        }

        [Fact]
        public void 挑型态期间Delete不许删集合行()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            Assert.True(harness.Events.Popups.IsOpen);

            // 弹层是模态的：Delete 不能在用户看不见的地方删掉集合行本身。
            harness.Key(new KeyInfo(KeyAction.Delete));
            harness.Render();

            Assert.True(harness.Events.Popups.IsOpen);
            Assert.Empty(model.Shapes);
            Assert.True(harness.Grid.Rows[shapes].DisplayName == "形状");
        }

        [Fact]
        public void 挑型态期间字母不落进行导航()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            harness.Grid.ActiveRowIndex = shapes;
            harness.Render();
            ClickAdd(harness, shapes);
            Assert.True(harness.Events.Popups.IsOpen);

            // 空格在文本输入那条路上：没有守卫的话会翻转弹层底下活动行的复选框。
            harness.Type(" ");
            harness.Render();

            Assert.True(harness.Events.Popups.IsOpen);
            Assert.Empty(model.Shapes);
        }

        [Fact]
        public void Ctrl加Enter也走类型选择()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            harness.Grid.ActiveRowIndex = shapes;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Enter, control: true));
            harness.Render();

            Assert.True(harness.Events.Popups.IsOpen);
            Assert.Empty(model.Shapes);

            var content = harness.Events.Popups.Content!;
            SKRect surface = content.SurfaceBounds;
            harness.Click(surface.Left + 20f, surface.Top + content.ItemHeight * 0.5f);
            Assert.Single(model.Shapes);
        }

        [Fact]
        public void 换根对象后网格登记的候选还在()
        {
            using var harness = new GridHarness(new PolyModel());
            harness.Grid.RegisterCreatableItemTypes(typeof(GridShape), typeof(GridCircle), typeof(GridRect));
            harness.Render();

            // SetRoot 重建会话：网格上声明过的候选必须重放进新会话，否则换个根对象＋就消失了。
            harness.Grid.SetRoot(new PolyModel());
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            Assert.False(Widget(harness, shapes).ActionBounds(PropertyGridRowAction.Add).IsEmpty);

            ClickAdd(harness, shapes);
            Assert.True(harness.Events.Popups.IsOpen);

            var content = harness.Events.Popups.Content!;
            Assert.Equal(new[] { "GridCircle", "GridRect" }, content.Items);
        }

        [Fact]
        public void 单候选不弹层直接追加()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: false);
            harness.Render();

            // 具体元素类型的集合：老行为，点击即追加，不弹任何层。
            int circles = RowIndexOf(harness, "圆们");
            ClickAdd(harness, circles);
            harness.Render();

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.Single(model.Circles);
            Assert.Equal(0, model.Circles[0].Radius);
        }

        [Fact]
        public void 插进去的多态项可以撤销()
        {
            var model = new PolyModel();
            using var harness = CreateHarness(model, registerBoth: true);
            harness.Render();

            int shapes = RowIndexOf(harness, "形状");
            ClickAdd(harness, shapes);
            var content = harness.Events.Popups.Content!;
            SKRect surface = content.SurfaceBounds;
            harness.Click(surface.Left + 20f, surface.Top + content.ItemHeight * 1.5f);
            Assert.Single(model.Shapes);

            Assert.True(harness.Grid.Undo());
            Assert.Empty(model.Shapes);
        }
    }
}
