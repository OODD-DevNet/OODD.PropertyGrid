using System;
using System.Collections.Generic;
using System.Drawing;
using OODD.PropertyModel;

namespace OODD.PropertyGrid.Samples
{
    /// <summary>
    /// 一个刻意做得"又深又乱"的对象图，专门用来逼属性网格递归展开。
    ///
    /// 这里面**没有任何处理对象的代码**——只有数据。所有的展开、编辑、写回、撤销
    /// 全部由属性网格库完成；demo 只负责把这个对象交给网格。
    ///
    /// 覆盖到的复杂度（全部由库自动处理，demo 不写一行递归/反射/遍历）：
    ///   - 普通 POCO 属性（字符串 / 数值 / 枚举 / 布尔 / 可空类型）
    ///   - 多字段值类型：Point / Size / Rectangle / PointF / IntRange（专用编辑器）
    ///   - 列表套列表套数组：<see cref="Matrix"/> = List&lt;List&lt;double[]&gt;&gt;
    ///   - 异构列表：<see cref="Mixed"/> = List&lt;object&gt;（int / string / 对象 / 数组 / 列表 混在一起）
    ///   - 字典套列表：<see cref="Tagged"/> = Dictionary&lt;string, List&lt;Leaf&gt;&gt;
    ///   - 队列 / 栈 / 集合 / 链表 / 有序集（它们不是 IList，库按枚举逐个展开）：
    ///       <see cref="NodeQueue"/> / <see cref="NodeStack"/> / <see cref="NodeSet"/> /
    ///       <see cref="NodeChain"/> / <see cref="SortedLeaves"/>
    ///   - 对象套对象套对象：<see cref="Root"/> → <see cref="SubNode.Items"/> →
    ///       <see cref="Wrapper.Numbers"/>（队列）→ <see cref="Leaf"/> —— 用户要的那条
    ///       "list 套 list 套 array 套 对象 套 list 套 队列" 链都在这里以更乱的形式重演。
    /// </summary>
    public sealed class ComplexLabyrinth
    {
        public ComplexLabyrinth()
        {
            Title = "极复杂嵌套迷宫（库自动递归展开，demo 不写处理代码）";
            Version = 42;

            // list 套 list 套 array
            Matrix = new List<List<double[]>>
            {
                new List<double[]> { new[] { 1.1, 2.2, 3.3 }, new[] { 4.4, 5.5 } },
                new List<double[]> { new[] { 6.6 }, new[] { 7.7, 8.8, 9.9, 10.1 } },
                new List<double[]>(),
            };

            // 异构列表：值类型、字符串、对象、数组、列表 混在一起
            Mixed = new List<object>
            {
                123,
                "一段文本",
                true,
                3.14159,
                new Leaf { Id = 1, Label = "混合里的对象", Value = 9.9, Range = new IntRange(0, 10) },
                new[] { 11, 22, 33 },
                new List<object> { "嵌套列表项一", "嵌套列表项二", 777 },
                new PointF(3.5f, 4.5f),
            };

            // 字典套列表
            Tagged = new Dictionary<string, List<Leaf>>
            {
                ["组A"] = new List<Leaf>
                {
                    new Leaf { Id = 1, Label = "A-1", Value = 1.0, Range = new IntRange(0, 100) },
                    new Leaf { Id = 2, Label = "A-2", Value = 2.0, Range = new IntRange(10, 20) },
                },
                ["组B"] = new List<Leaf>
                {
                    new Leaf { Id = 3, Label = "B-1", Value = 3.0 },
                },
            };

            // 队列 / 栈 / 集合 / 链表 / 有序集（元素都是引用类型，可编辑其属性）
            NodeQueue = new Queue<Leaf>(new[]
            {
                new Leaf { Id = 10, Label = "队首", Value = 10.0 },
                new Leaf { Id = 11, Label = "队中", Value = 11.0 },
                new Leaf { Id = 12, Label = "队尾", Value = 12.0 },
            });
            NodeStack = new Stack<Leaf>(new[]
            {
                new Leaf { Id = 20, Label = "栈底", Value = 20.0 },
                new Leaf { Id = 21, Label = "栈顶", Value = 21.0 },
            });
            NodeSet = new HashSet<Leaf>(new[]
            {
                new Leaf { Id = 30, Label = "集合项一", Value = 30.0 },
                new Leaf { Id = 31, Label = "集合项二", Value = 31.0 },
            });
            NodeChain = new LinkedList<Leaf>(new[]
            {
                new Leaf { Id = 40, Label = "链头", Value = 40.0 },
                new Leaf { Id = 41, Label = "链中", Value = 41.0 },
                new Leaf { Id = 42, Label = "链尾", Value = 42.0 },
            });
            SortedLeaves = new SortedSet<Leaf>(new LeafComparer())
            {
                new Leaf { Id = 50, Label = "有序一", Value = 50.0 },
                new Leaf { Id = 51, Label = "有序二", Value = 51.0 },
            };

            // 对象 套 列表 套 对象 套 队列 —— 用户描述的那条链
            Root = new SubNode
            {
                Name = "根子节点",
                Depth = 3,
                Detail = new SubDetail
                {
                    Offset = new PointF(1.5f, 2.5f),
                    Bounds = new Rectangle(0, 0, 100, 50),
                    Values = new List<int> { 100, 200, 300 },
                },
                Items = new List<Wrapper>
                {
                    new Wrapper
                    {
                        Tag = "包装一",
                        Bounds = new Rectangle(0, 0, 10, 10),
                        Payload = new Leaf { Id = 100, Label = "包装里的对象", Value = 100.0 },
                        Numbers = new Queue<Leaf>(new[]
                        {
                            new Leaf { Id = 101, Label = "队列元素一", Value = 1.1 },
                            new Leaf { Id = 102, Label = "队列元素二", Value = 2.2 },
                        }),
                        Points = new Stack<Leaf>(new[]
                        {
                            new Leaf { Id = 103, Label = "栈元素一", Value = 3.3 },
                        }),
                    },
                    new Wrapper
                    {
                        Tag = "包装二",
                        Bounds = new Rectangle(5, 5, 20, 20),
                        Payload = new[] { "字符串数组一", "字符串数组二" },
                        Numbers = new Queue<Leaf>(),
                        Points = new Stack<Leaf>(),
                    },
                },
            };

            // 常规子对象（DeviceModel 风格），证明库也照常处理普通对象
            Device = new DeviceModel();
        }

        public string Title { get; set; }

        public int Version { get; set; }

        /// <summary>list 套 list 套 array：List&lt;List&lt;double[]&gt;&gt;。</summary>
        public List<List<double[]>> Matrix { get; set; }

        /// <summary>异构列表：int / string / bool / double / 对象 / 数组 / 列表 混排。</summary>
        public List<object> Mixed { get; set; }

        /// <summary>字典套列表：键 → 一组对象。</summary>
        public Dictionary<string, List<Leaf>> Tagged { get; set; }

        /// <summary>队列（非 IList，库按枚举展开）。</summary>
        public Queue<Leaf> NodeQueue { get; set; }

        /// <summary>栈（非 IList，库按枚举展开）。</summary>
        public Stack<Leaf> NodeStack { get; set; }

        /// <summary>集合（非 IList，库按枚举展开）。</summary>
        public HashSet<Leaf> NodeSet { get; set; }

        /// <summary>链表（非 IList，库按枚举展开）。</summary>
        public LinkedList<Leaf> NodeChain { get; set; }

        /// <summary>有序集（非 IList，库按枚举展开，需要比较器）。</summary>
        public SortedSet<Leaf> SortedLeaves { get; set; }

        /// <summary>对象 套 列表 套 对象 套 队列 的入口。</summary>
        public SubNode Root { get; set; }

        /// <summary>常规子对象（与 DeviceModel 同构），确认普通对象照常可编辑。</summary>
        public DeviceModel Device { get; set; }
    }

    /// <summary>子节点：自身带属性、带一个子对象、带一个列表。</summary>
    public sealed class SubNode
    {
        public string Name { get; set; } = string.Empty;

        public int Depth { get; set; }

        /// <summary>列表 套 对象（Wrapper 内部再套队列）。</summary>
        public List<Wrapper> Items { get; set; } = new List<Wrapper>();

        /// <summary>对象 套 对象。</summary>
        public SubDetail Detail { get; set; } = new SubDetail();
    }

    /// <summary>子子节点：多字段值类型 + 列表。</summary>
    public sealed class SubDetail
    {
        public PointF Offset { get; set; }

        public Rectangle Bounds { get; set; }

        public List<int> Values { get; set; } = new List<int>();
    }

    /// <summary>包装：列表里的元素，内部再套队列 / 栈 / 多字段值类型 / 异构负载。</summary>
    public sealed class Wrapper
    {
        public string Tag { get; set; } = string.Empty;

        /// <summary>多字段值类型作为属性（专用编辑器）。</summary>
        public Rectangle Bounds { get; set; }

        /// <summary>异构负载：可能是对象，也可能是数组。</summary>
        public object Payload { get; set; } = string.Empty;

        /// <summary>list 套 object 套 队列：这里的队列元素可被进一步展开与编辑。</summary>
        public Queue<Leaf> Numbers { get; set; } = new Queue<Leaf>();

        /// <summary>list 套 object 套 栈。</summary>
        public Stack<Leaf> Points { get; set; } = new Stack<Leaf>();
    }

    /// <summary>叶子对象：放在各种集合里，属性都可被编辑。</summary>
    public sealed class Leaf
    {
        public int Id { get; set; }

        public string Label { get; set; } = string.Empty;

        public double Value { get; set; }

        /// <summary>多字段值类型（专用编辑器）。</summary>
        public IntRange Range { get; set; } = new IntRange(0, 1);

        /// <summary>多字段值类型（专用编辑器）。</summary>
        public PointF Location { get; set; }
    }

    /// <summary>让 SortedSet&lt;Leaf&gt; 能排序的比较器（按 Id）。</summary>
    public sealed class LeafComparer : IComparer<Leaf>
    {
        public int Compare(Leaf? x, Leaf? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;
            return x.Id.CompareTo(y.Id);
        }
    }
}
