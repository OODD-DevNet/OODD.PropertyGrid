using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace OODD.PropertyModel
{
    /// <summary>描述符构建器的契约。</summary>
    public interface IDescriptorBuilder
    {
        /// <summary>取得实例的属性描述符集合。</summary>
        /// <param name="instance">被描述的实例。</param>
        IReadOnlyList<PropertyDescriptor> GetDescriptors(object instance);

        /// <summary>取得指定类型的属性描述符集合。</summary>
        /// <param name="type">类型。</param>
        /// <param name="instance">可选实例，提供实例相关上下文（如自定义描述符）。</param>
        IReadOnlyList<PropertyDescriptor> GetDescriptors(Type type, object? instance);

        /// <summary>按名字查找描述符，内部名优先，其次外部名。</summary>
        /// <param name="instance">被描述的实例。</param>
        /// <param name="name">名字。</param>
        PropertyDescriptor? FindDescriptor(object instance, string name);
    }

    /// <summary>
    /// 描述符构建器。按"外部契约 → 自定义描述符 → 反射 + 特性 → DataAnnotations → 动态对象"的次序取材。
    /// </summary>
    /// <remarks>
    /// 外部契约排在最前不是为了让注册表"赢"，而是因为自动来源对任何类型都能反射出属性，
    /// 注册表若排在后面就永远轮不到，"给不合规第三方类型打补丁"这件事就成了空话。
    /// </remarks>
    public sealed class DescriptorBuilder : IDescriptorBuilder
    {
        private readonly List<IPropertySourceProvider> _providers = new List<IPropertySourceProvider>();
        private readonly ConcurrentDictionary<Type, PropertyDescriptor[]> _cache =
            new ConcurrentDictionary<Type, PropertyDescriptor[]>();

        /// <summary>创建构建器。</summary>
        public DescriptorBuilder()
        {
        }

        /// <summary>创建构建器并登记一个外部契约提供者。</summary>
        /// <param name="provider">外部契约提供者。</param>
        public DescriptorBuilder(IPropertySourceProvider provider)
        {
            AddProvider(provider);
        }

        /// <summary>登记一个外部契约提供者。</summary>
        /// <param name="provider">外部契约提供者。</param>
        public void AddProvider(IPropertySourceProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            _providers.Add(provider);

            // 契约可能覆盖先前缓存的自动来源。
            _cache.Clear();
        }

        /// <summary>取得实例的属性描述符集合。</summary>
        /// <param name="instance">被描述的实例。</param>
        public IReadOnlyList<PropertyDescriptor> GetDescriptors(object instance)
        {
            if (instance == null)
            {
                throw new ArgumentNullException(nameof(instance));
            }

            return GetDescriptors(instance.GetType(), instance);
        }

        /// <summary>取得指定类型的属性描述符集合。</summary>
        /// <param name="type">类型。</param>
        /// <param name="instance">可选实例。</param>
        public IReadOnlyList<PropertyDescriptor> GetDescriptors(Type type, object? instance)
        {
            if (type == null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            if (instance is ICustomTypeDescriptor || instance is System.Collections.IDictionary ||
                instance is IDictionary<string, object>)
            {
                // 这三类描述符依赖实例本身，缓存会串味：
                // 动态对象的键集每个实例各不相同，按类型缓存会把上一个实例的键带给下一个。
                return Build(type, instance);
            }

            return _cache.GetOrAdd(type, key => Build(key, instance));
        }

        /// <summary>按名字查找描述符，内部名优先，其次外部名。</summary>
        /// <param name="instance">被描述的实例。</param>
        /// <param name="name">名字。</param>
        public PropertyDescriptor? FindDescriptor(object instance, string name)
        {
            if (name == null)
            {
                return null;
            }

            IReadOnlyList<PropertyDescriptor> descriptors = GetDescriptors(instance);
            for (int i = 0; i < descriptors.Count; i++)
            {
                if (descriptors[i].MatchesName(name))
                {
                    return descriptors[i];
                }
            }

            return null;
        }

        private PropertyDescriptor[] Build(Type type, object? instance)
        {
            for (int i = 0; i < _providers.Count; i++)
            {
                IPropertySourceProvider provider = _providers[i];
                if (!provider.CanDescribe(type))
                {
                    continue;
                }

                IReadOnlyList<PropertySchemaEntry> entries = provider.Describe(type);
                var contracted = new List<PropertyDescriptor>(entries.Count);
                for (int e = 0; e < entries.Count; e++)
                {
                    contracted.Add(entries[e].ToDescriptor());
                }

                StableSortByOrder(contracted);
                return contracted.ToArray();
            }

            if (instance is IDictionary<string, object> dynamicMap)
            {
                return BuildDynamic(dynamicMap);
            }

            if (instance is System.Collections.IDictionary)
            {
                // 非泛型字典的键类型不可知，子节点由字典分支直接展开。
                return Array.Empty<PropertyDescriptor>();
            }

            PropertyDescriptorCollection? typeDescriptors = GetTypeDescriptors(type, instance);
            bool custom = instance is ICustomTypeDescriptor;

            var descriptors = new List<PropertyDescriptor>();
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                MethodInfo? getter = property.GetGetMethod(false);
                if (getter == null)
                {
                    continue;
                }

                PropertyDescriptor? descriptor = BuildFromProperty(property, typeDescriptors, custom);
                if (descriptor != null && descriptor.IsBrowsable)
                {
                    descriptors.Add(descriptor);
                }
            }

            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                PropertyDescriptor descriptor = BuildFromField(field);
                if (descriptor.IsBrowsable)
                {
                    descriptors.Add(descriptor);
                }
            }

            StableSortByOrder(descriptors);
            return descriptors.ToArray();
        }

        private static PropertyDescriptor[] BuildDynamic(IDictionary<string, object> map)
        {
            var descriptors = new List<PropertyDescriptor>(map.Count);
            foreach (KeyValuePair<string, object> pair in map)
            {
                descriptors.Add(new PropertyDescriptor(
                    pair.Key,
                    pair.Value?.GetType() ?? typeof(object),
                    displayName: pair.Key,
                    origin: PropertyDescriptorOrigin.Dynamic));
            }

            StableSortByOrder(descriptors);
            return descriptors.ToArray();
        }

        private static PropertyDescriptorCollection? GetTypeDescriptors(Type type, object? instance)
        {
            if (instance is ICustomTypeDescriptor custom)
            {
                return custom.GetProperties();
            }

            if (instance != null)
            {
                return TypeDescriptor.GetProperties(instance);
            }

            return TypeDescriptor.GetProperties(type);
        }

        private static PropertyDescriptor? BuildFromProperty(
            PropertyInfo property,
            PropertyDescriptorCollection? typeDescriptors,
            bool custom)
        {
            System.ComponentModel.PropertyDescriptor? typeDescriptor = null;
            if (typeDescriptors != null)
            {
                typeDescriptor = typeDescriptors.Find(property.Name, false);
            }

            object[] attributes = property.GetCustomAttributes(true);

            string name = property.Name;
            Type valueType = property.PropertyType;

            string displayName = FirstNonEmpty(
                GetTypeDescriptorDisplayName(typeDescriptor, property.Name, custom),
                GetAttributeString<DisplayNameAttribute>(attributes, a => a.DisplayName),
                GetDataAnnotationDisplayName(attributes),
                name);

            string? description = FirstNonEmptyOrNull(
                typeDescriptor?.Description,
                GetAttributeString<DescriptionAttribute>(attributes, a => a.Description),
                GetDataAnnotationDescription(attributes));

            string? category = FirstNonEmptyOrNull(
                typeDescriptor?.Category,
                GetAttributeString<CategoryAttribute>(attributes, a => a.Category));

            bool isReadOnly = (typeDescriptor != null && typeDescriptor.IsReadOnly) ||
                             GetAttributeBool<ReadOnlyAttribute>(attributes, a => a.IsReadOnly) ||
                             GetDataAnnotationNotEditable(attributes);

            bool isBrowsable = (typeDescriptor == null || typeDescriptor.IsBrowsable) &&
                               GetAttributeBool<BrowsableAttribute>(attributes, a => a.Browsable, true);

            object? defaultValue = GetAttributeValue<DefaultValueAttribute>(attributes, a => a.Value);

            int order = GetPropertyOrder(attributes);
            int? annotationOrder = GetDataAnnotationOrder(attributes);
            if (annotationOrder.HasValue)
            {
                order = annotationOrder.Value;
            }

            Type? editorType = GetEditorType(attributes);

            bool isRequired = HasAttribute<RequiredAttribute>(attributes);

            object? minimum = null;
            object? maximum = null;
            RangeAttribute? range = FindAttribute<RangeAttribute>(attributes);
            if (range != null)
            {
                minimum = range.Minimum;
                maximum = range.Maximum;
            }

            string? unit = GetAttributeString<UnitAttribute>(attributes, a => a.Unit);
            bool useThousands = GetAttributeBool<ThousandsSeparatorAttribute>(attributes, a => a.Enabled, false);

            return new PropertyDescriptor(
                name,
                valueType,
                displayName,
                externalName: null,
                description,
                category,
                defaultValue,
                isReadOnly,
                isBrowsable,
                isRequired,
                order,
                editorType,
                unit,
                minimum,
                maximum,
                ResolveOrigin(attributes, custom),
                canWrite: property.CanWrite,
                useThousandsSeparators: useThousands);
        }

        /// <summary>
        /// 取 TypeDescriptor 提供的显示名。
        /// </summary>
        /// <remarks>
        /// 普通 POCO 的 TypeDescriptor 只是把属性名原样回显成显示名，那不是"外部契约给的显示名"，
        /// 不能盖住反射特性与 DataAnnotations 的取值，否则 DataAnnotations 那一档永远轮不到。
        /// 自定义类型描述符是显式契约，它的显示名一律算数。
        /// </remarks>
        private static string? GetTypeDescriptorDisplayName(
            System.ComponentModel.PropertyDescriptor? typeDescriptor,
            string propertyName,
            bool custom)
        {
            if (typeDescriptor == null)
            {
                return null;
            }

            string? display = typeDescriptor.DisplayName;
            if (string.IsNullOrEmpty(display))
            {
                return null;
            }

            if (!custom && string.Equals(display, propertyName, StringComparison.Ordinal))
            {
                return null;
            }

            return display;
        }

        /// <summary>
        /// 判定描述符的来源。
        /// </summary>
        /// <remarks>
        /// 档位按文档 6.2 的次序：自定义类型描述符 → 反射特性 → DataAnnotations。
        /// 反射特性档优先于 DataAnnotations：两者同时出现时，反射那一档说了算。
        /// 什么特性都没有的普通属性仍然算反射来源。
        /// </remarks>
        private static PropertyDescriptorOrigin ResolveOrigin(object[] attributes, bool custom)
        {
            if (custom)
            {
                return PropertyDescriptorOrigin.TypeDescriptor;
            }

            if (HasReflectionMetadata(attributes))
            {
                return PropertyDescriptorOrigin.Reflection;
            }

            if (HasDataAnnotationMetadata(attributes))
            {
                return PropertyDescriptorOrigin.DataAnnotations;
            }

            return PropertyDescriptorOrigin.Reflection;
        }

        private static bool HasReflectionMetadata(object[] attributes)
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                object attribute = attributes[i];
                if (attribute is System.ComponentModel.DisplayNameAttribute ||
                    attribute is System.ComponentModel.DescriptionAttribute ||
                    attribute is System.ComponentModel.CategoryAttribute ||
                    attribute is System.ComponentModel.DefaultValueAttribute ||
                    attribute is System.ComponentModel.ReadOnlyAttribute ||
                    attribute is System.ComponentModel.BrowsableAttribute ||
                    attribute is System.ComponentModel.EditorAttribute ||
                    attribute is System.ComponentModel.TypeConverterAttribute)
                {
                    return true;
                }

                if (string.Equals(attribute.GetType().Name, "PropertyOrderAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasDataAnnotationMetadata(object[] attributes)
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                object attribute = attributes[i];
                if (attribute is System.ComponentModel.DataAnnotations.DisplayAttribute ||
                    attribute is System.ComponentModel.DataAnnotations.RequiredAttribute ||
                    attribute is System.ComponentModel.DataAnnotations.RangeAttribute ||
                    attribute is System.ComponentModel.DataAnnotations.EditableAttribute)
                {
                    return true;
                }

                if (string.Equals(
                    attribute.GetType().FullName,
                    "System.ComponentModel.DataAnnotations.TypeConverterAttribute",
                    StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static PropertyDescriptor BuildFromField(FieldInfo field)
        {
            object[] attributes = field.GetCustomAttributes(true);

            string displayName = FirstNonEmpty(
                GetAttributeString<DisplayNameAttribute>(attributes, a => a.DisplayName),
                GetDataAnnotationDisplayName(attributes),
                field.Name);

            string? description = FirstNonEmptyOrNull(
                GetAttributeString<DescriptionAttribute>(attributes, a => a.Description),
                GetDataAnnotationDescription(attributes));

            string? category = FirstNonEmptyOrNull(
                GetAttributeString<CategoryAttribute>(attributes, a => a.Category));

            bool isReadOnly = GetAttributeBool<ReadOnlyAttribute>(attributes, a => a.IsReadOnly);
            bool isBrowsable = GetAttributeBool<BrowsableAttribute>(attributes, a => a.Browsable, true);
            object? defaultValue = GetAttributeValue<DefaultValueAttribute>(attributes, a => a.Value);
            int order = GetPropertyOrder(attributes);
            string? unit = GetAttributeString<UnitAttribute>(attributes, a => a.Unit);
            bool useThousands = GetAttributeBool<ThousandsSeparatorAttribute>(attributes, a => a.Enabled, false);
            Type? editorType = GetEditorType(attributes);

            object? minimum = null;
            object? maximum = null;
            RangeAttribute? range = FindAttribute<RangeAttribute>(attributes);
            if (range != null)
            {
                minimum = range.Minimum;
                maximum = range.Maximum;
            }

            return new PropertyDescriptor(
                field.Name,
                field.FieldType,
                displayName,
                externalName: null,
                description,
                category,
                defaultValue,
                isReadOnly,
                isBrowsable,
                isRequired: false,
                order,
                editorType,
                unit,
                minimum,
                maximum,
                PropertyDescriptorOrigin.Reflection,
                useThousandsSeparators: useThousands);
        }

        private static void StableSortByOrder(List<PropertyDescriptor> descriptors)
        {
            for (int i = 1; i < descriptors.Count; i++)
            {
                PropertyDescriptor current = descriptors[i];
                int j = i - 1;
                while (j >= 0 && descriptors[j].Order > current.Order)
                {
                    descriptors[j + 1] = descriptors[j];
                    j--;
                }

                descriptors[j + 1] = current;
            }
        }

        private static T? FindAttribute<T>(object[] attributes)
            where T : Attribute
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                if (attributes[i] is T typed)
                {
                    return typed;
                }
            }

            return null;
        }

        private static bool HasAttribute<T>(object[] attributes)
            where T : Attribute
        {
            return FindAttribute<T>(attributes) != null;
        }

        private static string? GetAttributeString<T>(object[] attributes, Func<T, string> selector)
            where T : Attribute
        {
            T? attribute = FindAttribute<T>(attributes);
            return attribute == null ? null : selector(attribute);
        }

        private static bool GetAttributeBool<T>(object[] attributes, Func<T, bool> selector, bool fallback = false)
            where T : Attribute
        {
            T? attribute = FindAttribute<T>(attributes);
            return attribute == null ? fallback : selector(attribute);
        }

        private static object? GetAttributeValue<T>(object[] attributes, Func<T, object?> selector)
            where T : Attribute
        {
            T? attribute = FindAttribute<T>(attributes);
            return attribute == null ? null : selector(attribute);
        }

        private static string? GetDataAnnotationDisplayName(object[] attributes)
        {
            DisplayAttribute? display = FindAttribute<DisplayAttribute>(attributes);
            if (display == null)
            {
                return null;
            }

            string? name = display.GetName();
            return string.IsNullOrEmpty(name) ? null : name;
        }

        private static string? GetDataAnnotationDescription(object[] attributes)
        {
            DisplayAttribute? display = FindAttribute<DisplayAttribute>(attributes);
            if (display == null)
            {
                return null;
            }

            string? description = display.GetDescription();
            return string.IsNullOrEmpty(description) ? null : description;
        }

        private static int? GetDataAnnotationOrder(object[] attributes)
        {
            DisplayAttribute? display = FindAttribute<DisplayAttribute>(attributes);
            if (display == null)
            {
                return null;
            }

            int? order = display.GetOrder();
            return order.HasValue && order.Value != -1 ? order : null;
        }

        private static bool GetDataAnnotationNotEditable(object[] attributes)
        {
            EditableAttribute? editable = FindAttribute<EditableAttribute>(attributes);
            if (editable == null)
            {
                return false;
            }

            // EditableAttribute 的 IsEditable 是受保护字段，不是属性，
            // 这里反射取值，四个目标框架行为一致。
            FieldInfo? field = typeof(EditableAttribute).GetField(
                "IsEditable",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            if (field == null)
            {
                return false;
            }

            object? value = field.GetValue(editable);
            return value is bool flag && !flag;
        }

        private static int GetPropertyOrder(object[] attributes)
        {
            // PropertyOrderAttribute 在 netstandard2.0 里没有对应类型，
            // 用类型名反射取，四个目标框架才能共用同一份实现。
            for (int i = 0; i < attributes.Length; i++)
            {
                object attribute = attributes[i];
                if (!string.Equals(attribute.GetType().Name, "PropertyOrderAttribute", StringComparison.Ordinal))
                {
                    continue;
                }

                PropertyInfo? orderProperty = attribute.GetType().GetProperty("Order");
                if (orderProperty == null)
                {
                    continue;
                }

                object? value = orderProperty.GetValue(attribute, null);
                if (value is int number)
                {
                    return number;
                }
            }

            return 0;
        }

        /// <summary>
        /// 解析编辑器类型。
        /// </summary>
        /// <remarks>
        /// 先看自带的 <see cref="EditorTypeAttribute"/>——它的 <c>EditorType</c> 是公开属性，
        /// 四个目标框架上写法与行为完全一致。
        /// 再退回 <c>System.ComponentModel.EditorAttribute</c>：
        /// 它的 <c>EditorType</c> 在 .NET Framework 上是受保护成员，
        /// 四个目标框架的公开面又各不相同，只能按名字反射取值。
        /// </remarks>
        private static Type? GetEditorType(object[] attributes)
        {
            EditorTypeAttribute? own = FindAttribute<EditorTypeAttribute>(attributes);
            if (own != null) return own.EditorType;

            object? editor = FindAttributeInstance(attributes, "System.ComponentModel.EditorAttribute");
            if (editor == null)
            {
                return null;
            }

            if (ReadMember(editor, "EditorType") is Type editorType)
            {
                return editorType;
            }

            if (ReadMember(editor, "EditorTypeName") is string typeName && typeName.Length > 0)
            {
                return Type.GetType(typeName, false);
            }

            return null;
        }

        private static object? FindAttributeInstance(object[] attributes, string attributeTypeName)
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                if (attributes[i] is Attribute attribute &&
                    string.Equals(attribute.GetType().FullName, attributeTypeName, StringComparison.Ordinal))
                {
                    return attribute;
                }
            }

            return null;
        }

        private static object? ReadMember(object instance, string memberName)
        {
            Type type = instance.GetType();

            PropertyInfo? property = type.GetProperty(
                memberName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property != null && property.GetIndexParameters().Length == 0 && property.CanRead)
            {
                return property.GetValue(instance, null);
            }

            FieldInfo? field = type.GetField(
                memberName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field?.GetValue(instance);
        }

        private static string FirstNonEmpty(params string?[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!string.IsNullOrEmpty(candidates[i]))
                {
                    return candidates[i]!;
                }
            }

            return string.Empty;
        }

        private static string? FirstNonEmptyOrNull(params string?[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!string.IsNullOrEmpty(candidates[i]))
                {
                    return candidates[i];
                }
            }

            return null;
        }
    }
}
