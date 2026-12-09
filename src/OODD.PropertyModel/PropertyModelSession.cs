using System;
using System.Collections;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 属性模型的会话对象。把值读写、结构算子、撤销栈、节点树绑在一起，
    /// 是上层（网格、编辑器）真正打交道的那一层。
    /// </summary>
    /// <remarks>
    /// 写回一律先落盘再记账：setter 抛异常时值没变、撤销栈也不多一条，
    /// 这是"状态一致"的基本要求，比撤销功能本身更要紧。
    /// </remarks>
    public sealed class PropertyModelSession
    {
        private readonly List<ValueAccessor> _accessors = new List<ValueAccessor>();
        private readonly List<StructureMutatorRouter> _routers = new List<StructureMutatorRouter>();
        private readonly PropertySelection _selection;

        /// <summary>创建单对象会话。</summary>
        /// <param name="root">根对象。</param>
        /// <param name="options">边界参数。</param>
        /// <param name="descriptors">描述符构建器。</param>
        public PropertyModelSession(object root, PropertyModelOptions? options = null, IDescriptorBuilder? descriptors = null)
            : this(new[] { root }, options, descriptors)
        {
        }

        /// <summary>创建多对象会话。</summary>
        /// <param name="roots">根对象集合。</param>
        /// <param name="options">边界参数。</param>
        /// <param name="descriptors">描述符构建器。</param>
        public PropertyModelSession(IEnumerable<object> roots, PropertyModelOptions? options = null, IDescriptorBuilder? descriptors = null)
        {
            if (roots == null)
            {
                throw new ArgumentNullException(nameof(roots));
            }

            Options = options ?? new PropertyModelOptions();
            IDescriptorBuilder builder = descriptors ?? Options.Descriptors ?? new DescriptorBuilder();
            Options.Descriptors = builder;

            _selection = new PropertySelection(roots, builder);
            _accessors.AddRange(_selection.Accessors);
            for (int i = 0; i < _accessors.Count; i++)
            {
                _routers.Add(new StructureMutatorRouter(_accessors[i]));
            }

            Tree = new PropertyNodeTree(_selection.Roots[0], Options, builder);
            Rows = new RowFlattener(Tree);

            // 树上的变化会作废行投影的缓存，下一次读取时按当前状态重算。
            // 展开状态是按路径记的，重算不会把用户已经展开的节点收回去。
            Tree.PathChanged += (sender, args) => Rows.Invalidate();
        }

        /// <summary>边界参数。</summary>
        public PropertyModelOptions Options { get; }

        /// <summary>各根对象的访问器。</summary>
        public IReadOnlyList<ValueAccessor> Accessors => _accessors;

        /// <summary>第一个根对象的访问器。</summary>
        public ValueAccessor Accessor => _accessors[0];

        /// <summary>多对象选择。</summary>
        public PropertySelection Selection => _selection;

        /// <summary>属性节点树。多对象会话下建在第一个根对象上。</summary>
        public PropertyNodeTree Tree { get; }

        /// <summary>行投影器。</summary>
        public RowFlattener Rows { get; }

        /// <summary>撤销栈。</summary>
        public CommandHistory History { get; } = new CommandHistory();

        /// <summary>结构算子。多对象会话下作用于第一个根对象。</summary>
        public IStructureMutator Structure => _routers[0];

        /// <summary>最近一次失败的原因。</summary>
        public PropertyAccessException? LastError { get; private set; }

        /// <summary>写入值。成功时记一条命令，失败时状态不变且不入栈。</summary>
        /// <param name="path">路径。</param>
        /// <param name="value">新值。</param>
        public bool SetValue(PropertyPath path, object? value)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            LastError = null;
            var written = new List<PendingWrite>(_accessors.Count);
            try
            {
                for (int i = 0; i < _accessors.Count; i++)
                {
                    ValueAccessor accessor = _accessors[i];
                    object? oldValue = accessor.GetValue(path);
                    var pending = new PendingWrite(accessor, path, oldValue);
                    try
                    {
                        accessor.SetValue(path, value);
                    }
                    catch (PropertyModelException)
                    {
                        // setter 可能先改了值再抛异常，这一格也要恢复回去，
                        // 否则一次失败的写入会留下半截状态。
                        TryRestore(pending);
                        throw;
                    }

                    written.Add(pending);
                }
            }
            catch (PropertyModelException ex)
            {
                LastError = ex as PropertyAccessException ?? new PropertyAccessException(path, ex.Message, ex);
                Rollback(written);
                return false;
            }

            var commands = new List<IPropertyCommand>(written.Count);
            for (int i = 0; i < written.Count; i++)
            {
                commands.Add(new PropertyValueCommand(
                    written[i].Accessor,
                    new PropertyValueChange(path, written[i].OldValue, value),
                    "设置 " + path));
            }

            History.Push(commands.Count == 1 ? commands[0] : new CompositeCommand("设置 " + path, commands));
            // 0.31 批：Rows.Invalidate 不再连带 BumpRevision（换搜索词不该重建索引）后，
            // 写回的内容版本号由这里显式递增——POCO 模型没有 INPC 通知时，
            // 这是让搜索索引读到新值的唯一失效点；集合增删/Undo/Redo 走 Tree.Refresh 已自带。
            Tree.BumpRevision();
            Rows.Invalidate();
            return true;
        }

        /// <summary>插入集合元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置。</param>
        /// <param name="value">元素值。</param>
        public bool Insert(PropertyPath list, int index, object? value)
        {
            return RunStructure(
                "插入",
                list,
                router => router.Insert(list, index, value),
                router => router.RemoveAt(list, index));
        }

        /// <summary>删除集合元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">元素下标。</param>
        public bool RemoveAt(PropertyPath list, int index)
        {
            object? removed = null;
            bool captured = TryCapture(list, index, ref removed);
            return RunStructure(
                "删除",
                list,
                router => router.RemoveAt(list, index),
                router =>
                {
                    if (captured)
                    {
                        router.Insert(list, index, removed);
                    }
                });
        }

        /// <summary>改变集合长度。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="newLength">新长度。</param>
        public bool Resize(PropertyPath list, int newLength)
        {
            object? previous = null;
            bool captured = TryRead(list, ref previous);
            return RunStructure(
                "调整长度",
                list,
                router => router.Resize(list, newLength),
                router =>
                {
                    if (captured)
                    {
                        // 数组扩容是"造新数组写回"，回退要把原数组原样放回去。
                        router.Accessor.SetValue(list, previous);
                    }
                });
        }

        /// <summary>移动集合元素。</summary>
        /// <param name="list">集合路径。</param>
        /// <param name="from">原下标。</param>
        /// <param name="to">新下标。</param>
        public bool Move(PropertyPath list, int from, int to)
        {
            return RunStructure(
                "移动",
                list,
                router => router.Move(list, from, to),
                router => router.Move(list, to, from));
        }

        /// <summary>写入或新增字典项。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        /// <param name="value">值。</param>
        public bool PutEntry(PropertyPath dictionary, object key, object? value)
        {
            LastError = null;
            IKeyedStructureMutator? keyed = _routers[0].ResolveKeyed(dictionary);
            if (keyed == null)
            {
                LastError = new PropertyAccessException(dictionary, "路径 " + dictionary + " 上的对象不是字典。");
                return false;
            }

            bool existed = keyed.ContainsKey(dictionary, key);
            object? oldValue = existed ? keyed.RemoveKey(dictionary, key) : null;
            try
            {
                keyed.Put(dictionary, key, value);
            }
            catch (PropertyModelException ex)
            {
                LastError = ex as PropertyAccessException ?? new PropertyAccessException(dictionary, ex.Message, ex);
                if (existed)
                {
                    keyed.Put(dictionary, key, oldValue);
                }

                return false;
            }

            History.Push(new StructureCommand(
                "写字典项",
                () => keyed.Put(dictionary, key, value),
                () =>
                {
                    if (existed)
                    {
                        keyed.Put(dictionary, key, oldValue);
                    }
                    else
                    {
                        keyed.RemoveKey(dictionary, key);
                    }
                }));
            Tree.Refresh(dictionary);
            Rows.Invalidate();
            return true;
        }

        /// <summary>删除字典项。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        public bool RemoveKey(PropertyPath dictionary, object key)
        {
            LastError = null;
            IKeyedStructureMutator? keyed = _routers[0].ResolveKeyed(dictionary);
            if (keyed == null)
            {
                LastError = new PropertyAccessException(dictionary, "路径 " + dictionary + " 上的对象不是字典。");
                return false;
            }

            if (!keyed.ContainsKey(dictionary, key))
            {
                return false;
            }

            object? removed = keyed.RemoveKey(dictionary, key);
            History.Push(new StructureCommand(
                "删字典项",
                () => keyed.RemoveKey(dictionary, key),
                () => keyed.Put(dictionary, key, removed)));
            Tree.Refresh(dictionary);
            Rows.Invalidate();
            return true;
        }

        /// <summary>字典里是否含有这个键。</summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">键。</param>
        public bool ContainsKey(PropertyPath dictionary, object key)
        {
            LastError = null;
            IKeyedStructureMutator? keyed = _routers[0].ResolveKeyed(dictionary);
            if (keyed == null) return false;
            return keyed.ContainsKey(dictionary, key);
        }

        /// <summary>字典的键类型；读不到字典时返回 null。</summary>
        /// <param name="dictionary">字典路径。</param>
        public Type? GetDictionaryKeyType(PropertyPath dictionary)
        {
            object? container = TryReadCollection(dictionary);
            return container == null ? null : GetDictionaryGenericArg(container, 0);
        }

        /// <summary>字典的值类型；读不到字典时返回 null。</summary>
        /// <param name="dictionary">字典路径。</param>
        public Type? GetDictionaryValueType(PropertyPath dictionary)
        {
            object? container = TryReadCollection(dictionary);
            return container == null ? null : GetDictionaryGenericArg(container, 1);
        }

        /// <summary>
        /// 新增一个键值对：键由调用方解析好（界面层已校验类型与不重键），
        /// 值按字典的值类型造一个空白默认（字符串空串、数值零值、引用类型走无参构造函数）。
        /// 键已存在则拒绝——"新增"不该静默覆盖既有键。
        /// </summary>
        /// <param name="dictionary">字典路径。</param>
        /// <param name="key">已解析好的键。</param>
        /// <returns>是否真的写进了新键。</returns>
        public bool AddKey(PropertyPath dictionary, object key)
        {
            LastError = null;
            IKeyedStructureMutator? keyed = _routers[0].ResolveKeyed(dictionary);
            if (keyed == null)
            {
                LastError = new PropertyAccessException(dictionary, "路径 " + dictionary + " 上的对象不是字典。");
                return false;
            }

            if (keyed.ContainsKey(dictionary, key))
            {
                LastError = new PropertyAccessException(dictionary, "键 “" + key + "” 已存在。");
                return false;
            }

            Type? valueType = GetDictionaryValueType(dictionary);
            object? value = null;
            if (valueType != null && !CreateBlank(valueType, out value)) value = null;

            return PutEntry(dictionary, key, value);
        }

        /// <summary>取 IDictionary&lt;, &gt; 的第 index 个泛型参数（0＝键，1＝值）；非泛型字典返回 null。</summary>
        private static Type? GetDictionaryGenericArg(object container, int index)
        {
            Type type = container.GetType();
            Type[] args = type.GetGenericArguments();
            if (args.Length == 2) return args[index];

            foreach (Type iface in type.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IDictionary<,>))
                {
                    return iface.GetGenericArguments()[index];
                }
            }

            return null;
        }

        /// <summary>
        /// 集合当前的元素个数。只认数组与 <see cref="ICollection"/>（这两类能快速计数，
        /// 也正是结构算子支持增删的类别）；队列、哈希集这类只能枚举的集合返回 false。
        /// 这是纯查询：不写 <see cref="LastError"/>，界面每帧绑定时都要问它。
        /// </summary>
        /// <param name="list">集合路径。</param>
        /// <param name="count">元素个数。</param>
        /// <returns>能否取到计数。</returns>
        public bool TryGetItemCount(PropertyPath list, out int count)
        {
            if (list == null)
            {
                throw new ArgumentNullException(nameof(list));
            }

            count = 0;
            object? container = TryReadCollection(list);
            if (container is Array array)
            {
                count = array.Length;
                return true;
            }

            if (container is ICollection collection)
            {
                count = collection.Count;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 能否为这个集合造出一个空白元素。界面用它决定"＋"画不画——
        /// 画一个点下去什么也不会多出来的按钮，与没有这个按钮同义。
        /// 与 <see cref="GetCreatableItemTypes"/> 同源：能造当且仅当候选非空。
        /// 纯查询，不写 <see cref="LastError"/>。
        /// </summary>
        /// <param name="list">集合路径。</param>
        public bool CanCreateItemValue(PropertyPath list)
        {
            if (list == null)
            {
                throw new ArgumentNullException(nameof(list));
            }

            return GetCreatableItemTypes(list).Count > 0;
        }

        /// <summary>
        /// 这个集合"新增一项"能造的候选类型，按弹层展示顺序。
        ///
        /// 具体元素类型 → 单候选（就是它自己，历史行为不变）；
        /// 抽象/接口元素类型 → <see cref="PropertyModelOptions.RegisterCreatableItemTypes"/>
        /// 登记的候选（登记时已验过能赋值与可造性，这里再复检一道，坏候选就地剔除而不是爆到界面上）；
        /// 两者都不满足 → 空表，<see cref="CanCreateItemValue"/> 因此为 false。
        /// 纯查询，不写 <see cref="LastError"/>。
        /// </summary>
        /// <param name="list">集合路径。</param>
        public IReadOnlyList<Type> GetCreatableItemTypes(PropertyPath list)
        {
            if (list == null)
            {
                throw new ArgumentNullException(nameof(list));
            }

            Type? elementType = TryReadItemElementType(list);
            if (elementType == null)
            {
                return Array.Empty<Type>();
            }

            if (IsBlankCreatable(elementType))
            {
                return new Type[] { elementType };
            }

            if (!Options.TryGetCreatableItemTypes(elementType, out IReadOnlyList<Type>? registered))
            {
                return Array.Empty<Type>();
            }

            var candidates = new List<Type>(registered.Count);
            foreach (Type itemType in registered)
            {
                if (itemType != null && elementType.IsAssignableFrom(itemType) && IsBlankCreatable(itemType))
                {
                    candidates.Add(itemType);
                }
            }

            return candidates;
        }

        /// <summary>
        /// 造一个指定类型的空白元素插进集合（多态项类型选择器的执行端）。
        /// <paramref name="itemType"/> 必须在 <see cref="GetCreatableItemTypes"/> 的候选表里——
        /// 执行端自己再查一遍候选，不信任调用方传什么就造什么。
        /// 造不出来、不在候选表、位置越界都返回 false 并留下原因；成功时记一条可撤销的命令。
        /// </summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置，等于当前长度时是末尾追加。</param>
        /// <param name="itemType">要造的元素类型。</param>
        /// <returns>是否插入成功。</returns>
        public bool InsertItemOfType(PropertyPath list, int index, Type itemType)
        {
            if (list == null)
            {
                throw new ArgumentNullException(nameof(list));
            }

            if (itemType == null)
            {
                throw new ArgumentNullException(nameof(itemType));
            }

            LastError = null;

            bool allowed = false;
            IReadOnlyList<Type> candidates = GetCreatableItemTypes(list);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i] == itemType)
                {
                    allowed = true;
                    break;
                }
            }

            if (!allowed)
            {
                LastError = new PropertyAccessException(
                    list,
                    "类型 " + itemType.Name + " 不在路径 " + list + " 的可造候选里。");
                return false;
            }

            if (!CreateBlank(itemType, out object? value))
            {
                value = null;
                LastError = new PropertyAccessException(
                    list,
                    "元素类型 " + itemType.Name + " 造不出空白值（需要无参构造函数）。");
                return false;
            }

            if (!TryGetItemCount(list, out int count))
            {
                return false;
            }

            if (index < 0 || index > count)
            {
                LastError = new PropertyAccessException(
                    list,
                    "插入位置 " + index + " 越界，当前元素数为 " + count + "。");
                return false;
            }

            return Insert(list, index, value);
        }

        /// <summary>
        /// 按元素类型造一个「空白元素」，供界面层的"新增一项"使用。
        /// 字符串是空串、数值是零值、可空类型取其底层的零值（数组不接受 null 元素，
        /// 统一按零值走同一条写回路径）、引用类型需要无参构造函数。
        /// 造不出来时返回 false 并留下原因，不会塞一个 null 进集合。
        /// </summary>
        /// <param name="list">集合路径。</param>
        /// <param name="value">空白元素值。</param>
        /// <returns>能否造出空白元素。</returns>
        public bool TryCreateItemValue(PropertyPath list, out object? value)
        {
            if (list == null)
            {
                throw new ArgumentNullException(nameof(list));
            }

            LastError = null;
            value = null;
            object? container = ReadCollection(list);
            if (container == null && LastError != null)
            {
                return false;
            }

            if (container == null)
            {
                LastError = new PropertyAccessException(list, "路径 " + list + " 上的集合为 null，无法新增元素。");
                return false;
            }

            Type? elementType = _accessors[0].GetChildType(container, PathSegment.ForIndex(0));
            if (elementType == null || !CreateBlank(elementType, out value))
            {
                value = null;
                LastError = new PropertyAccessException(
                    list,
                    "元素类型 " + (elementType?.Name ?? "未知") + " 造不出空白值（需要无参构造函数）。");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 在指定位置插入一个空白元素。造不出空白元素、路径不是可计数的集合、
        /// 位置越界都返回 false 并留下原因；成功时记一条可撤销的命令。
        /// </summary>
        /// <param name="list">集合路径。</param>
        /// <param name="index">插入位置，等于当前长度时是末尾追加。</param>
        /// <returns>是否插入成功。</returns>
        public bool InsertBlankItem(PropertyPath list, int index)
        {
            object? item;
            if (!TryCreateItemValue(list, out item))
            {
                return false;
            }

            int count;
            if (!TryGetItemCount(list, out count))
            {
                return false;
            }

            if (index < 0 || index > count)
            {
                LastError = new PropertyAccessException(
                    list,
                    "插入位置 " + index + " 越界，当前元素数为 " + count + "。");
                return false;
            }

            return Insert(list, index, item);
        }

        /// <summary>就地构造 null 子对象。</summary>
        /// <param name="nullableNode">指向 null 节点的路径。</param>
        public PropertyPath? CreateInstance(PropertyPath nullableNode)
        {
            LastError = null;
            PropertyPath? created = _routers[0].CreateInstance(nullableNode);
            if (created != null)
            {
                // 造出来的实例要让树上这一格重新物化一次，否则界面还显示 null，
                // 行投影也还是那一个空格子。
                Tree.Refresh(nullableNode);
                Rows.Invalidate();
            }

            return created;
        }

        /// <summary>撤销一步。</summary>
        public bool Undo()
        {
            bool result = History.Undo();
            if (result)
            {
                Rows.Invalidate();
                Tree.Refresh();
            }

            return result;
        }

        /// <summary>重做一步。</summary>
        public bool Redo()
        {
            bool result = History.Redo();
            if (result)
            {
                Rows.Invalidate();
                Tree.Refresh();
            }

            return result;
        }

        private bool RunStructure(
            string description,
            PropertyPath list,
            Action<StructureMutatorRouter> action,
            Action<StructureMutatorRouter> revert)
        {
            LastError = null;
            try
            {
                for (int i = 0; i < _routers.Count; i++)
                {
                    action(_routers[i]);
                }
            }
            catch (PropertyModelException ex)
            {
                LastError = ex as PropertyAccessException ?? new PropertyAccessException(list, ex.Message, ex);
                return false;
            }

            History.Push(new StructureCommand(
                description + " " + list,
                () =>
                {
                    for (int i = 0; i < _routers.Count; i++)
                    {
                        action(_routers[i]);
                    }
                },
                () =>
                {
                    for (int i = 0; i < _routers.Count; i++)
                    {
                        revert(_routers[i]);
                    }
                }));

            // 结构算子改的是"有哪些子节点"，不是某个子节点的值：
            // 树上这一格的惰性子视图按下标缓存过节点，增删之后下标对应的元素整体错位，
            // 必须把这一格的子树重建一次，否则界面显示的还是旧顺序。
            Tree.Refresh(list);
            Rows.Invalidate();
            return true;
        }

        private bool TryCapture(PropertyPath list, int index, ref object? captured)
        {
            try
            {
                captured = _accessors[0].GetValue(list.AppendIndex(index));
                return true;
            }
            catch (PropertyModelException)
            {
                return false;
            }
        }

        private bool TryRead(PropertyPath list, ref object? value)
        {
            try
            {
                value = _accessors[0].GetValue(list);
                return true;
            }
            catch (PropertyModelException)
            {
                return false;
            }
        }

        /// <summary>读路径上的集合对象。读取失败时留下 LastError 并返回 null。</summary>
        private object? ReadCollection(PropertyPath list)
        {
            try
            {
                return _accessors[0].GetValue(list);
            }
            catch (PropertyModelException ex)
            {
                LastError = ex as PropertyAccessException ?? new PropertyAccessException(list, ex.Message, ex);
                return null;
            }
        }

        /// <summary>
        /// 读路径上的集合对象，纯查询版：读不到就返回 null，不碰 <see cref="LastError"/>。
        /// 界面每帧绑定都要问个数与能不能新增，问一次就把状态栏的报错清掉是说谎。
        /// </summary>
        private object? TryReadCollection(PropertyPath list)
        {
            try
            {
                return _accessors[0].GetValue(list);
            }
            catch (PropertyModelException)
            {
                return null;
            }
        }

        /// <summary>集合的元素类型；读不到集合时返回 null。</summary>
        private Type? TryReadItemElementType(PropertyPath list)
        {
            object? container = TryReadCollection(list);
            if (container == null)
            {
                return null;
            }

            try
            {
                return _accessors[0].GetChildType(container, PathSegment.ForIndex(0));
            }
            catch (PropertyModelException)
            {
                return null;
            }
        }

        /// <summary>
        /// 这个类型能否造出空白值：见 <see cref="DescriptorTypeRules.IsBlankCreatable"/>。
        /// </summary>
        private static bool IsBlankCreatable(Type type)
        {
            return DescriptorTypeRules.IsBlankCreatable(type);
        }

        /// <summary>按类型造一个零值/空串/新实例；造不出来返回 false。</summary>
        private static bool CreateBlank(Type type, out object? value)
        {
            value = null;
            if (!IsBlankCreatable(type))
            {
                return false;
            }

            Type? nullable = Nullable.GetUnderlyingType(type);
            if (nullable != null)
            {
                // 可空元素填底层零值：数组不接受 null 元素值类型，
                // 而且显示 null 的一格在界面上没法直接改，给个零值才接得上后续编辑。
                type = nullable;
            }

            if (type == typeof(string))
            {
                value = string.Empty;
                return true;
            }

            try
            {
                value = Activator.CreateInstance(type);
                return value != null;
            }
            catch (MissingMethodException)
            {
                return false;
            }
            catch (MemberAccessException)
            {
                return false;
            }
        }

        private void Rollback(List<PendingWrite> written)
        {
            for (int i = written.Count - 1; i >= 0; i--)
            {
                TryRestore(written[i]);
            }
        }

        private static void TryRestore(PendingWrite pending)
        {
            try
            {
                pending.Accessor.SetValue(pending.Path, pending.OldValue);
            }
            catch (PropertyModelException)
            {
                // 回退本身失败时只能继续往前退，尽量把已写的部分复位。
            }
        }

        private sealed class PendingWrite
        {
            public PendingWrite(ValueAccessor accessor, PropertyPath path, object? oldValue)
            {
                Accessor = accessor;
                Path = path;
                OldValue = oldValue;
            }

            public ValueAccessor Accessor { get; }

            public PropertyPath Path { get; }

            public object? OldValue { get; }
        }
    }
}
