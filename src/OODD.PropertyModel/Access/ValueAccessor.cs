using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq.Expressions;
using System.Reflection;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 路径寻址的值读写器。所有读取与写入都通过路径定位，绝不克隆父对象。
    /// </summary>
    /// <remarks>
    /// 写入一律落到叶子上：改子属性就是改子属性，父对象保持同一实例。
    /// 克隆父对象再赋回会断掉事件链、丢引用身份，集合也无法保持结构，
    /// 所以这一层把"原位变更"作为硬约束而不是建议。
    /// </remarks>
    public sealed class ValueAccessor
    {
        private readonly object _root;
        private readonly IDescriptorBuilder _descriptors;
        private readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, CachedMember>> _memberCache =
            new ConcurrentDictionary<Type, ConcurrentDictionary<string, CachedMember>>();
        private readonly ConcurrentDictionary<Type, IndexerCacheEntry> _indexerCache =
            new ConcurrentDictionary<Type, IndexerCacheEntry>();

        /// <summary>创建访问器。</summary>
        /// <param name="root">根对象。</param>
        /// <param name="descriptors">描述符构建器，缺省时新建一个。</param>
        public ValueAccessor(object root, IDescriptorBuilder? descriptors = null)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            _root = root;
            _descriptors = descriptors ?? new DescriptorBuilder();
        }

        /// <summary>根对象。</summary>
        public object Root => _root;

        /// <summary>读取路径处的值。</summary>
        /// <param name="path">路径。</param>
        /// <exception cref="PropertyAccessException">路径无法解析。</exception>
        public object? GetValue(PropertyPath path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (path.IsRoot)
            {
                return _root;
            }

            object? container = ResolveContainer(path, out PropertyAccessException? error);
            if (error != null)
            {
                throw error;
            }

            return ReadChild(container!, path.LastSegment, path);
        }

        /// <summary>尝试读取路径处的值。</summary>
        /// <param name="path">路径。</param>
        /// <param name="value">读到的值。</param>
        /// <param name="error">失败原因。</param>
        public bool TryGetValue(PropertyPath path, out object? value, out PropertyAccessException? error)
        {
            try
            {
                value = GetValue(path);
                error = null;
                return true;
            }
            catch (PropertyAccessException ex)
            {
                value = null;
                error = ex;
                return false;
            }
        }

        /// <summary>写入路径处的值。</summary>
        /// <param name="path">路径。</param>
        /// <param name="value">新值。</param>
        /// <exception cref="PropertyAccessException">路径无法解析，或 setter 抛异常。</exception>
        public void SetValue(PropertyPath path, object? value)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (path.IsRoot)
            {
                throw new PropertyAccessException(path, "根路径不可写：根对象由构造时给定。");
            }

            object? container = ResolveContainer(path, out PropertyAccessException? error);
            if (error != null)
            {
                throw error;
            }

            WriteChild(container!, path.LastSegment, value, path);
        }

        /// <summary>尝试写入路径处的值。</summary>
        /// <param name="path">路径。</param>
        /// <param name="value">新值。</param>
        /// <param name="error">失败原因。</param>
        public bool TrySetValue(PropertyPath path, object? value, out PropertyAccessException? error)
        {
            try
            {
                SetValue(path, value);
                error = null;
                return true;
            }
            catch (PropertyAccessException ex)
            {
                error = ex;
                return false;
            }
        }

        /// <summary>
        /// 这一格能不能把整值换掉——纯查询，没有任何副作用。
        /// 结构算子靠它说实话：数组的增删是"造一个新数组换掉属性值"，属性本身没有写入通道时
        /// 这个操作压根做不到，此时 <c>CanInsert</c> 若还返回 true，界面画出的就是一个
        /// 点下去只会报错的按钮。
        /// </summary>
        /// <param name="path">要写的路径。</param>
        public bool CanWriteValue(PropertyPath path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (path.IsRoot)
            {
                return false;
            }

            try
            {
                object? container = ResolveContainer(path, out PropertyAccessException? error);
                return error == null && container != null && CanWriteChild(container, path.LastSegment);
            }
            catch (PropertyModelException)
            {
                return false;
            }
        }

        /// <summary>容器上的这一段能不能写。判据与 <see cref="WriteChild"/> 同源。</summary>
        private bool CanWriteChild(object container, PathSegment segment)
        {
            switch (segment.Kind)
            {
                case PathSegmentKind.Name:
                    // 与 WriteMember 同一套来源：契约给的写入委托优先，其次才是反射出来的 setter。
                    PropertyDescriptor? descriptor = _descriptors.FindDescriptor(container, segment.Name);
                    if (descriptor?.Setter != null)
                    {
                        return true;
                    }

                    return ResolveMember(container, segment.Name).Setter != null;
                case PathSegmentKind.Index:
                    return container is IList list && !list.IsReadOnly && !list.IsFixedSize;
                default:
                    return container is IDictionary dictionary && !dictionary.IsReadOnly;
            }
        }

        /// <summary>取路径的容器对象（路径去掉最后一段）。</summary>
        /// <param name="path">路径。</param>
        public object? GetOwner(PropertyPath path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (path.IsRoot)
            {
                return _root;
            }

            object? container = ResolveContainer(path, out PropertyAccessException? error);
            if (error != null)
            {
                throw error;
            }

            return container;
        }

        internal object? ReadChild(object? container, PathSegment segment, PropertyPath path)
        {
            switch (segment.Kind)
            {
                case PathSegmentKind.Name:
                    return container == null ? null : ReadMember(container, segment.Name, path);
                case PathSegmentKind.Index:
                    return container == null ? null : ReadIndex(container, segment.Index, path);
                default:
                    return container == null ? null : ReadKey(container, segment.Key, path);
            }
        }

        internal void WriteChild(object container, PathSegment segment, object? value, PropertyPath path)
        {
            switch (segment.Kind)
            {
                case PathSegmentKind.Name:
                    WriteMember(container, segment.Name, value, path);
                    return;
                case PathSegmentKind.Index:
                    WriteIndex(container, segment.Index, value, path);
                    return;
                default:
                    WriteKey(container, segment.Key, value, path);
                    return;
            }
        }

        internal Type GetChildType(object? container, PathSegment segment)
        {
            if (container == null)
            {
                return typeof(object);
            }

            switch (segment.Kind)
            {
                case PathSegmentKind.Name:
                    return GetMemberType(container, segment.Name);
                case PathSegmentKind.Index:
                    return GetIndexElementType(container);
                default:
                    return GetDictionaryValueType(container);
            }
        }

        private object? ResolveContainer(PropertyPath path, out PropertyAccessException? error)
        {
            error = null;
            object? current = _root;
            for (int i = 0; i < path.Count - 1; i++)
            {
                if (current == null)
                {
                    error = new PropertyAccessException(path, "路径 " + path + " 的中间节点为 null，无法继续寻址。");
                    return null;
                }

                current = ReadChild(current, path[i], path);
            }

            if (current == null)
            {
                error = new PropertyAccessException(path, "路径 " + path + " 的容器为 null，无法寻址叶子。");
            }

            return current;
        }

        private object? ReadMember(object container, string name, PropertyPath path)
        {
            // 外部契约给出的委托优先于反射：契约就是不走反射的那条路。
            PropertyDescriptor? descriptor = _descriptors.FindDescriptor(container, name);
            if (descriptor?.Getter != null)
            {
                try
                {
                    return descriptor.Getter(container);
                }
                catch (Exception ex)
                {
                    throw new PropertyAccessException(path, "读取属性 " + name + " 时抛出异常。", ex);
                }
            }

            CachedMember member = ResolveMember(container, name);
            if (member.Getter != null)
            {
                try
                {
                    return member.Getter(container);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "读取属性 " + name + " 时抛出异常。", ex.InnerException ?? ex);
                }
            }

            System.ComponentModel.PropertyDescriptor? typeDescriptor = FindTypeDescriptor(container, name);
            if (typeDescriptor != null)
            {
                try
                {
                    return typeDescriptor.GetValue(container);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "读取属性 " + name + " 时抛出异常。", ex.InnerException ?? ex);
                }
            }

            throw new PropertyAccessException(path, "在 " + container.GetType().Name + " 上找不到可读成员 " + name + "。");
        }

        private void WriteMember(object container, string name, object? value, PropertyPath path)
        {
            PropertyDescriptor? descriptor = _descriptors.FindDescriptor(container, name);
            if (descriptor?.Setter != null)
            {
                try
                {
                    descriptor.Setter(container, value);
                }
                catch (PropertyAccessException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new PropertyAccessException(path, "写入属性 " + name + " 时抛出异常。", ex);
                }

                return;
            }

            CachedMember member = ResolveMember(container, name);
            if (member.Setter != null)
            {
                try
                {
                    member.Setter(container, value);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "写入属性 " + name + " 时抛出异常。", ex.InnerException ?? ex);
                }
                catch (PropertyAccessException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new PropertyAccessException(path, "写入属性 " + name + " 时抛出异常。", ex);
                }

                return;
            }

            System.ComponentModel.PropertyDescriptor? typeDescriptor = FindTypeDescriptor(container, name);
            if (typeDescriptor != null && typeDescriptor.IsReadOnly)
            {
                throw new PropertyAccessException(path, "属性 " + name + " 是只读的。");
            }

            if (typeDescriptor != null)
            {
                try
                {
                    typeDescriptor.SetValue(container, value);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "写入属性 " + name + " 时抛出异常。", ex.InnerException ?? ex);
                }
                catch (Exception ex)
                {
                    throw new PropertyAccessException(path, "写入属性 " + name + " 时抛出异常。", ex);
                }

                return;
            }

            throw new PropertyAccessException(path, "在 " + container.GetType().Name + " 上找不到可写成员 " + name + "。");
        }

        private object? ReadIndex(object container, int index, PropertyPath path)
        {
            if (container is Array array)
            {
                if (index < 0 || index >= array.Length)
                {
                    throw new PropertyAccessException(path, "下标 " + index + " 超出数组长度 " + array.Length + "。");
                }

                return array.GetValue(index);
            }

            if (container is IList list)
            {
                if (index < 0 || index >= list.Count)
                {
                    throw new PropertyAccessException(path, "下标 " + index + " 超出列表长度 " + list.Count + "。");
                }

                return list[index];
            }

            // 索引器（IReadOnlyList<T> 的只读索引器、自定义类的索引器）。
            IndexerAccess? indexer = GetIndexer(container.GetType(), false);
            if (indexer != null && indexer.Getter != null)
            {
                try
                {
                    return indexer.Getter(container, index);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "按下标读取时抛出异常。", ex.InnerException ?? ex);
                }
            }

            // 非 IList、非 IDictionary 的可枚举集合（Queue / Stack / HashSet / LinkedList / SortedSet / …）：
            // 它们实现 IEnumerable 但不实现 IList，没有下标写入能力，却可以按下标枚举读出。
            // 字典仍只按键寻址（不在此枚举），保持"键段与下标段不是一回事"的语义。
            // 这是"展示库能处理任意复杂对象"的关键一环——队列、栈、集合的元素也能递归展开。
            if (container is IEnumerable enumerable && !(container is string) && !(container is IDictionary))
            {
                int current = 0;
                foreach (object? element in enumerable)
                {
                    if (current == index) return element;
                    current++;
                }

                throw new PropertyAccessException(path, "下标 " + index + " 超出集合长度 " + current + "。");
            }

            throw new PropertyAccessException(path, container.GetType().Name + " 不支持按下标寻址。");
        }

        private void WriteIndex(object container, int index, object? value, PropertyPath path)
        {
            if (container is Array array)
            {
                if (index < 0 || index >= array.Length)
                {
                    throw new PropertyAccessException(path, "下标 " + index + " 超出数组长度 " + array.Length + "。");
                }

                try
                {
                    array.SetValue(value, index);
                }
                catch (InvalidCastException ex)
                {
                    throw new PropertyAccessException(path, "写入数组元素时类型不匹配。", ex);
                }

                return;
            }

            if (container is IList list)
            {
                if (list.IsReadOnly)
                {
                    throw new PropertyAccessException(path, container.GetType().Name + " 是只读列表。");
                }

                if (index < 0 || index >= list.Count)
                {
                    throw new PropertyAccessException(path, "下标 " + index + " 超出列表长度 " + list.Count + "。");
                }

                try
                {
                    list[index] = value;
                }
                catch (NotSupportedException ex)
                {
                    throw new PropertyAccessException(path, container.GetType().Name + " 不支持写元素。", ex);
                }

                return;
            }

            IndexerAccess? indexer = GetIndexer(container.GetType(), false);
            if (indexer != null && indexer.Setter != null)
            {
                try
                {
                    indexer.Setter(container, index, value);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "按下标写入时抛出异常。", ex.InnerException ?? ex);
                }

                return;
            }

            throw new PropertyAccessException(path, container.GetType().Name + " 不支持按下标寻址。");
        }

        private object? ReadKey(object container, object key, PropertyPath path)
        {
            if (container is IDictionary dictionary)
            {
                if (!dictionary.Contains(key))
                {
                    return null;
                }

                return dictionary[key];
            }

            IndexerAccess? indexer = GetIndexer(container.GetType(), true);
            if (indexer != null && indexer.Getter != null)
            {
                try
                {
                    return indexer.Getter(container, key);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "按键读取时抛出异常。", ex.InnerException ?? ex);
                }
            }

            throw new PropertyAccessException(path, container.GetType().Name + " 不支持按键寻址。");
        }

        private void WriteKey(object container, object key, object? value, PropertyPath path)
        {
            if (container is IDictionary dictionary)
            {
                if (dictionary.IsReadOnly)
                {
                    throw new PropertyAccessException(path, container.GetType().Name + " 是只读字典。");
                }

                try
                {
                    dictionary[key] = value;
                }
                catch (NotSupportedException ex)
                {
                    throw new PropertyAccessException(path, container.GetType().Name + " 不支持写字典项。", ex);
                }

                return;
            }

            IndexerAccess? indexer = GetIndexer(container.GetType(), true);
            if (indexer != null && indexer.Setter != null)
            {
                try
                {
                    indexer.Setter(container, key, value);
                }
                catch (TargetInvocationException ex)
                {
                    throw new PropertyAccessException(path, "按键写入时抛出异常。", ex.InnerException ?? ex);
                }

                return;
            }

            throw new PropertyAccessException(path, container.GetType().Name + " 不支持按键寻址。");
        }

        private CachedMember ResolveMember(object container, string name)
        {
            ConcurrentDictionary<string, CachedMember> bucket = _memberCache.GetOrAdd(
                container.GetType(),
                _ => new ConcurrentDictionary<string, CachedMember>(StringComparer.Ordinal));

            return bucket.GetOrAdd(name, key => BuildMember(container.GetType(), key));
        }

        private static CachedMember BuildMember(Type type, string name)
        {
            PropertyInfo? property = FindProperty(type, name);
            if (property != null && property.CanRead)
            {
                PropertyInfo captured = property;
                return new CachedMember
                {
                    Found = true,
                    DeclaredType = captured.PropertyType,
                    Getter = instance => captured.GetValue(instance, null),
                    Setter = captured.CanWrite ? (Action<object, object?>)( (instance, value) => SetProperty(captured, instance, value)) : null,
                };
            }

            FieldInfo? field = FindField(type, name);
            if (field != null)
            {
                FieldInfo captured = field;
                return new CachedMember
                {
                    Found = true,
                    DeclaredType = captured.FieldType,
                    Getter = instance => captured.GetValue(instance),
                    Setter = (instance, value) => captured.SetValue(instance, value),
                };
            }

            if (typeof(IDictionary<string, object>).IsAssignableFrom(type))
            {
                return new CachedMember
                {
                    Found = true,
                    DeclaredType = typeof(object),
                    Getter = instance =>
                    {
                        var map = (IDictionary<string, object>)instance;
                        return map.TryGetValue(name, out object? found) ? found : null;
                    },
                    Setter = (instance, value) =>
                    {
                        var map = (IDictionary<string, object>)instance;
                        map[name] = value!;
                    },
                };
            }

            DynamicMember? dynamicMember = DynamicMember.TryCreate(type, name);
            if (dynamicMember != null)
            {
                return new CachedMember
                {
                    Found = true,
                    DeclaredType = typeof(object),
                    Getter = instance => dynamicMember.GetValue(instance),
                    Setter = dynamicMember.CanSet ? (Action<object, object?>)( (instance, value) => dynamicMember.SetValue(instance, value)) : null,
                };
            }

            return new CachedMember { Found = false };
        }

        private static void SetProperty(PropertyInfo property, object instance, object? value)
        {
            if (!property.CanWrite)
            {
                throw new InvalidOperationException("属性 " + property.Name + " 是只读的。");
            }

            property.SetValue(instance, value, null);
        }

        private static PropertyInfo? FindProperty(Type type, string name)
        {
            PropertyInfo? property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.GetIndexParameters().Length == 0)
            {
                return property;
            }

            return null;
        }

        private static FieldInfo? FindField(Type type, string name)
        {
            return type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
        }

        private System.ComponentModel.PropertyDescriptor? FindTypeDescriptor(object container, string name)
        {
            if (!typeof(System.ComponentModel.ICustomTypeDescriptor).IsAssignableFrom(container.GetType()))
            {
                return null;
            }

            return System.ComponentModel.TypeDescriptor.GetProperties(container).Find(name, false);
        }

        private Type GetMemberType(object container, string name)
        {
            PropertyDescriptor? descriptor = _descriptors.FindDescriptor(container, name);
            if (descriptor != null)
            {
                return descriptor.ValueType;
            }

            CachedMember member = ResolveMember(container, name);
            return member.DeclaredType ?? typeof(object);
        }

        private IndexerAccess? GetIndexer(Type type, bool byKey)
        {
            IndexerCacheEntry entry = _indexerCache.GetOrAdd(type, key => new IndexerCacheEntry());
            if (byKey)
            {
                if (entry.ByKey == null)
                {
                    entry.ByKey = IndexerAccess.TryCreate(type, true);
                }

                return entry.ByKey;
            }

            if (entry.ByIndex == null)
            {
                entry.ByIndex = IndexerAccess.TryCreate(type, false);
            }

            return entry.ByIndex;
        }

        private static Type GetIndexElementType(object container)
        {
            if (container is Array array)
            {
                return array.GetType().GetElementType() ?? typeof(object);
            }

            Type? listType = FindGenericInterface(container.GetType(), typeof(IList<>));
            if (listType != null)
            {
                return listType.GetGenericArguments()[0];
            }

            return typeof(object);
        }

        private static Type GetDictionaryValueType(object container)
        {
            Type? dictionaryType = FindGenericInterface(container.GetType(), typeof(IDictionary<,>));
            if (dictionaryType != null)
            {
                return dictionaryType.GetGenericArguments()[1];
            }

            return typeof(object);
        }

        internal static Type? FindGenericInterface(Type type, Type openGeneric)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == openGeneric)
            {
                return type;
            }

            foreach (Type candidate in type.GetInterfaces())
            {
                if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == openGeneric)
                {
                    return candidate;
                }
            }

            return null;
        }

        private sealed class CachedMember
        {
            public bool Found { get; set; }

            public Type? DeclaredType { get; set; }

            public Func<object, object?>? Getter { get; set; }

            public Action<object, object?>? Setter { get; set; }
        }

        private sealed class IndexerCacheEntry
        {
            public IndexerAccess? ByIndex { get; set; }

            public IndexerAccess? ByKey { get; set; }
        }

        private sealed class IndexerAccess
        {
            public Func<object, object, object?>? Getter { get; private set; }

            public Action<object, object, object?>? Setter { get; private set; }

            public static IndexerAccess? TryCreate(Type type, bool byKey)
            {
                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    ParameterInfo[] parameters = property.GetIndexParameters();
                    if (parameters.Length != 1)
                    {
                        continue;
                    }

                    bool parameterIsIndex = parameters[0].ParameterType == typeof(int);
                    if (parameterIsIndex == byKey)
                    {
                        continue;
                    }

                    PropertyInfo captured = property;
                    return new IndexerAccess
                    {
                        Getter = property.CanRead
                            ? (instance, key) => captured.GetValue(instance, new[] { key })
                            : null,
                        Setter = property.CanWrite
                            ? (Action<object, object, object?>)( (instance, key, value) => captured.SetValue(instance, value, new[] { key }))
                            : null,
                    };
                }

                return null;
            }
        }

        /// <summary>
        /// DynamicObject 的成员访问。运行时用反射调用 TryGetMember/TrySetMember，
        /// 免去对 Microsoft.CSharp 动态绑定运行时的依赖。
        /// </summary>
        private sealed class DynamicMember
        {
            private readonly MethodInfo _tryGetMember;
            private readonly MethodInfo? _trySetMember;
            private readonly GetMemberBinder _getBinder;
            private readonly SetMemberBinder _setBinder;

            private DynamicMember(MethodInfo tryGetMember, MethodInfo? trySetMember, GetMemberBinder getBinder, SetMemberBinder setBinder)
            {
                _tryGetMember = tryGetMember;
                _trySetMember = trySetMember;
                _getBinder = getBinder;
                _setBinder = setBinder;
            }

            public bool CanSet => _trySetMember != null;

            public static DynamicMember? TryCreate(Type type, string name)
            {
                if (!typeof(DynamicObject).IsAssignableFrom(type))
                {
                    return null;
                }

                MethodInfo? tryGetMember = type.GetMethod(
                    "TryGetMember",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(GetMemberBinder), typeof(object).MakeByRefType() },
                    null);

                if (tryGetMember == null)
                {
                    return null;
                }

                MethodInfo? trySetMember = type.GetMethod(
                    "TrySetMember",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(SetMemberBinder), typeof(object) },
                    null);

                return new DynamicMember(
                    tryGetMember,
                    trySetMember,
                    new SingleNameGetBinder(name),
                    new SingleNameSetBinder(name));
            }

            public object? GetValue(object instance)
            {
                object?[] arguments = new object?[] { _getBinder, null };
                _tryGetMember.Invoke(instance, arguments);
                return arguments[1];
            }

            public void SetValue(object instance, object? value)
            {
                if (_trySetMember == null)
                {
                    throw new InvalidOperationException("该动态对象不支持写入成员。");
                }

                _trySetMember.Invoke(instance, new object?[] { _setBinder, value });
            }
        }

        private sealed class SingleNameGetBinder : GetMemberBinder
        {
            public SingleNameGetBinder(string name)
                : base(name, false)
            {
            }

            public override DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject? errorSuggestion)
            {
                return errorSuggestion ?? new DynamicMetaObject(
                    Expression.Constant(null, typeof(object)),
                    BindingRestrictions.GetTypeRestriction(target.Expression, target.LimitType));
            }
        }

        private sealed class SingleNameSetBinder : SetMemberBinder
        {
            public SingleNameSetBinder(string name)
                : base(name, false)
            {
            }

            public override DynamicMetaObject FallbackSetMember(DynamicMetaObject target, DynamicMetaObject value, DynamicMetaObject? errorSuggestion)
            {
                return errorSuggestion ?? new DynamicMetaObject(
                    Expression.Constant(null, typeof(object)),
                    BindingRestrictions.GetTypeRestriction(target.Expression, target.LimitType));
            }
        }
    }
}
