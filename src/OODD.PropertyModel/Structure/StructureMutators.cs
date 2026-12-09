using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;

namespace OODD.PropertyModel
{
    /// <summary>结构算子的公共实现。</summary>
    public abstract class StructureMutatorBase : IStructureMutator
    {
        /// <summary>创建算子。</summary>
        /// <param name="accessor">值访问器，结构算子要靠它读写集合本身与集合所在的属性。</param>
        protected StructureMutatorBase(ValueAccessor accessor)
        {
            Accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        }

        /// <summary>值访问器。</summary>
        protected ValueAccessor Accessor { get; }

        /// <summary>能否插入。</summary>
        /// <param name="list">集合路径。</param>
        public abstract bool CanInsert(PropertyPath list);

        /// <summary>能否删除。</summary>
        /// <param name="list">集合路径。</param>
        public abstract bool CanRemove(PropertyPath list);

        /// <summary>能否改变长度。</summary>
        /// <param name="list">集合路径。</param>
        public abstract bool CanResize(PropertyPath list);

        /// <summary>能否重排。</summary>
        /// <param name="list">集合路径。</param>
        public abstract bool CanReorder(PropertyPath list);

        /// <summary>插入元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        public abstract void Insert(PropertyPath list, int index, object? value);

        /// <summary>删除元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public abstract void RemoveAt(PropertyPath list, int index);

        /// <summary>改变长度。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public abstract void Resize(PropertyPath list, int newLength);

        /// <summary>移动元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public abstract void Move(PropertyPath list, int from, int to);

        /// <summary>就地构造 null 子对象。</summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        public virtual PropertyPath? CreateInstance(PropertyPath nullableNode)
        {
            return TryCreateInstance(Accessor, nullableNode);
        }

        /// <summary>
        /// 就地构造 null 子对象的通用实现：造一个实例写回原属性，不克隆任何父对象。
        /// </summary>
        /// <param name="accessor">值访问器。</param>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        /// <returns>构造成功返回该节点路径，失败返回 null。</returns>
        public static PropertyPath? TryCreateInstance(ValueAccessor accessor, PropertyPath nullableNode)
        {
            if (nullableNode == null || nullableNode.IsRoot)
            {
                return null;
            }

            object? container;
            try
            {
                container = accessor.GetOwner(nullableNode);
            }
            catch (PropertyModelException)
            {
                return null;
            }

            if (container == null)
            {
                return null;
            }

            PathSegment last = nullableNode.LastSegment;
            object? current;
            try
            {
                current = accessor.ReadChild(container, last, nullableNode);
            }
            catch (PropertyModelException)
            {
                return null;
            }

            if (current != null)
            {
                // 已经有实例，再构造就是多此一举。
                return null;
            }

            Type declared = accessor.GetChildType(container, last);
            object? instance = CreateValue(declared);
            if (instance == null)
            {
                return null;
            }

            try
            {
                accessor.WriteChild(container, last, instance, nullableNode);
            }
            catch (PropertyModelException)
            {
                return null;
            }

            return nullableNode;
        }

        /// <summary>能否就地构造 null 子对象。</summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        public virtual bool CanConstruct(PropertyPath nullableNode) => CanCreateInstance(Accessor, nullableNode);

        /// <summary>
        /// <see cref="TryCreateInstance"/> 的能力判定版：只读、不写、不造实例。
        /// 两者必须同源，否则界面画出的"＋"点下去会静默失败。
        /// </summary>
        /// <param name="accessor">值访问器。</param>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        public static bool CanCreateInstance(ValueAccessor accessor, PropertyPath nullableNode)
        {
            if (nullableNode == null || nullableNode.IsRoot)
            {
                return false;
            }

            object? container;
            try
            {
                container = accessor.GetOwner(nullableNode);
            }
            catch (PropertyModelException)
            {
                return false;
            }

            if (container == null)
            {
                return false;
            }

            // 就地构造写的是父属性：属性没有写入通道就造不出，别画一个点下去必定失败的按钮。
            if (!accessor.CanWriteValue(nullableNode))
            {
                return false;
            }

            PathSegment last = nullableNode.LastSegment;
            object? current;
            try
            {
                current = accessor.ReadChild(container, last, nullableNode);
            }
            catch (PropertyModelException)
            {
                return false;
            }

            if (current != null)
            {
                return false;
            }

            return CanCreateValue(accessor.GetChildType(container, last));
        }

        /// <summary>按声明类型造一个实例，造不出来就返回 null。</summary>
        /// <param name="declared">声明类型。</param>
        protected static object? CreateValue(Type declared)
        {
            if (!CanCreateValue(declared))
            {
                return null;
            }

            if (declared.IsValueType)
            {
                return Activator.CreateInstance(Nullable.GetUnderlyingType(declared)!);
            }

            Type concrete = declared;
            if (declared.IsInterface || declared.IsAbstract)
            {
                concrete = MapToConcrete(declared)!;
            }

            return concrete.GetConstructor(Type.EmptyTypes)!.Invoke(null);
        }

        /// <summary>
        /// 这个声明类型能不能就地造出实例。与 <see cref="CreateValue"/> 同一套判据：
        /// <c>object</c> 造不出（等于没有语义）、非可空的值类型本来就不可能是 null、
        /// 接口与抽象类要有可用的具体映射、其余类型要有无参构造函数。
        /// </summary>
        /// <param name="declared">声明类型。</param>
        protected static bool CanCreateValue(Type declared)
        {
            if (declared == null || declared == typeof(object))
            {
                return false;
            }

            if (declared.IsValueType)
            {
                return Nullable.GetUnderlyingType(declared) != null;
            }

            Type? concrete = declared;
            if (declared.IsInterface || declared.IsAbstract)
            {
                concrete = MapToConcrete(declared);
                if (concrete == null)
                {
                    return false;
                }
            }

            return concrete.GetConstructor(Type.EmptyTypes) != null;
        }

        private static Type? MapToConcrete(Type declared)
        {
            if (declared.IsInterface)
            {
                if (declared.IsGenericType)
                {
                    Type definition = declared.GetGenericTypeDefinition();
                    Type[] arguments = declared.GetGenericArguments();
                    if (definition == typeof(IList<>) || definition == typeof(ICollection<>) ||
                        definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyList<>) ||
                        definition == typeof(IReadOnlyCollection<>))
                    {
                        return typeof(List<>).MakeGenericType(arguments);
                    }

                    if (definition == typeof(ISet<>))
                    {
                        return typeof(HashSet<>).MakeGenericType(arguments);
                    }

                    if (definition == typeof(IDictionary<,>))
                    {
                        return typeof(Dictionary<,>).MakeGenericType(arguments);
                    }
                }

                return null;
            }

            return null;
        }
    }

    /// <summary>
    /// 定长数组的算子。T[] 本身长度不可变，唯一可行的扩容路径是"造一个新数组写回父属性"。
    /// </summary>
    public sealed class ArrayStructureMutator : StructureMutatorBase
    {
        /// <summary>创建算子。</summary>
        /// <param name="accessor">值访问器。</param>
        public ArrayStructureMutator(ValueAccessor accessor)
            : base(accessor)
        {
        }

        /// <summary>数组可以插入——前提是这一格能把整值换掉（数组的增删都是造新数组写回）。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanInsert(PropertyPath list) => TryGetArray(list, out _) && Accessor.CanWriteValue(list);

        /// <summary>数组可以删除。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanRemove(PropertyPath list) => TryGetArray(list, out _) && Accessor.CanWriteValue(list);

        /// <summary>数组可以扩容，方式是造新数组写回。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanResize(PropertyPath list) => TryGetArray(list, out _) && Accessor.CanWriteValue(list);

        /// <summary>数组可以重排。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanReorder(PropertyPath list) => TryGetArray(list, out _) && Accessor.CanWriteValue(list);

        /// <summary>插入元素：扩容一格再把后续元素整体后移。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        public override void Insert(PropertyPath list, int index, object? value)
        {
            Array array = GetArray(list);
            if (index < 0 || index > array.Length)
            {
                throw new StructureOperationException(list, "插入位置 " + index + " 越界，数组长度为 " + array.Length + "。");
            }

            Type elementType = array.GetType().GetElementType() ?? typeof(object);
            if (value == null && elementType.IsValueType)
            {
                throw new StructureOperationException(list, "数组元素类型 " + elementType.Name + " 不接受 null。");
            }

            var replacement = Array.CreateInstance(elementType, array.Length + 1);
            Array.Copy(array, 0, replacement, 0, index);
            replacement.SetValue(value, index);
            Array.Copy(array, index, replacement, index + 1, array.Length - index);
            WriteBack(list, replacement);
        }

        /// <summary>删除元素：缩容一格并把后续元素整体前移。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public override void RemoveAt(PropertyPath list, int index)
        {
            Array array = GetArray(list);
            if (index < 0 || index >= array.Length)
            {
                throw new StructureOperationException(list, "下标 " + index + " 越界，数组长度为 " + array.Length + "。");
            }

            Type elementType = array.GetType().GetElementType() ?? typeof(object);
            var replacement = Array.CreateInstance(elementType, array.Length - 1);
            Array.Copy(array, 0, replacement, 0, index);
            Array.Copy(array, index + 1, replacement, index, array.Length - index - 1);
            WriteBack(list, replacement);
        }

        /// <summary>扩容或缩容。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public override void Resize(PropertyPath list, int newLength)
        {
            if (newLength < 0)
            {
                throw new StructureOperationException(list, "新长度不能为负数。");
            }

            Array array = GetArray(list);
            Type elementType = array.GetType().GetElementType() ?? typeof(object);
            var replacement = Array.CreateInstance(elementType, newLength);
            Array.Copy(array, 0, replacement, 0, Math.Min(array.Length, newLength));
            WriteBack(list, replacement);
        }

        /// <summary>移动元素位置。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public override void Move(PropertyPath list, int from, int to)
        {
            Array array = GetArray(list);
            if (from < 0 || from >= array.Length || to < 0 || to >= array.Length)
            {
                throw new StructureOperationException(list, "移动下标越界，数组长度为 " + array.Length + "。");
            }

            if (from == to)
            {
                return;
            }

            Type elementType = array.GetType().GetElementType() ?? typeof(object);
            var replacement = Array.CreateInstance(elementType, array.Length);
            if (from < to)
            {
                Array.Copy(array, 0, replacement, 0, from);
                Array.Copy(array, from + 1, replacement, from, to - from);
                replacement.SetValue(array.GetValue(from), to);
                Array.Copy(array, to + 1, replacement, to + 1, array.Length - to - 1);
            }
            else
            {
                Array.Copy(array, 0, replacement, 0, to);
                replacement.SetValue(array.GetValue(from), to);
                Array.Copy(array, to, replacement, to + 1, from - to);
                Array.Copy(array, from + 1, replacement, from + 1, array.Length - from - 1);
            }

            WriteBack(list, replacement);
        }

        private bool TryGetArray(PropertyPath list, out Array array)
        {
            array = null!;
            if (list == null || list.IsRoot)
            {
                return false;
            }

            try
            {
                object? value = Accessor.GetValue(list);
                if (value is Array found)
                {
                    array = found;
                    return true;
                }
            }
            catch (PropertyModelException)
            {
                return false;
            }

            return false;
        }

        private Array GetArray(PropertyPath list)
        {
            if (list.IsRoot)
            {
                throw new StructureOperationException(list, "数组必须挂在某个属性上，根对象无法就地扩容。");
            }

            try
            {
                object? value = Accessor.GetValue(list);
                if (value is Array array)
                {
                    return array;
                }
            }
            catch (PropertyModelException ex)
            {
                throw new StructureOperationException(list, "读取数组失败：" + ex.Message, ex);
            }

            throw new StructureOperationException(list, "路径 " + list + " 上的对象不是数组。");
        }

        private void WriteBack(PropertyPath list, Array replacement)
        {
            try
            {
                Accessor.SetValue(list, replacement);
            }
            catch (PropertyModelException ex)
            {
                throw new StructureOperationException(list, "数组写回失败：" + ex.Message, ex);
            }
        }
    }

    /// <summary>可变 IList 的算子。</summary>
    public class ListStructureMutator : StructureMutatorBase
    {
        /// <summary>创建算子。</summary>
        /// <param name="accessor">值访问器。</param>
        public ListStructureMutator(ValueAccessor accessor)
            : base(accessor)
        {
        }

        /// <summary>可变列表可以插入。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanInsert(PropertyPath list)
        {
            return TryGetList(list, out IList? target) && target != null && !target.IsReadOnly && !target.IsFixedSize;
        }

        /// <summary>可变列表可以删除。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanRemove(PropertyPath list)
        {
            return TryGetList(list, out IList? target) && target != null && !target.IsReadOnly && !target.IsFixedSize;
        }

        /// <summary>IList 没有改变长度的能力。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanResize(PropertyPath list) => false;

        /// <summary>可变列表可以重排。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanReorder(PropertyPath list)
        {
            return TryGetList(list, out IList? target) && target != null && !target.IsReadOnly && !target.IsFixedSize;
        }

        /// <summary>插入元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        public override void Insert(PropertyPath list, int index, object? value)
        {
            IList target = GetList(list);
            if (index < 0 || index > target.Count)
            {
                throw new StructureOperationException(list, "插入位置 " + index + " 越界，列表长度为 " + target.Count + "。");
            }

            try
            {
                target.Insert(index, value);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is InvalidCastException)
            {
                throw new StructureOperationException(list, "插入元素失败：" + ex.Message, ex);
            }
        }

        /// <summary>删除元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public override void RemoveAt(PropertyPath list, int index)
        {
            IList target = GetList(list);
            if (index < 0 || index >= target.Count)
            {
                throw new StructureOperationException(list, "下标 " + index + " 越界，列表长度为 " + target.Count + "。");
            }

            try
            {
                target.RemoveAt(index);
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is InvalidCastException)
            {
                throw new StructureOperationException(list, "删除元素失败：" + ex.Message, ex);
            }
        }

        /// <summary>IList 不能改变长度。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public override void Resize(PropertyPath list, int newLength)
        {
            throw new StructureOperationException(list, "IList 没有改变长度的能力，需要定长数组或可变长度容器。");
        }

        /// <summary>移动元素位置。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public override void Move(PropertyPath list, int from, int to)
        {
            IList target = GetList(list);
            if (from < 0 || from >= target.Count || to < 0 || to >= target.Count)
            {
                throw new StructureOperationException(list, "移动下标越界，列表长度为 " + target.Count + "。");
            }

            if (from == to)
            {
                return;
            }

            object? moved = target[from];
            target.RemoveAt(from);
            target.Insert(to, moved);
        }

        private bool TryGetList(PropertyPath list, out IList? target)
        {
            target = null;
            if (list == null || list.IsRoot)
            {
                return false;
            }

            try
            {
                object? value = Accessor.GetValue(list);
                if (value is IList found)
                {
                    target = found;
                    return true;
                }
            }
            catch (PropertyModelException)
            {
                return false;
            }

            return false;
        }

        private IList GetList(PropertyPath list)
        {
            if (!TryGetList(list, out IList? target) || target == null)
            {
                throw new StructureOperationException(list, "路径 " + list + " 上的对象不是 IList。");
            }

            return target;
        }
    }

    /// <summary>
    /// ObservableCollection 的算子。移序走它自己的 Move，事件语义才是"移动"而不是"删+插"。
    /// </summary>
    public sealed class ObservableCollectionMutator : ListStructureMutator
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Lazy<MethodInfo?>> MoveMethods =
            new System.Collections.Concurrent.ConcurrentDictionary<Type, Lazy<MethodInfo?>>();

        /// <summary>创建算子。</summary>
        /// <param name="accessor">值访问器。</param>
        public ObservableCollectionMutator(ValueAccessor accessor)
            : base(accessor)
        {
        }

        /// <summary>ObservableCollection 不能改变长度。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanResize(PropertyPath list) => false;

        /// <summary>移动元素位置。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public override void Move(PropertyPath list, int from, int to)
        {
            IList target = GetListForMove(list);
            if (from < 0 || from >= target.Count || to < 0 || to >= target.Count)
            {
                throw new StructureOperationException(list, "移动下标越界，集合长度为 " + target.Count + "。");
            }

            if (from == to)
            {
                return;
            }

            MethodInfo? move = MoveMethods
                .GetOrAdd(target.GetType(), type => new Lazy<MethodInfo?>(() => type.GetMethod(
                    "Move",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(int), typeof(int) },
                    null)))
                .Value;
            if (move != null)
            {
                try
                {
                    move.Invoke(target, new object[] { from, to });
                    return;
                }
                catch (TargetInvocationException ex)
                {
                    throw new StructureOperationException(list, "移动元素失败：" + ex.InnerException?.Message, ex.InnerException ?? ex);
                }
            }

            base.Move(list, from, to);
        }

        private IList GetListForMove(PropertyPath list)
        {
            try
            {
                object? value = Accessor.GetValue(list);
                if (value is IList found)
                {
                    return found;
                }
            }
            catch (PropertyModelException ex)
            {
                throw new StructureOperationException(list, "读取集合失败：" + ex.Message, ex);
            }

            throw new StructureOperationException(list, "路径 " + list + " 上的对象不是集合。");
        }
    }

    /// <summary>字典的算子，键是它的身份。</summary>
    public sealed class DictionaryStructureMutator : StructureMutatorBase, IKeyedStructureMutator
    {
        /// <summary>创建算子。</summary>
        /// <param name="accessor">值访问器。</param>
        public DictionaryStructureMutator(ValueAccessor accessor)
            : base(accessor)
        {
        }

        /// <summary>字典可以新增键值对。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanInsert(PropertyPath list) => TryGetDictionary(list, out IDictionary? target) && target!.IsReadOnly == false;

        /// <summary>字典可以按键删除。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanRemove(PropertyPath list) => TryGetDictionary(list, out IDictionary? target) && target!.IsReadOnly == false;

        /// <summary>字典没有长度可调。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanResize(PropertyPath list) => false;

        /// <summary>字典没有顺序可重排。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanReorder(PropertyPath list) => false;

        /// <summary>写入或新增一个键值对。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        /// <param name="value">值。</param>
        public void Put(PropertyPath dictionary, object key, object? value)
        {
            IDictionary target = GetDictionary(dictionary);
            if (target.IsReadOnly)
            {
                throw new StructureOperationException(dictionary, "字典是只读的。");
            }

            try
            {
                target[key] = value;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                throw new StructureOperationException(dictionary, "写入键值对失败：" + ex.Message, ex);
            }
        }

        /// <summary>按键删除。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        public object? RemoveKey(PropertyPath dictionary, object key)
        {
            IDictionary target = GetDictionary(dictionary);
            if (target.IsReadOnly)
            {
                throw new StructureOperationException(dictionary, "字典是只读的。");
            }

            if (!target.Contains(key))
            {
                return null;
            }

            object? removed = target[key];
            target.Remove(key);
            return removed;
        }

        /// <summary>是否含有该键。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        public bool ContainsKey(PropertyPath dictionary, object key)
        {
            IDictionary target = GetDictionary(dictionary);
            return target.Contains(key);
        }

        /// <summary>插入键值对，值需是 DictionaryEntry 或 KeyValuePair。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">被忽略：字典没有序数位置。</param>
        /// <param name="value">DictionaryEntry 或 KeyValuePair。</param>
        public override void Insert(PropertyPath list, int index, object? value)
        {
            if (!TryExtractEntry(value, out object? key, out object? entryValue))
            {
                throw new StructureOperationException(list, "向字典插入时，值必须是 DictionaryEntry 或 KeyValuePair。");
            }

            Put(list, key!, entryValue);
        }

        /// <summary>字典不支持按下标删除。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public override void RemoveAt(PropertyPath list, int index)
        {
            throw new StructureOperationException(list, "字典没有序数位置，删除请用 RemoveKey。");
        }

        /// <summary>字典不能改变长度。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public override void Resize(PropertyPath list, int newLength)
        {
            throw new StructureOperationException(list, "字典没有改变长度的能力。");
        }

        /// <summary>字典没有顺序可重排。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public override void Move(PropertyPath list, int from, int to)
        {
            throw new StructureOperationException(list, "字典没有顺序可重排。");
        }

        private static bool TryExtractEntry(object? value, out object? key, out object? entryValue)
        {
            key = null;
            entryValue = null;
            if (value == null)
            {
                return false;
            }

            if (value is DictionaryEntry entry)
            {
                key = entry.Key;
                entryValue = entry.Value;
                return true;
            }

            Type type = value.GetType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            {
                PropertyInfo? keyProperty = type.GetProperty("Key");
                PropertyInfo? valueProperty = type.GetProperty("Value");
                if (keyProperty != null && valueProperty != null)
                {
                    key = keyProperty.GetValue(value, null);
                    entryValue = valueProperty.GetValue(value, null);
                    return true;
                }
            }

            return false;
        }

        private bool TryGetDictionary(PropertyPath list, out IDictionary? target)
        {
            target = null;
            if (list == null || list.IsRoot)
            {
                return false;
            }

            try
            {
                object? value = Accessor.GetValue(list);
                if (value is IDictionary found)
                {
                    target = found;
                    return true;
                }
            }
            catch (PropertyModelException)
            {
                return false;
            }

            return false;
        }

        private IDictionary GetDictionary(PropertyPath list)
        {
            if (!TryGetDictionary(list, out IDictionary? target) || target == null)
            {
                throw new StructureOperationException(list, "路径 " + list + " 上的对象不是字典。");
            }

            return target;
        }
    }

    /// <summary>目标不是可结构化对象时的占位算子，所有能力判定为否。</summary>
    public sealed class UnsupportedStructureMutator : StructureMutatorBase
    {
        /// <summary>创建算子。</summary>
        /// <param name="accessor">值访问器。</param>
        public UnsupportedStructureMutator(ValueAccessor accessor)
            : base(accessor)
        {
        }

        /// <summary>不支持插入。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanInsert(PropertyPath list) => false;

        /// <summary>不支持删除。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanRemove(PropertyPath list) => false;

        /// <summary>不支持改变长度。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanResize(PropertyPath list) => false;

        /// <summary>不支持重排。</summary>
        /// <param name="list">集合路径。</param>
        public override bool CanReorder(PropertyPath list) => false;

        /// <summary>不支持插入。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        public override void Insert(PropertyPath list, int index, object? value)
        {
            throw new StructureOperationException(list, "目标不是可结构化的集合。");
        }

        /// <summary>不支持删除。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public override void RemoveAt(PropertyPath list, int index)
        {
            throw new StructureOperationException(list, "目标不是可结构化的集合。");
        }

        /// <summary>不支持改变长度。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public override void Resize(PropertyPath list, int newLength)
        {
            throw new StructureOperationException(list, "目标不是可结构化的集合。");
        }

        /// <summary>不支持重排。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public override void Move(PropertyPath list, int from, int to)
        {
            throw new StructureOperationException(list, "目标不是可结构化的集合。");
        }
    }

    /// <summary>按类型缓存反射查到的成员方法。</summary>
    /// <typeparam name="T">缓存值类型。</typeparam>
    internal class ConcurrentTypeCache<T>
        where T : class
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Lazy<T?>> _cache =
            new System.Collections.Concurrent.ConcurrentDictionary<Type, Lazy<T?>>();

        public T? Get(Type type)
        {
            return _cache.GetOrAdd(type, key => new Lazy<T?>(() => Create(key))).Value;
        }

        protected virtual T? Create(Type type)
        {
            return null;
        }
    }
}
