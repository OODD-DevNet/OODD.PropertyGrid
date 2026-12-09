using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 外部契约中的一个属性条目。组态点表、流程算子端口这类外部契约由上层直接给出，
    /// 不经过反射，因此属性名、端口名、类型、默认值、单位、范围、只读都在这里声明。
    /// </summary>
    public sealed class PropertySchemaEntry
    {
        /// <summary>创建条目。</summary>
        /// <param name="name">内部属性名（路径寻址用）。</param>
        /// <param name="valueType">值的类型。</param>
        /// <param name="externalName">外部契约名，与内部属性名解耦。</param>
        /// <param name="displayName">显示名。</param>
        /// <param name="description">描述文本。</param>
        /// <param name="category">分类名。</param>
        /// <param name="defaultValue">默认值。</param>
        /// <param name="isReadOnly">是否只读。</param>
        /// <param name="unit">单位。</param>
        /// <param name="minimum">取值下界。</param>
        /// <param name="maximum">取值上界。</param>
        /// <param name="order">排序号。</param>
        /// <param name="getter">读取委托，给定后读写完全不依赖反射。</param>
        /// <param name="setter">写入委托，给定后读写完全不依赖反射。</param>
        /// <param name="useThousandsSeparators">数值显示是否按千分位分组，缺省否。</param>
        public PropertySchemaEntry(
            string name,
            Type valueType,
            string? externalName = null,
            string? displayName = null,
            string? description = null,
            string? category = null,
            object? defaultValue = null,
            bool isReadOnly = false,
            string? unit = null,
            object? minimum = null,
            object? maximum = null,
            int order = 0,
            Func<object, object?>? getter = null,
            Action<object, object?>? setter = null,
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
            ExternalName = externalName;
            DisplayName = displayName;
            Description = description;
            Category = category;
            DefaultValue = defaultValue;
            IsReadOnly = isReadOnly;
            Unit = unit;
            Minimum = minimum;
            Maximum = maximum;
            Order = order;
            Getter = getter;
            Setter = setter;
            UseThousandsSeparators = useThousandsSeparators;
        }

        /// <summary>内部属性名。</summary>
        public string Name { get; }

        /// <summary>外部契约名。</summary>
        public string? ExternalName { get; }

        /// <summary>显示名。</summary>
        public string? DisplayName { get; }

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

        /// <summary>单位。</summary>
        public string? Unit { get; }

        /// <summary>取值下界。</summary>
        public object? Minimum { get; }

        /// <summary>取值上界。</summary>
        public object? Maximum { get; }

        /// <summary>排序号。</summary>
        public int Order { get; }

        /// <summary>读取委托。</summary>
        public Func<object, object?>? Getter { get; }

        /// <summary>写入委托。</summary>
        public Action<object, object?>? Setter { get; }

        /// <summary>数值显示是否按千分位分组。只影响显示，模型里仍是纯数值。</summary>
        public bool UseThousandsSeparators { get; }

        /// <summary>转成描述符。</summary>
        public PropertyDescriptor ToDescriptor()
        {
            return new PropertyDescriptor(
                Name,
                ValueType,
                DisplayName,
                ExternalName,
                Description,
                Category,
                DefaultValue,
                IsReadOnly,
                isBrowsable: true,
                isRequired: false,
                Order,
                editorType: null,
                Unit,
                Minimum,
                Maximum,
                PropertyDescriptorOrigin.Registry,
                Getter,
                Setter,
                useThousandsSeparators: UseThousandsSeparators);
        }
    }

    /// <summary>
    /// 外部契约的注册入口。供不合规的第三方类型打补丁：注册表命中时优先于自动来源。
    /// </summary>
    public interface IPropertySourceProvider
    {
        /// <summary>该提供者是否描述指定类型。</summary>
        /// <param name="type">待判断的类型。</param>
        bool CanDescribe(Type type);

        /// <summary>给出指定类型的契约条目。</summary>
        /// <param name="type">类型。</param>
        IReadOnlyList<PropertySchemaEntry> Describe(Type type);
    }

    /// <summary>按类型登记契约条目的注册表。</summary>
    public sealed class SchemaPropertySourceProvider : IPropertySourceProvider
    {
        private readonly Dictionary<Type, IReadOnlyList<PropertySchemaEntry>> _schema =
            new Dictionary<Type, IReadOnlyList<PropertySchemaEntry>>();

        /// <summary>创建空注册表。</summary>
        public SchemaPropertySourceProvider()
        {
        }

        /// <summary>用已有契约创建注册表。</summary>
        /// <param name="schema">类型到条目的映射。</param>
        public SchemaPropertySourceProvider(IReadOnlyDictionary<Type, IReadOnlyList<PropertySchemaEntry>> schema)
        {
            if (schema == null)
            {
                throw new ArgumentNullException(nameof(schema));
            }

            foreach (KeyValuePair<Type, IReadOnlyList<PropertySchemaEntry>> pair in schema)
            {
                _schema[pair.Key] = pair.Value;
            }
        }

        /// <summary>登记一个类型的契约。</summary>
        /// <param name="type">类型。</param>
        /// <param name="entries">契约条目。</param>
        public void Register(Type type, IEnumerable<PropertySchemaEntry> entries)
        {
            if (type == null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            _schema[type] = new List<PropertySchemaEntry>(entries);
        }

        /// <summary>该提供者是否描述指定类型。</summary>
        /// <param name="type">待判断的类型。</param>
        public bool CanDescribe(Type type)
        {
            return type != null && _schema.ContainsKey(type);
        }

        /// <summary>给出指定类型的契约条目。</summary>
        /// <param name="type">类型。</param>
        public IReadOnlyList<PropertySchemaEntry> Describe(Type type)
        {
            if (type == null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            if (!_schema.TryGetValue(type, out IReadOnlyList<PropertySchemaEntry>? entries))
            {
                throw new PropertyModelException("类型 " + type.FullName + " 没有登记契约条目。");
            }

            return entries;
        }
    }
}
