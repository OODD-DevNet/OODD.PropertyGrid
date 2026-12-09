// 多态项类型选择器的模型腿用例：抽象/接口元素类型的"＋"要有候选可造。
//
// 两条判据贯穿：
//   1. 同源：CanCreateItemValue（＋画不画）与 GetCreatableItemTypes（弹层给什么）
//      必须出自同一份候选计算——分家的表现是"点下去只报错的按钮"。
//   2. 登记当场验：登记进来一条造不出空白值的候选，就等于埋了一个
//      "点下去只会报错的按钮"，必须在登记时抛，不能等用户点了才失败。

using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>多态集合的抽象元素类型。</summary>
    public abstract class ShapeBase
    {
        /// <summary>标签。</summary>
        public string Label { get; set; } = string.Empty;
    }

    /// <summary>圆：多态候选之一。</summary>
    public sealed class CircleItem : ShapeBase
    {
        /// <summary>半径。</summary>
        public int Radius { get; set; }
    }

    /// <summary>矩形：多态候选之二。</summary>
    public sealed class RectItem : ShapeBase
    {
        /// <summary>宽。</summary>
        public int Width { get; set; }

        /// <summary>高。</summary>
        public int Height { get; set; }
    }

    /// <summary>没有无参构造的候选：登记必须当场拒收。</summary>
    public sealed class NoCtorItem : ShapeBase
    {
        /// <summary>构造。</summary>
        /// <param name="seed">随便一个参数。</param>
        public NoCtorItem(int seed)
        {
            Label = seed.ToString();
        }
    }

    /// <summary>被测根对象。</summary>
    public sealed class PolyRoot
    {
        /// <summary>抽象元素类型的集合。</summary>
        public List<ShapeBase> Shapes { get; set; } = new List<ShapeBase>();

        /// <summary>具体元素类型的集合，作对照。</summary>
        public List<CircleItem> Circles { get; set; } = new List<CircleItem>();
    }

    /// <summary>多态项的候选目录与指定类型插入。</summary>
    public sealed class PolymorphicItemTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        [Fact]
        public void 未登记的抽象元素集合没有候选也不给新增()
        {
            var session = new PropertyModelSession(new PolyRoot());

            Assert.Empty(session.GetCreatableItemTypes(PathOf("Shapes")));
            Assert.False(session.CanCreateItemValue(PathOf("Shapes")));
        }

        [Fact]
        public void 具体元素类型单候选就是元素类型本身()
        {
            var session = new PropertyModelSession(new PolyRoot());
            PropertyPath circles = PathOf("Circles");

            IReadOnlyList<Type> candidates = session.GetCreatableItemTypes(circles);
            Assert.Single(candidates);
            Assert.Equal(typeof(CircleItem), candidates[0]);
            Assert.True(session.CanCreateItemValue(circles));
        }

        [Fact]
        public void 登记后抽象元素按登记顺序给候选()
        {
            var options = new PropertyModelOptions();
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(CircleItem), typeof(RectItem));
            var session = new PropertyModelSession(new PolyRoot(), options);

            IReadOnlyList<Type> candidates = session.GetCreatableItemTypes(PathOf("Shapes"));

            Assert.Equal(2, candidates.Count);
            Assert.Equal(typeof(CircleItem), candidates[0]);
            Assert.Equal(typeof(RectItem), candidates[1]);
            // 同源判据：＋按钮的开关与候选表出自同一份计算。
            Assert.True(session.CanCreateItemValue(PathOf("Shapes")));
        }

        [Fact]
        public void 重复登记整表替换()
        {
            var options = new PropertyModelOptions();
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(CircleItem));
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(RectItem));
            var session = new PropertyModelSession(new PolyRoot(), options);

            IReadOnlyList<Type> candidates = session.GetCreatableItemTypes(PathOf("Shapes"));

            Assert.Single(candidates);
            Assert.Equal(typeof(RectItem), candidates[0]);
        }

        [Fact]
        public void 指定类型插入造出该类型的元素()
        {
            var root = new PolyRoot();
            var options = new PropertyModelOptions();
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(CircleItem), typeof(RectItem));
            var session = new PropertyModelSession(root, options);
            PropertyPath shapes = PathOf("Shapes");

            Assert.True(session.InsertItemOfType(shapes, 0, typeof(RectItem)));

            Assert.Single(root.Shapes);
            Assert.IsType<RectItem>(root.Shapes[0]);
        }

        [Fact]
        public void 候选表外的类型拒绝插入()
        {
            var root = new PolyRoot();
            var options = new PropertyModelOptions();
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(CircleItem));
            var session = new PropertyModelSession(root, options);
            PropertyPath shapes = PathOf("Shapes");

            Assert.False(session.InsertItemOfType(shapes, 0, typeof(RectItem)));
            Assert.NotNull(session.LastError);
            Assert.Empty(root.Shapes);
        }

        [Fact]
        public void 插入位置越界拒绝()
        {
            var root = new PolyRoot();
            var options = new PropertyModelOptions();
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(CircleItem));
            var session = new PropertyModelSession(root, options);
            PropertyPath shapes = PathOf("Shapes");

            Assert.False(session.InsertItemOfType(shapes, 5, typeof(CircleItem)));
            Assert.NotNull(session.LastError);
            Assert.Empty(root.Shapes);
        }

        [Fact]
        public void 造不出空白值的候选登记当场拒收()
        {
            var options = new PropertyModelOptions();

            Assert.Throws<ArgumentException>(
                () => options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(NoCtorItem)));
        }

        [Fact]
        public void 不能赋给元素类型的候选登记当场拒收()
        {
            var options = new PropertyModelOptions();

            // string 与抽象基类没有任何赋值关系。
            Assert.Throws<ArgumentException>(
                () => options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(string)));
            // 基类自己也是抽象的，造不出来。
            Assert.Throws<ArgumentException>(
                () => options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(ShapeBase)));
        }

        [Fact]
        public void 插入的多态项可以撤销()
        {
            var root = new PolyRoot();
            var options = new PropertyModelOptions();
            options.RegisterCreatableItemTypes(typeof(ShapeBase), typeof(RectItem));
            var session = new PropertyModelSession(root, options);
            PropertyPath shapes = PathOf("Shapes");

            Assert.True(session.InsertItemOfType(shapes, 0, typeof(RectItem)));
            Assert.Single(root.Shapes);

            Assert.True(session.Undo());
            Assert.Empty(root.Shapes);
        }

        [Fact]
        public void 具体元素集合用候选自插与空白插入等价()
        {
            var root = new PolyRoot();
            var session = new PropertyModelSession(root);
            PropertyPath circles = PathOf("Circles");

            // 网格单候选路径走的 InsertItemOfType(candidates[0])，行为必须与旧 InsertBlankItem 一致。
            Assert.True(session.InsertItemOfType(circles, 0, typeof(CircleItem)));
            Assert.IsType<CircleItem>(root.Circles[0]);
            Assert.Equal(0, root.Circles[0].Radius);
        }
    }
}
