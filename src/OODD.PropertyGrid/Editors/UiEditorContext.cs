// 编辑器装配的上下文。
//
// 为什么要有它：网格原先把"造哪个编辑器"写死在一个大方法里——
// 按值类型一个分支，分支里自己去读描述符、去拿弹层服务、去接写回委托。
// 那样加一种编辑器就要改网格，而且外部应用想换一种编辑器没有任何入口。
//
// 上下文把"造编辑器需要知道的一切"打包交给工厂：
// 描述符、当前值、显示文本、只读标志、路径、写回委托、弹层服务、文本引擎。
// 工厂只管造，网格只管传——两边都不再互相长出新的依赖。

using System;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Layer;

namespace OODD.PropertyGrid.Editors
{
    /// <summary>编辑器工厂的输入上下文。</summary>
    public sealed class UiEditorContext
    {
        /// <summary>构造上下文。</summary>
        /// <param name="descriptor">属性描述符，可能为 null（动态对象没有描述符）。</param>
        /// <param name="value">模型里的当前值。</param>
        /// <param name="displayText">当前值格式化后的显示文本。</param>
        /// <param name="isReadOnly">是否只读。</param>
        /// <param name="path">属性路径。</param>
        /// <param name="writeBack">写回委托：把编辑器给的文本交回模型。</param>
        /// <param name="popupService">弹层服务（下拉、日期选择器要用），可能为 null。</param>
        /// <param name="engine">文本引擎。</param>
        /// <param name="reportError">把编辑器自己的校验失败报到网格状态面板。可为 null。</param>
        /// <param name="pathPickerResolver">
        /// 原生路径选择器的**延迟解析器**。必须是委托而不是现成的服务实例：
        /// 编辑器在首帧布局前就造好了，那时 <c>Context.Root</c> 还是 Empty，
        /// 从 <c>Root.Host</c> 取服务只会拿到 null（U7 剪贴板踩过同一个坑）。
        /// 为 null 时路径编辑器不画浏览按钮。
        /// </param>
        /// <param name="asyncPathPickerResolver">
        /// 异步选择器（Avalonia / WinUI / Uno / MAUI 那四条只能异步完成的腿）的延迟解析器。
        /// 与上一个同理由，也必须是委托。两个解析器都为 null 才真的不画按钮。
        /// </param>
        /// <param name="popupServiceResolver">
        /// 弹层服务的延迟解析器。<see cref="PopupService"/> 那个实例是装配期取的，
        /// 而装配发生在首帧布局之前——那时取到的恒为 null（实测：递实例的写法当场就红）。
        /// 需要"点下去那一刻才有效"的服务一律走解析器，路径格收弹层用这一条。
        /// </param>
        public UiEditorContext(
            PropertyDescriptor? descriptor,
            object? value,
            string displayText,
            bool isReadOnly,
            PropertyPath path,
            Action<string> writeBack,
            IPopupService? popupService,
            TextEngine engine,
            Action<string>? reportError = null,
            Func<IUiPathPickerService?>? pathPickerResolver = null,
            Func<IUiAsyncPathPickerService?>? asyncPathPickerResolver = null,
            Func<IPopupService?>? popupServiceResolver = null)
        {
            Descriptor = descriptor;
            Value = value;
            DisplayText = displayText ?? string.Empty;
            IsReadOnly = isReadOnly;
            Path = path;
            WriteBack = writeBack ?? throw new ArgumentNullException(nameof(writeBack));
            PopupService = popupService;
            Engine = engine;
            ReportError = reportError;
            PathPickerResolver = pathPickerResolver;
            AsyncPathPickerResolver = asyncPathPickerResolver;
            PopupServiceResolver = popupServiceResolver;
        }

        /// <summary>
        /// 原生路径选择器的延迟解析器。宿主没接（或还没挂到 Root）时取到 null，
        /// 编辑器据此不画浏览按钮——不画假按钮是硬纪律。
        /// </summary>
        public Func<IUiPathPickerService?>? PathPickerResolver { get; }

        /// <summary>
        /// 异步路径选择器的延迟解析器。为 null 表示宿主只提供同步选择器、或干脆没有。
        /// </summary>
        public Func<IUiAsyncPathPickerService?>? AsyncPathPickerResolver { get; }

        /// <summary>
        /// 编辑器跨字段校验失败的出口（"为什么没写回"要显示给用户）。
        /// 缺省为 null：老工厂不订阅，行为不变。
        /// </summary>
        public Action<string>? ReportError { get; }

        /// <summary>属性描述符。可能为 null——动态对象与外部契约不一定给描述符。</summary>
        public PropertyDescriptor? Descriptor { get; }

        /// <summary>模型里的当前值。</summary>
        public object? Value { get; }

        /// <summary>当前值格式化后的显示文本。</summary>
        public string DisplayText { get; }

        /// <summary>是否只读。</summary>
        public bool IsReadOnly { get; }

        /// <summary>属性路径。写回时用它定位要写的那一个节点。</summary>
        public PropertyPath Path { get; }

        /// <summary>写回委托。把编辑器交出的文本写回模型（走网格那套转换与错误显示）。</summary>
        public Action<string> WriteBack { get; }

        /// <summary>弹层服务。可能为 null——宿主没接弹层时下拉与选择器打不开。</summary>
        public IPopupService? PopupService { get; }

        /// <summary>弹层服务的延迟解析器。装配期取实例会得到 null，见构造函数备注。</summary>
        public Func<IPopupService?>? PopupServiceResolver { get; }

        /// <summary>文本引擎。</summary>
        public TextEngine Engine { get; }

        /// <summary>值的类型。描述符在时取描述符的，否则从当前值反推。</summary>
        public Type? ValueType
        {
            get
            {
                if (Descriptor != null) return Descriptor.ValueType;
                return Value == null ? null : Value.GetType();
            }
        }

        /// <summary>区间的下界（描述符给的）。没有就是 null。</summary>
        public double? Minimum
        {
            get { return ToDouble(Descriptor?.Minimum); }
        }

        /// <summary>区间的上界（描述符给的）。没有就是 null。</summary>
        public double? Maximum
        {
            get { return ToDouble(Descriptor?.Maximum); }
        }

        /// <summary>单位（描述符给的）。没有就是 null。</summary>
        public string? Unit
        {
            get { return Descriptor?.Unit; }
        }

        /// <summary>数值显示是否按千分位分组（描述符给的）。没有描述符就是 false。</summary>
        public bool UseThousandsSeparators
        {
            get { return Descriptor?.UseThousandsSeparators ?? false; }
        }

        private static double? ToDouble(object? value)
        {
            if (value == null) return null;
            if (value is double d) return d;
            if (value is float f) return f;
            if (value is decimal m) return (double)m;
            try
            {
                return Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is InvalidCastException)
            {
                return null;
            }
        }
    }
}
