using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 结构算子的分发器。按目标对象的真实类型挑选算子，并对外提供统一的算子入口。
    /// </summary>
    public sealed class StructureMutatorRouter : IStructureMutator
    {
        private readonly ValueAccessor _accessor;
        private readonly ArrayStructureMutator _array;
        private readonly ListStructureMutator _list;
        private readonly ObservableCollectionMutator _observable;
        private readonly DictionaryStructureMutator _dictionary;
        private readonly UnsupportedStructureMutator _unsupported;

        /// <summary>创建分发器。</summary>
        /// <param name="accessor">值访问器。</param>
        public StructureMutatorRouter(ValueAccessor accessor)
        {
            _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
            _array = new ArrayStructureMutator(accessor);
            _list = new ListStructureMutator(accessor);
            _observable = new ObservableCollectionMutator(accessor);
            _dictionary = new DictionaryStructureMutator(accessor);
            _unsupported = new UnsupportedStructureMutator(accessor);
        }

        /// <summary>该分发器使用的值访问器。</summary>
        public ValueAccessor Accessor => _accessor;

        /// <summary>按目标对象的类型挑选算子。</summary>
        /// <param name="list">集合路径。</param>
        public IStructureMutator Resolve(PropertyPath list)
        {
            object? target;
            try
            {
                target = _accessor.GetValue(list);
            }
            catch (PropertyModelException)
            {
                return _unsupported;
            }

            if (target == null)
            {
                return _unsupported;
            }

            if (target is IDictionary)
            {
                return _dictionary;
            }

            if (target is Array)
            {
                return _array;
            }

            if (IsObservableCollection(target.GetType()))
            {
                return _observable;
            }

            if (target is IList)
            {
                return _list;
            }

            return _unsupported;
        }

        /// <summary>取按键算子，目标不是字典时返回 null。</summary>
        /// <param name="list">集合路径。</param>
        public IKeyedStructureMutator? ResolveKeyed(PropertyPath list)
        {
            return Resolve(list) as IKeyedStructureMutator;
        }

        /// <summary>能否插入。</summary>
        /// <param name="list">集合路径。</param>
        public bool CanInsert(PropertyPath list) => Resolve(list).CanInsert(list);

        /// <summary>能否删除。</summary>
        /// <param name="list">集合路径。</param>
        public bool CanRemove(PropertyPath list) => Resolve(list).CanRemove(list);

        /// <summary>能否改变长度。</summary>
        /// <param name="list">集合路径。</param>
        public bool CanResize(PropertyPath list) => Resolve(list).CanResize(list);

        /// <summary>能否重排。</summary>
        /// <param name="list">集合路径。</param>
        public bool CanReorder(PropertyPath list) => Resolve(list).CanReorder(list);

        /// <summary>插入元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        public void Insert(PropertyPath list, int index, object? value) => Resolve(list).Insert(list, index, value);

        /// <summary>删除元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public void RemoveAt(PropertyPath list, int index) => Resolve(list).RemoveAt(list, index);

        /// <summary>改变长度。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public void Resize(PropertyPath list, int newLength) => Resolve(list).Resize(list, newLength);

        /// <summary>移动元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public void Move(PropertyPath list, int from, int to) => Resolve(list).Move(list, from, to);

        /// <summary>能否就地构造 null 子对象。</summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        public bool CanConstruct(PropertyPath nullableNode) => StructureMutatorBase.CanCreateInstance(_accessor, nullableNode);

        /// <summary>就地构造 null 子对象。</summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        public PropertyPath? CreateInstance(PropertyPath nullableNode)
        {
            return StructureMutatorBase.TryCreateInstance(_accessor, nullableNode);
        }

        private static bool IsObservableCollection(Type type)
        {
            return ValueAccessor.FindGenericInterface(type, typeof(ObservableCollection<>)) != null;
        }
    }
}
