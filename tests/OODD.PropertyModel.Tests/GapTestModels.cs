using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 排序号特性。模型层按类型名认它，所以四个目标框架都能用同一份实现。
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class PropertyOrderAttribute : Attribute
    {
        /// <summary>创建排序号特性。</summary>
        /// <param name="order">排序号，小的在前。</param>
        public PropertyOrderAttribute(int order)
        {
            Order = order;
        }

        /// <summary>排序号。</summary>
        public int Order { get; }
    }

    /// <summary>身份图用的可观察叶子。它自己数订阅者，用来看"同一实例只有几个通知订阅"。</summary>
    public sealed class GapObservableLeaf : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _changed;
        private int _subscribers;
        private string _value = string.Empty;

        /// <summary>创建叶子。</summary>
        public GapObservableLeaf()
        {
        }

        /// <summary>创建带初值的叶子。</summary>
        /// <param name="value">初值。</param>
        public GapObservableLeaf(string value)
        {
            _value = value;
        }

        /// <summary>当前订阅者数量。</summary>
        public int SubscriberCount => _subscribers;

        /// <summary>被触发过的通知次数。</summary>
        public int RaisedCount { get; private set; }

        /// <summary>可写属性，写入即发通知。</summary>
        public string Value
        {
            get => _value;
            set
            {
                _value = value;
                Raise(nameof(Value));
            }
        }

        /// <summary>属性变化事件，订阅计数由这里维护。</summary>
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                _subscribers++;
                _changed += value;
            }

            remove
            {
                _subscribers--;
                _changed -= value;
            }
        }

        /// <summary>触发一次通知。</summary>
        /// <param name="propertyName">变化的属性名。</param>
        public void Raise(string propertyName)
        {
            RaisedCount++;
            _changed?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>身份图宿主：三个位置指向同一个实例或三个不同实例。</summary>
    public sealed class GapIdentityRoot
    {
        /// <summary>第一个位置。</summary>
        public GapObservableLeaf? First { get; set; }

        /// <summary>第二个位置。</summary>
        public GapObservableLeaf? Second { get; set; }

        /// <summary>第三个位置。</summary>
        public GapObservableLeaf? Third { get; set; }
    }

    /// <summary>
    /// Equals 相等但引用不同的节点。用来区分"引用相等"与"Equals 相等"。
    /// </summary>
    public sealed class GapEqualNode : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _changed;
        private string _value = string.Empty;

        /// <summary>可写属性。</summary>
        public string Value
        {
            get => _value;
            set
            {
                _value = value;
                _changed?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }

        /// <summary>按取值判等的节点：两个取值相同的实例 Equals 相等，但引用不同。</summary>
        public override bool Equals(object? obj)
        {
            return obj is GapEqualNode other && string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        /// <summary>与 Equals 一致的哈希值。</summary>
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <summary>属性变化事件。</summary>
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _changed += value;
            remove => _changed -= value;
        }
    }

    /// <summary>Equals 相等但引用不同的两个节点所在的宿主。</summary>
    public sealed class GapEqualRoot
    {
        /// <summary>左边。</summary>
        public GapEqualNode? Left { get; set; }

        /// <summary>右边。</summary>
        public GapEqualNode? Right { get; set; }
    }

    /// <summary>反射特性来源的模型：把 ComponentModel 那一档的特性都用上。</summary>
    public sealed class GapReflectModel
    {
        /// <summary>显示名、分类、描述、默认值。</summary>
        [DisplayName("友好名")]
        [Description("一段说明文字")]
        [Category("几何")]
        [DefaultValue(7)]
        public int Sized { get; set; }

        /// <summary>只读属性。</summary>
        [ReadOnly(true)]
        public int Locked { get; set; }

        /// <summary>不显示的属性。</summary>
        [Browsable(false)]
        public int Hidden { get; set; }

        /// <summary>带编辑器特性的属性。</summary>
        [Editor(typeof(GapMarkerEditor), typeof(object))]
        public string Converted { get; set; } = string.Empty;

        /// <summary>带排序号的属性。</summary>
        [PropertyOrder(5)]
        public string Ordered { get; set; } = string.Empty;

        /// <summary>什么特性都没有的属性。</summary>
        public string Plain { get; set; } = string.Empty;
    }

    /// <summary>DataAnnotations 来源的模型：那一档的四个特性都用上。</summary>
    public sealed class GapAnnotatedModel
    {
        /// <summary>显示名、描述、排序、必填、取值范围都来自 DataAnnotations。</summary>
        [Display(Name = "注解显示名", Description = "注解描述文字", Order = 7)]
        [Required]
        [Range(1, 10)]
        public int Amount { get; set; }

        /// <summary>只有显示名来自 DataAnnotations。</summary>
        [Display(Name = "仅注解名")]
        public string Named { get; set; } = string.Empty;
    }

    /// <summary>编辑器占位，只用来验证特性被解析到正确的类型。</summary>
    public sealed class GapMarkerEditor
    {
    }

    /// <summary>自定义类型描述符的宿主。CLR 上有同名属性，但显示信息由契约给。</summary>
    public sealed class GapCustomComponent : ICustomTypeDescriptor
    {
        /// <summary>有分类的属性。</summary>
        [DisplayName("反射名")]
        public string Title { get; set; } = string.Empty;

        /// <summary>没有分类的属性。</summary>
        public string Note { get; set; } = string.Empty;

        /// <summary>属性集合。</summary>
        /// <remarks>
        /// 刻意不暴露成公开属性：公开属性会被反射那一档收走，
        /// 分组用例里的行数就会多出一条，这里只留方法。
        /// </remarks>
        private static PropertyDescriptorCollection CreateProperties()
        {
            return new PropertyDescriptorCollection(
                new System.ComponentModel.PropertyDescriptor[]
                {
                    new GapTypeDescriptor("Title", "契约显示名", "契约描述文字", "契约分类"),
                    new GapTypeDescriptor("Note", "备注显示名", "备注描述文字", string.Empty),
                });
        }

        /// <summary>特性集合。</summary>
        public AttributeCollection GetAttributes()
        {
            return new AttributeCollection(Array.Empty<Attribute>());
        }

        /// <summary>类名。</summary>
        public string? GetClassName()
        {
            return nameof(GapCustomComponent);
        }

        /// <summary>组件名。</summary>
        public string? GetComponentName()
        {
            return null;
        }

        /// <summary>转换器。</summary>
        public TypeConverter GetConverter()
        {
            return TypeDescriptor.GetConverter(GetType());
        }

        /// <summary>编辑器。</summary>
        public object? GetEditor(Type editorBaseType)
        {
            return null;
        }

        /// <summary>默认事件。</summary>
        public EventDescriptor? GetDefaultEvent()
        {
            return null;
        }

        /// <summary>默认属性。</summary>
        public System.ComponentModel.PropertyDescriptor? GetDefaultProperty()
        {
            return null;
        }

        /// <summary>事件集合。</summary>
        public EventDescriptorCollection GetEvents()
        {
            return EventDescriptorCollection.Empty;
        }

        /// <summary>按特性过滤的事件集合。</summary>
        public EventDescriptorCollection GetEvents(Attribute[]? attributes)
        {
            return EventDescriptorCollection.Empty;
        }

        /// <summary>属性描述符集合。</summary>
        public PropertyDescriptorCollection GetProperties()
        {
            return CreateProperties();
        }

        /// <summary>按特性过滤的属性描述符集合。</summary>
        public PropertyDescriptorCollection GetProperties(Attribute[]? attributes)
        {
            return CreateProperties();
        }

        /// <summary>属性宿主。</summary>
        public object? GetPropertyOwner(System.ComponentModel.PropertyDescriptor? pd)
        {
            return this;
        }
    }

    /// <summary>自定义类型描述符用的描述符。显示名、描述、分类都由它给。</summary>
    public sealed class GapTypeDescriptor : System.ComponentModel.PropertyDescriptor
    {
        private readonly string _displayName;
        private readonly string _description;
        private readonly string _category;

        /// <summary>创建描述符。</summary>
        /// <param name="name">属性名。</param>
        /// <param name="displayName">显示名。</param>
        /// <param name="description">描述。</param>
        /// <param name="category">分类。</param>
        public GapTypeDescriptor(string name, string displayName, string description, string category)
            : base(name, null)
        {
            _displayName = displayName;
            _description = description;
            _category = category;
        }

        /// <summary>显示名。</summary>
        public override string DisplayName => _displayName;

        /// <summary>描述。</summary>
        public override string Description => _description;

        /// <summary>分类。</summary>
        public override string Category => _category;

        /// <summary>组件类型。</summary>
        public override Type ComponentType => typeof(GapCustomComponent);

        /// <summary>是否只读。</summary>
        public override bool IsReadOnly => false;

        /// <summary>是否显示。</summary>
        public override bool IsBrowsable => true;

        /// <summary>值类型。</summary>
        public override Type PropertyType => typeof(string);

        /// <summary>取值。</summary>
        public override object? GetValue(object? component)
        {
            return component is GapCustomComponent custom
                ? (string.Equals(Name, "Note", StringComparison.Ordinal) ? custom.Note : custom.Title)
                : null;
        }

        /// <summary>写值。</summary>
        public override void SetValue(object? component, object? value)
        {
            if (component is not GapCustomComponent custom)
            {
                return;
            }

            string text = value as string ?? string.Empty;
            if (string.Equals(Name, "Note", StringComparison.Ordinal))
            {
                custom.Note = text;
            }
            else
            {
                custom.Title = text;
            }
        }

        /// <summary>是否支持重置。</summary>
        public override bool CanResetValue(object component)
        {
            return false;
        }

        /// <summary>重置。</summary>
        public override void ResetValue(object component)
        {
        }

        /// <summary>是否需要序列化该值。</summary>
        public override bool ShouldSerializeValue(object? component)
        {
            return false;
        }
    }

    /// <summary>注册表契约的目标类型：反射能看见属性，但契约优先。</summary>
    public sealed class GapContractTarget
    {
        /// <summary>契约里描述的属性。</summary>
        [DisplayName("反射名")]
        public int Internal { get; set; }

        /// <summary>契约里没提的属性，契约生效时不应出现。</summary>
        public int Unmentioned { get; set; }
    }

    /// <summary>行投影用的根对象。</summary>
    public sealed class GapRowRoot
    {
        /// <summary>子对象，默认不展开。</summary>
        public GapRowChild? Child { get; set; }

        /// <summary>只有路径命中的属性：显示名、分类、描述都不含搜索词。</summary>
        /// <remarks>
        /// 取整型是刻意的：字符串节点会被物化出 "Length" 子节点，
        /// 那条子节点的路径也含 "PathNeedle"，命中就不再唯一了。
        /// </remarks>
        [DisplayName("别名一")]
        public int PathNeedle { get; set; }

        /// <summary>只有显示名命中的属性。</summary>
        [DisplayName("ZephyrDisplay")]
        public string DisplayNeedle { get; set; } = string.Empty;

        /// <summary>只有分类命中的属性。</summary>
        [Category("ZephyrCategory")]
        public string CategoryNeedle { get; set; } = string.Empty;

        /// <summary>只有描述命中的属性。</summary>
        [Description("ZephyrDescription")]
        public string DescriptionNeedle { get; set; } = string.Empty;

        /// <summary>两个词都命中的属性。</summary>
        [DisplayName("ZephyrTag AlphaWord")]
        public string BothNeedle { get; set; } = string.Empty;

        /// <summary>只命中第一个词的属性。</summary>
        [DisplayName("ZephyrTag")]
        public string OneNeedle { get; set; } = string.Empty;
    }

    /// <summary>行投影用的子对象。</summary>
    public sealed class GapRowChild
    {
        /// <summary>深处的命中项。</summary>
        [DisplayName("DeepHit")]
        public string Leaf { get; set; } = string.Empty;

        /// <summary>普通叶子。</summary>
        public string Other { get; set; } = string.Empty;
    }

    /// <summary>撤销重做用的根对象。</summary>
    public sealed class GapHistoryRoot
    {
        /// <summary>可写文本。</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>定长数组。</summary>
        public int[] Numbers { get; set; } = new[] { 1, 2, 3 };

        /// <summary>普通列表。</summary>
        public List<string> Names { get; set; } = new List<string> { "a", "b" };

        /// <summary>可观察集合。</summary>
        public ObservableCollection<string> Items { get; set; } = new ObservableCollection<string> { "x", "y" };
    }

    /// <summary>深度上限用的链式模型：每一层只有一个子节点。</summary>
    public sealed class GapChain
    {
        /// <summary>下一层。</summary>
        public GapChain? Next { get; set; }
    }

    /// <summary>子节点数量上限用的模型。</summary>
    public sealed class GapWideModel
    {
        /// <summary>第一个属性。</summary>
        public int A { get; set; }

        /// <summary>第二个属性。</summary>
        public int B { get; set; }

        /// <summary>第三个属性。</summary>
        public int C { get; set; }

        /// <summary>第四个属性。</summary>
        public int D { get; set; }

        /// <summary>第五个属性。</summary>
        public int E { get; set; }

        /// <summary>第六个属性。</summary>
        public int F { get; set; }
    }
}
