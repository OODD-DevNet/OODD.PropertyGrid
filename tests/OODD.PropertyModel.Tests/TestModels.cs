using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace OODD.PropertyModel.Tests
{
    /// <summary>五层嵌套的最内层。</summary>
    public sealed class Level5
    {
        /// <summary>叶子上的值。</summary>
        public string Value { get; set; } = string.Empty;
    }

    /// <summary>第四层。</summary>
    public sealed class Level4
    {
        /// <summary>第五层。</summary>
        public Level5? Level5 { get; set; }
    }

    /// <summary>第三层。</summary>
    public sealed class Level3
    {
        /// <summary>第四层。</summary>
        public Level4? Level4 { get; set; }
    }

    /// <summary>第二层。</summary>
    public sealed class Level2
    {
        /// <summary>第三层。</summary>
        public Level3? Level3 { get; set; }
    }

    /// <summary>第一层，作为根对象。</summary>
    public sealed class Level1
    {
        /// <summary>第二层。</summary>
        public Level2? Level2 { get; set; }
    }

    /// <summary>带集合与字典的根对象。</summary>
    public sealed class ContainerRoot
    {
        /// <summary>定长数组。</summary>
        public int[] Numbers { get; set; } = new[] { 1, 2, 3 };

        /// <summary>可变列表，没有改变长度的能力。</summary>
        public List<string> Names { get; set; } = new List<string> { "a" };

        /// <summary>可观察集合，移序走它自己的 Move。</summary>
        public ObservableCollection<string> Items { get; set; } = new ObservableCollection<string> { "x", "y" };

        /// <summary>字典，键是身份。</summary>
        public Dictionary<string, decimal> Map { get; set; } = new Dictionary<string, decimal> { { "k1", 1.5m } };
    }

    /// <summary>自引用对象，用于回环检测。</summary>
    public sealed class CycleRoot
    {
        /// <summary>普通子对象，用来对照"不是回环的节点确实有子节点"。</summary>
        public CycleChild? Child { get; set; }

        /// <summary>指回自身的引用。</summary>
        public CycleRoot? Self { get; set; }
    }

    /// <summary>回环测试里的普通子对象。</summary>
    public sealed class CycleChild
    {
        /// <summary>孙对象。</summary>
        public CycleGrandChild? GrandChild { get; set; }
    }

    /// <summary>回环测试里的孙对象。</summary>
    public sealed class CycleGrandChild
    {
        /// <summary>叶子文本。</summary>
        public string Text { get; set; } = string.Empty;
    }

    /// <summary>可构造的空子对象宿主。</summary>
    public sealed class NullChildRoot
    {
        /// <summary>待构造的空子对象。</summary>
        public NullChild? Child { get; set; }

        /// <summary>声明为接口的空子对象，没有可构造的具体类型。</summary>
        public IUnconstructable? Abstract { get; set; }
    }

    /// <summary>可以就地构造的空子对象。</summary>
    public sealed class NullChild
    {
        /// <summary>构造后的标记值。</summary>
        public string Marker { get; set; } = string.Empty;
    }

    /// <summary>无法就地构造的接口。</summary>
    public interface IUnconstructable
    {
        /// <summary>接口成员。</summary>
        string Name { get; }
    }

    /// <summary>多对象选择的公共基类。</summary>
    public class MultiBase
    {
        /// <summary>共有属性。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>共有数值属性。</summary>
        public int Level { get; set; }
    }

    /// <summary>左侧对象，多一个左侧专有属性。</summary>
    public sealed class MultiLeft : MultiBase
    {
        /// <summary>左侧专有属性。</summary>
        public string ExtraLeft { get; set; } = string.Empty;
    }

    /// <summary>右侧对象，多一个右侧专有属性。</summary>
    public sealed class MultiRight : MultiBase
    {
        /// <summary>右侧专有属性。</summary>
        public string ExtraRight { get; set; } = string.Empty;
    }

    /// <summary>写入总是失败的宿主。</summary>
    public sealed class FailingRoot
    {
        private readonly bool _rejectForbidden;
        private string _rejected = string.Empty;
        private string _halfApplied = string.Empty;

        /// <summary>创建默认宿主，拒绝"禁止"这个值。</summary>
        public FailingRoot()
            : this(true)
        {
        }

        /// <summary>创建宿主。</summary>
        /// <param name="rejectForbidden">是否拒绝"禁止"这个值。</param>
        public FailingRoot(bool rejectForbidden)
        {
            _rejectForbidden = rejectForbidden;
        }

        /// <summary>拒绝特定值的 setter，失败时值保持不变。</summary>
        public string Rejected
        {
            get => _rejected;
            set
            {
                if (_rejectForbidden && value == "禁止")
                {
                    throw new InvalidOperationException("这个值不被接受。");
                }

                _rejected = value;
            }
        }

        /// <summary>
        /// 先赋值再抛异常的 setter，用来检验失败写入是否留半截状态。
        /// 只在写入 <see cref="RejectAfterAssign"/> 时抛——每次赋值都抛的话，
        /// 连"设原值"这一下都做不成，用例就自相矛盾了。
        /// </summary>
        public string HalfApplied
        {
            get => _halfApplied;
            set
            {
                _halfApplied = value;
                if (value == RejectAfterAssign)
                {
                    throw new InvalidOperationException("赋值之后才失败。");
                }
            }
        }

        /// <summary>会让 <see cref="HalfApplied"/> 先赋值再抛异常的那个值。</summary>
        public const string RejectAfterAssign = "新值";
    }

    /// <summary>可观察的叶子对象，同时充当身份图与后台通知的观测点。</summary>
    public sealed class ObservableLeaf : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _changed;
        private int _subscribers;
        private string _value = string.Empty;

        /// <summary>创建叶子。</summary>
        public ObservableLeaf()
        {
        }

        /// <summary>创建带初值的叶子。</summary>
        /// <param name="value">初值。</param>
        public ObservableLeaf(string value)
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
    public sealed class IdentityRoot
    {
        /// <summary>第一个位置。</summary>
        public ObservableLeaf? First { get; set; }

        /// <summary>第二个位置。</summary>
        public ObservableLeaf? Second { get; set; }

        /// <summary>第三个位置。</summary>
        public ObservableLeaf? Third { get; set; }
    }

    /// <summary>带特性标注的属性宿主。</summary>
    public sealed class AnnotatedRoot
    {
        /// <summary>有显示名、分类、描述、默认值。</summary>
        [DisplayName("友好名")]
        [Category("几何")]
        [Description("一段说明文字")]
        [DefaultValue(7)]
        public int Sized { get; set; }

        /// <summary>只读属性。</summary>
        [ReadOnly(true)]
        public int Locked { get; set; }

        /// <summary>不显示的属性。</summary>
        [Browsable(false)]
        public int Hidden { get; set; }
    }

    /// <summary>外部契约的目标类型：反射能看见属性，但契约优先。</summary>
    public sealed class ContractTarget
    {
        /// <summary>契约里描述的属性。</summary>
        public int InternalValue { get; set; }

        /// <summary>契约里没提的属性，契约生效时不应出现。</summary>
        public int Unmentioned { get; set; }
    }

    /// <summary>非 IList 的可枚举集合宿主：队列 / 栈 / 集合 / 链表，用来验证库能按枚举逐个展开。</summary>
    public sealed class EnumerableRoot
    {
        /// <summary>队列（不是 IList）。</summary>
        public Queue<Level5> NodeQueue { get; set; } = new Queue<Level5>();

        /// <summary>栈（不是 IList）。</summary>
        public Stack<Level5> NodeStack { get; set; } = new Stack<Level5>();

        /// <summary>集合（不是 IList）。</summary>
        public HashSet<Level5> NodeSet { get; set; } = new HashSet<Level5>();

        /// <summary>链表（不是 IList）。</summary>
        public LinkedList<Level5> NodeChain { get; set; } = new LinkedList<Level5>();

        /// <summary>普通属性，用作对照。</summary>
        public string Plain { get; set; } = string.Empty;
    }
}
