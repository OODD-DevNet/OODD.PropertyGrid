using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 一个被编辑的根对象及其描述符。属性网格的输入单位就是它。
    /// </summary>
    public sealed class PropertySource
    {
        private readonly IDescriptorBuilder _descriptors;

        /// <summary>创建属性源。</summary>
        /// <param name="instance">根对象。</param>
        /// <param name="descriptors">描述符构建器，缺省时新建一个。</param>
        public PropertySource(object instance, IDescriptorBuilder? descriptors = null)
        {
            if (instance == null)
            {
                throw new ArgumentNullException(nameof(instance));
            }

            Instance = instance;
            _descriptors = descriptors ?? new DescriptorBuilder();
        }

        /// <summary>根对象。</summary>
        public object Instance { get; }

        /// <summary>根对象的描述符集合。</summary>
        public IReadOnlyList<PropertyDescriptor> Descriptors => _descriptors.GetDescriptors(Instance);

        /// <summary>显示名。</summary>
        public string DisplayName
        {
            get
            {
                IReadOnlyList<PropertyDescriptor> descriptors = Descriptors;
                for (int i = 0; i < descriptors.Count; i++)
                {
                    if (!string.IsNullOrEmpty(descriptors[i].Category))
                    {
                        return descriptors[i].Category!;
                    }
                }

                return Instance.GetType().Name;
            }
        }

        /// <summary>按名字查找描述符。</summary>
        /// <param name="name">名字，内部名优先，其次外部名。</param>
        public PropertyDescriptor? FindDescriptor(string name)
        {
            return _descriptors.FindDescriptor(Instance, name);
        }
    }
}
