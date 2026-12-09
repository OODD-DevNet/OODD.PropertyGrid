using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 属性模型的边界参数。所有"展开一定终止"相关的上限都在这里。
    /// </summary>
    public sealed class PropertyModelOptions
    {
        private readonly Dictionary<Type, IReadOnlyList<Type>> _creatableItemTypes = new Dictionary<Type, IReadOnlyList<Type>>();

        /// <summary>单条路径的最大段数。超限的节点不再展开。</summary>
        public int MaxPathLength { get; set; } = 64;

        /// <summary>最大展开深度。超限的节点标记为受限并停止展开。</summary>
        public int MaxDepth { get; set; } = 32;

        /// <summary>单个节点的最大子节点数。超限部分截断并标记。</summary>
        public int MaxChildrenPerNode { get; set; } = 4096;

        /// <summary>是否检测引用回环。</summary>
        public bool DetectCycles { get; set; } = true;

        /// <summary>
        /// 是否对大集合（<see cref="System.Collections.IList"/>）使用惰性子节点投影（默认 true）。
        /// 关掉它退回"一次性建满所有子节点"的 eager 旧实现——只用于性能专项的
        /// <b>关机制必 FAIL</b> 负对照：验证"懒投影确实把物化节点数压在有界范围内"这一事实。
        /// 产品默认走懒路径。
        /// </summary>
        public bool UseLazyChildren { get; set; } = true;

        /// <summary>描述符构建器。为 null 时由各组件自行创建。</summary>
        public IDescriptorBuilder? Descriptors { get; set; }

        /// <summary>
        /// 登记某个抽象/接口元素类型的可造候选（多态项类型选择器的候选来源）。
        /// 同一元素类型重复登记时整表替换。
        ///
        /// 为什么不当场扫描程序集找子类型：扫描结果不确定（随引用的程序集漂移）、
        /// 在裁剪/AOT 环境下不可靠，而且"用户能造哪些类型"本来就是应用作者的领域知识。
        /// 候选在登记时当场验——能赋给元素类型、非抽象非接口、造得出空白值——
        /// 否则等于埋一个"点下去只会报错的按钮"。
        /// </summary>
        /// <param name="elementType">抽象或接口的元素类型。</param>
        /// <param name="itemTypes">候选的具体类型，按弹层展示顺序。</param>
        public void RegisterCreatableItemTypes(Type elementType, params Type[] itemTypes)
        {
            if (elementType == null)
            {
                throw new ArgumentNullException(nameof(elementType));
            }

            if (itemTypes == null)
            {
                throw new ArgumentNullException(nameof(itemTypes));
            }

            var accepted = new List<Type>(itemTypes.Length);
            foreach (Type itemType in itemTypes)
            {
                if (itemType == null)
                {
                    throw new ArgumentException("候选类型里混进了 null。", nameof(itemTypes));
                }

                if (!elementType.IsAssignableFrom(itemType))
                {
                    throw new ArgumentException(
                        "候选类型 " + itemType.Name + " 不能赋给元素类型 " + elementType.Name + "。",
                        nameof(itemTypes));
                }

                if (!DescriptorTypeRules.IsBlankCreatable(itemType))
                {
                    throw new ArgumentException(
                        "候选类型 " + itemType.Name + " 造不出空白值（抽象/接口/没有无参构造函数）。",
                        nameof(itemTypes));
                }

                accepted.Add(itemType);
            }

            _creatableItemTypes[elementType] = accepted;
        }

        /// <summary>
        /// 取某个元素类型已登记的候选。没有登记返回 false。
        /// 只查登记表、不做能力复检——复检在登记时已经做过，
        /// 会话层查询时另有一道（见 <see cref="PropertyModelSession.GetCreatableItemTypes"/>）。
        /// </summary>
        /// <param name="elementType">元素类型。</param>
        /// <param name="itemTypes">已登记的候选，按登记顺序。</param>
        /// <returns>是否登记过。</returns>
        public bool TryGetCreatableItemTypes(Type elementType, out IReadOnlyList<Type> itemTypes)
        {
            if (elementType == null)
            {
                throw new ArgumentNullException(nameof(elementType));
            }

            return _creatableItemTypes.TryGetValue(elementType, out itemTypes!);
        }
    }
}
