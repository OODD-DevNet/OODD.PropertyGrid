using System;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 集合的结构算子。结构变更是与"写值"并列的一等操作，不是"整表替换"。
    /// </summary>
    /// <remarks>
    /// 能力判定必须看目标对象的真实类型与真实能力：定长数组不能 Resize 以外的插入语义差别很大，
    /// 只读集合一律不能增删，一律返回 true 的实现等于没实现。
    /// </remarks>
    public interface IStructureMutator
    {
        /// <summary>能否在指定集合插入元素。</summary>
        /// <param name="list">集合路径。</param>
        bool CanInsert(PropertyPath list);

        /// <summary>能否在指定集合删除元素。</summary>
        /// <param name="list">集合路径。</param>
        bool CanRemove(PropertyPath list);

        /// <summary>能否改变指定集合的长度。</summary>
        /// <param name="list">集合路径。</param>
        bool CanResize(PropertyPath list);

        /// <summary>能否重排指定集合的元素顺序。</summary>
        /// <param name="list">集合路径。</param>
        bool CanReorder(PropertyPath list);

        /// <summary>
        /// 能否就地构造这个 null 子对象。判据与 <see cref="CreateInstance"/> 同源：
        /// 当前值必须是 null、声明类型必须造得出实例。界面用它决定"＋"画不画，
        /// 免得画出一个点下去什么也不会发生的按钮。
        /// </summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        bool CanConstruct(PropertyPath nullableNode);

        /// <summary>插入元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        void Insert(PropertyPath list, int index, object? value);

        /// <summary>删除元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        void RemoveAt(PropertyPath list, int index);

        /// <summary>改变集合长度。定长数组只能靠扩容再写回父属性来实现。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        void Resize(PropertyPath list, int newLength);

        /// <summary>移动元素位置。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        void Move(PropertyPath list, int from, int to);

        /// <summary>就地构造 null 子对象，返回构造后的节点路径。</summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        /// <returns>构造成功返回该节点路径，失败返回 null。</returns>
        PropertyPath? CreateInstance(PropertyPath nullableNode);
    }

    /// <summary>
    /// 按键操作字典的扩展算子。字典没有序数位置，键才是它的身份，
    /// 所以键相关的操作不能塞进带 int 下标的接口里。
    /// </summary>
    public interface IKeyedStructureMutator
    {
        /// <summary>写入或新增一个键值对。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        /// <param name="value">值。</param>
        void Put(PropertyPath dictionary, object key, object? value);

        /// <summary>按键删除。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        /// <returns>被删除的值，不存在时返回 null。</returns>
        object? RemoveKey(PropertyPath dictionary, object key);

        /// <summary>是否含有该键。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        bool ContainsKey(PropertyPath dictionary, object key);
    }
}
