using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>描述符的来源，用于诊断与调试。</summary>
    public enum PropertyDescriptorOrigin
    {
        /// <summary>来自反射（属性与字段）。</summary>
        Reflection = 0,

        /// <summary>来自 <c>TypeDescriptor</c> 或 <c>ICustomTypeDescriptor</c>。</summary>
        TypeDescriptor = 1,

        /// <summary>来自 DataAnnotations 特性。</summary>
        DataAnnotations = 2,

        /// <summary>来自动态对象（ExpandoObject / DynamicObject / 字典）。</summary>
        Dynamic = 3,

        /// <summary>来自显式注册表（外部契约）。</summary>
        Registry = 4,
    }

    /// <summary>
    /// 一个属性的描述。描述符只描述"叫什么、什么类型、能不能写、默认值是什么"，
    /// 不持有被描述对象的引用，因此可以在实例之间复用。
    /// </summary>
    public sealed class PropertyDescriptor
    {
        private readonly string? _displayName;
        private readonly bool _expandableOverride;
        private readonly bool _hasExpandableOverride;

        /// <summary>创建描述符。</summary>
        /// <param name="name">内部属性名（路径寻址用的名字）。</param>
        /// <param name="valueType">值的类型。</param>
        /// <param name="displayName">显示名，缺省时依次回退到 <paramref name="externalName"/>、<paramref name="name"/>。</param>
        /// <param name="externalName">外部契约名，与内部属性名解耦。</param>
        /// <param name="description">描述文本。</param>
        /// <param name="category">分类名。</param>
        /// <param name="defaultValue">默认值。</param>
        /// <param name="isReadOnly">是否只读。</param>
        /// <param name="isBrowsable">是否在属性网格中显示。</param>
        /// <param name="isRequired">是否必填。</param>
        /// <param name="order">排序号，小的在前。</param>
        /// <param name="editorType">编辑器类型。</param>
        /// <param name="unit">单位。</param>
        /// <param name="minimum">取值下界。</param>
        /// <param name="maximum">取值上界。</param>
        /// <param name="origin">来源。</param>
        /// <param name="getter">外部契约给定的读取委托，给定后不依赖反射。</param>
        /// <param name="setter">外部契约给定的写入委托，给定后不依赖反射。</param>
        /// <param name="expandable">是否可展开，缺省时按值类型推断。</param>
        /// <param name="canWrite">属性本身有无写入通道；缺省按"有"处理，此时 <paramref name="isReadOnly"/> 一律按显式禁止编辑理解。</param>
        /// <param name="useThousandsSeparators">数值显示是否按千分位分组，缺省否。</param>
        public PropertyDescriptor(
            string name,
            Type valueType,
            string? displayName = null,
            string? externalName = null,
            string? description = null,
            string? category = null,
            object? defaultValue = null,
            bool isReadOnly = false,
            bool isBrowsable = true,
            bool isRequired = false,
            int order = 0,
            Type? editorType = null,
            string? unit = null,
            object? minimum = null,
            object? maximum = null,
            PropertyDescriptorOrigin origin = PropertyDescriptorOrigin.Reflection,
            Func<object, object?>? getter = null,
            Action<object, object?>? setter = null,
            bool? expandable = null,
            bool? canWrite = null,
            bool useThousandsSeparators = false)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (valueType == null)
            {
                throw new ArgumentNullException(nameof(valueType));
            }

            Name = name;
            ValueType = valueType;
            _displayName = displayName;
            ExternalName = externalName;
            Description = description;
            Category = category;
            DefaultValue = defaultValue;
            IsReadOnly = isReadOnly;
            IsBrowsable = isBrowsable;
            IsRequired = isRequired;
            Order = order;
            EditorType = editorType;
            Unit = unit;
            Minimum = minimum;
            Maximum = maximum;
            Origin = origin;
            Getter = getter;
            Setter = setter;
            _hasExpandableOverride = expandable.HasValue;
            _expandableOverride = expandable ?? false;
            CanWriteProperty = canWrite ?? true;
            UseThousandsSeparators = useThousandsSeparators;
        }

        /// <summary>内部属性名，路径寻址使用这个名字。</summary>
        public string Name { get; }

        /// <summary>外部契约名。上层契约（如点表、端口表）用它与内部属性名解耦。</summary>
        public string? ExternalName { get; }

        /// <summary>显示名。</summary>
        public string DisplayName => _displayName ?? ExternalName ?? Name;

        /// <summary>描述文本。</summary>
        public string? Description { get; }

        /// <summary>分类名。</summary>
        public string? Category { get; }

        /// <summary>值的类型。</summary>
        public Type ValueType { get; }

        /// <summary>默认值。</summary>
        public object? DefaultValue { get; }

        /// <summary>是否只读。</summary>
        public bool IsReadOnly { get; }

        /// <summary>
        /// 属性本身能不能写（有没有 setter 或契约写入委托）。
        /// 它和 <see cref="IsReadOnly"/> 必须分开看：只读有两种来路——作者显式禁止编辑，
        /// 和"只有 getter 但拿到的集合对象自己可变"。前者连增删元素都要禁，
        /// 后者只是换不掉整个属性值，按元素增删照旧允许；数组属于需要换整值的，
        /// 所以它的结构操作额外要求这一位为真。
        /// </summary>
        public bool CanWriteProperty { get; }

        /// <summary>是否显示。</summary>
        public bool IsBrowsable { get; }

        /// <summary>是否必填。</summary>
        public bool IsRequired { get; }

        /// <summary>排序号，小的在前。</summary>
        public int Order { get; }

        /// <summary>编辑器类型。</summary>
        public Type? EditorType { get; }

        /// <summary>单位。</summary>
        public string? Unit { get; }

        /// <summary>取值下界。</summary>
        public object? Minimum { get; }

        /// <summary>取值上界。</summary>
        public object? Maximum { get; }

        /// <summary>数值显示是否按千分位分组（如 1234567 → "1,234,567"）。只影响显示，模型里仍是纯数值。</summary>
        public bool UseThousandsSeparators { get; }

        /// <summary>描述符来源。</summary>
        public PropertyDescriptorOrigin Origin { get; }

        /// <summary>外部契约给定的读取委托。</summary>
        public Func<object, object?>? Getter { get; }

        /// <summary>外部契约给定的写入委托。</summary>
        public Action<object, object?>? Setter { get; }

        /// <summary>是否可展开（有子节点）。</summary>
        public bool IsExpandable => _hasExpandableOverride ? _expandableOverride : DescriptorTypeRules.IsExpandable(ValueType);

        /// <summary>是否是集合。</summary>
        public bool IsCollection => DescriptorTypeRules.IsCollection(ValueType);

        /// <summary>是否是字典。</summary>
        public bool IsDictionary => DescriptorTypeRules.IsDictionary(ValueType);

        /// <summary>是否匹配给定名字：内部名优先，其次外部名。</summary>
        /// <param name="name">待匹配的名字。</param>
        public bool MatchesName(string name)
        {
            if (name == null)
            {
                return false;
            }

            if (string.Equals(Name, name, StringComparison.Ordinal))
            {
                return true;
            }

            return ExternalName != null && string.Equals(ExternalName, name, StringComparison.Ordinal);
        }

        /// <summary>返回描述符的简短表示，便于日志。</summary>
        public override string ToString()
        {
            return Name + " (" + ValueType.Name + ")";
        }
    }

    /// <summary>按值类型判断可展开性与集合形态的规则。</summary>
    public static class DescriptorTypeRules
    {
        /// <summary>该类型是否应当展开成子节点。</summary>
        /// <param name="type">值类型。</param>
        public static bool IsExpandable(Type type)
        {
            if (type == null)
            {
                return false;
            }

            if (type.IsPrimitive || type.IsEnum)
            {
                return false;
            }

            if (type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime) ||
                type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid) ||
                type == typeof(Uri))
            {
                return false;
            }

            return true;
        }

        /// <summary>该类型是否是集合（字符串不算）。</summary>
        /// <param name="type">值类型。</param>
        public static bool IsCollection(Type type)
        {
            return type != null && type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);
        }

        /// <summary>该类型是否是字典。</summary>
        /// <param name="type">值类型。</param>
        public static bool IsDictionary(Type type)
        {
            return type != null && typeof(System.Collections.IDictionary).IsAssignableFrom(type);
        }

        /// <summary>
        /// 这个类型能否造出空白值：<see cref="string"/>、值类型、可空类型的底层、
        /// 有无参构造函数的引用类型；<c>object</c>、接口、抽象类造不出。
        /// 会话的造空白值与多态候选登记共用这一份判据——
        /// 判定与执行分家的表现是"画出一个点下去只会报错的按钮"。
        /// </summary>
        /// <param name="type">待判定的类型。</param>
        public static bool IsBlankCreatable(Type type)
        {
            if (type == null)
            {
                return false;
            }

            Type? nullable = Nullable.GetUnderlyingType(type);
            if (nullable != null)
            {
                type = nullable;
            }

            if (type == typeof(string) || type.IsValueType)
            {
                return true;
            }

            if (type.IsInterface || type.IsAbstract || type == typeof(object))
            {
                return false;
            }

            return type.GetConstructor(Type.EmptyTypes) != null;
        }
    }
}
