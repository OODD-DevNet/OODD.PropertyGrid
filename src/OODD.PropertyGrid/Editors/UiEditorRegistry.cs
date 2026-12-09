// 编辑器注册表。
//
// 为什么要有它：网格原先把"造哪个编辑器"写死在一个大方法里——按值类型一个分支，
// 分支里自己去读描述符、去拿弹层服务、去接写回委托。加一种编辑器就要改网格，
// 而外部应用想换一种编辑器根本没有入口（描述符里的 EditorType 解析了却没人读）。
//
// 注册表把这件事变成数据：
//   · 按**值类型**注册工厂——数值、日期、颜色……各管各的。
//   · 按**编辑器类型**注册工厂——描述符里的 EditorType 命中这里，
//     这就是 EditorAttribute 的消费者（原先的"元数据有、消费者无"到此消掉）。
//   · 两者都没命中时返回 null，网格退回自己的老分支——注册表是增强，不是接管。
//
// 查找顺序：描述符指定的编辑器类型优先，其次值类型。
// 描述符优先是因为那是使用者的显式意图；值类型是兜底，是默认值而不是命令。

using System;
using System.Collections.Generic;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;

namespace OODD.PropertyGrid.Editors
{
    /// <summary>编辑器注册表。按值类型或编辑器类型提供工厂。</summary>
    public sealed class UiEditorRegistry
    {
        private readonly Dictionary<Type, Func<UiEditorContext, UiWidget?>> _byValueType
            = new Dictionary<Type, Func<UiEditorContext, UiWidget?>>();

        private readonly Dictionary<Type, Func<UiEditorContext, UiWidget?>> _byEditorType
            = new Dictionary<Type, Func<UiEditorContext, UiWidget?>>();

        /// <summary>按值类型注册工厂。同类型重复注册时后者覆盖前者。</summary>
        /// <param name="valueType">值类型（可空类型按其基础类型登记）。</param>
        /// <param name="factory">工厂。返回 null 表示这一格仍走网格的老分支。</param>
        public void RegisterValueType(Type valueType, Func<UiEditorContext, UiWidget?> factory)
        {
            if (valueType == null) throw new ArgumentNullException(nameof(valueType));
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            _byValueType[valueType] = factory;
        }

        /// <summary>
        /// 按编辑器类型注册工厂。描述符里的 <c>EditorType</c> 命中这里时用它。
        /// </summary>
        /// <param name="editorType">编辑器类型（通常是描述符里 <c>EditorType</c> 指定的那个）。</param>
        /// <param name="factory">工厂。返回 null 表示这一格仍走网格的老分支。</param>
        public void RegisterEditorType(Type editorType, Func<UiEditorContext, UiWidget?> factory)
        {
            if (editorType == null) throw new ArgumentNullException(nameof(editorType));
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            _byEditorType[editorType] = factory;
        }

        /// <summary>按编辑器类型注册工厂（泛型版）。</summary>
        /// <typeparam name="TEditor">编辑器类型。</typeparam>
        /// <param name="factory">工厂。</param>
        public void RegisterEditorType<TEditor>(Func<UiEditorContext, UiWidget?> factory)
            where TEditor : class
        {
            RegisterEditorType(typeof(TEditor), factory);
        }

        /// <summary>是否已为该值类型注册了工厂。</summary>
        /// <param name="valueType">值类型。</param>
        public bool HasValueType(Type? valueType)
        {
            return valueType != null && _byValueType.ContainsKey(valueType);
        }

        /// <summary>
        /// 造一个编辑器。命中不了返回 null——调用方据此退回自己的分支。
        /// </summary>
        /// <param name="context">编辑器上下文。</param>
        public UiWidget? Create(UiEditorContext context)
        {
            if (context == null) return null;

            // 一、描述符指定的编辑器类型优先：使用者的显式意图压过默认值。
            Type? editorType = context.Descriptor?.EditorType;
            if (editorType != null)
            {
                Func<UiEditorContext, UiWidget?>? factory;
                if (_byEditorType.TryGetValue(editorType, out factory))
                {
                    return factory(context);
                }
            }

            // 二、按值类型找。可空类型先按基础类型找。
            Type? valueType = context.ValueType;
            if (valueType == null) return null;

            Func<UiEditorContext, UiWidget?>? byValue;
            if (_byValueType.TryGetValue(valueType, out byValue))
            {
                return byValue(context);
            }

            Type? underlying = Nullable.GetUnderlyingType(valueType);
            if (underlying != null && _byValueType.TryGetValue(underlying, out byValue))
            {
                return byValue(context);
            }

            return null;
        }

        /// <summary>
        /// 默认注册表：数值走 <see cref="NumericEditor"/>，日期时间走 <see cref="DateTimeEditor"/>，
        /// 时间跨度默认走 <see cref="DurationEditor"/>（友好中文），<see cref="TimeSpanEditor"/> 降为选装，
        /// GUID 与 Uri 各有各的编辑器。
        ///
        /// 只登记这些是刻意的——v1 编辑器清单里其它类型现在还走文本框，
        /// 它们的专用编辑器要在各自的增量里补上，一次只铺一种，
        /// 铺完一种就有一组正/负对照钉住它。
        /// </summary>
        public static UiEditorRegistry CreateDefault()
        {
            var registry = new UiEditorRegistry();

            registry.RegisterValueType(typeof(byte), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(sbyte), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(short), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(ushort), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(int), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(uint), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(long), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(ulong), context => CreateNumeric(context, true));
            registry.RegisterValueType(typeof(float), context => CreateNumeric(context, false));
            registry.RegisterValueType(typeof(double), context => CreateNumeric(context, false));
            registry.RegisterValueType(typeof(decimal), context => CreateNumeric(context, false));

            registry.RegisterValueType(typeof(DateTime), context => CreateDateTime(context, false));
            registry.RegisterValueType(typeof(DateTimeOffset), context => CreateDateTime(context, true));

            // 时间跨度默认走友好中文的 DurationEditor；需要原 "c" 常量格式时，
            // 用 [EditorType(typeof(TimeSpanEditor))] 显式选装（下面按编辑器类型注册）。
            registry.RegisterValueType(typeof(TimeSpan), context => CreateDuration(context));

            registry.RegisterValueType(typeof(Guid), context => CreateGuid(context));
            registry.RegisterValueType(typeof(Uri), context => CreateUri(context));

            // 颜色：System.Drawing.Color 与 SkiaSharp 的 SKColor 各走一个工厂。
            // 两者在模型层都已经支持十六进制双向（PropertyValueConverter），
            // 编辑器这一侧也统一用 "#AARRGGBB" 说话——两条路不出现第二种写法。
            registry.RegisterValueType(typeof(Color), context => CreateColor(context));
            registry.RegisterValueType(typeof(SKColor), context => CreateColor(context));

            // 增量五：多字段编辑器——点 / 尺寸 / 矩形 / 二维向量 / 区间。
            // 各字段复用 TextCell 的状态机，提交时拼成与转换器同口径的 "x, y" 文本，
            // 因此网格的写回（TryConvert）无需改动；区间额外带 Min ≤ Max 校验。
            registry.RegisterValueType(typeof(Point), context => CreateMultiField(() => new PointEditor(string.Empty, context.DisplayText), context));
            registry.RegisterValueType(typeof(Size), context => CreateMultiField(() => new SizeEditor(string.Empty, context.DisplayText), context));
            registry.RegisterValueType(typeof(Rectangle), context => CreateMultiField(() => new RectangleEditor(string.Empty, context.DisplayText), context));
            registry.RegisterValueType(typeof(PointF), context => CreateMultiField(() => new PointFEditor(string.Empty, context.DisplayText), context));
            registry.RegisterValueType(typeof(Vector2D), context => CreateMultiField(() => new VectorEditor(string.Empty, context.DisplayText), context));
            registry.RegisterValueType(typeof(IntRange), context => CreateMultiField(() => new RangeEditor(string.Empty, context.DisplayText), context));

            // 增量七 · 字体：三段式文本（族名, 字号, 样式），与多字段编辑器同口径。
            registry.RegisterValueType(typeof(FontSpec), context => CreateMultiField(() => new FontEditor(string.Empty, context.DisplayText), context));

            // 多行文本：不按值类型登记（string 仍走单行 TextEditor），只按描述符的 EditorType 接入。
            // 模型层用 [EditorType(typeof(MultiLineTextEditor))] 把某个 string 属性显式标记为多行。
            registry.RegisterEditorType<MultiLineTextEditor>(context => CreateMultiLine(context));

            // 增量七 · 路径：同样按 EditorType 分派（string 不能被整体接管）。
            // 两种编辑器类型分别代表"挑文件"与"挑目录"，省掉在描述符里另开一个 Kind 字段。
            // Picker 由宿主注入；没接选择器的腿上编辑器不画浏览按钮。
            registry.RegisterEditorType<FilePathEditor>(context =>
                CreatePath(context, () => new FilePathEditor(string.Empty, context.DisplayText)));
            registry.RegisterEditorType<DirectoryPathEditor>(context =>
                CreatePath(context, () => new DirectoryPathEditor(string.Empty, context.DisplayText)));

            // 时间跨度选装：需要原 "c" 常量格式（"3.00:00:00"）而非友好中文时显式选装。
            registry.RegisterEditorType<TimeSpanEditor>(context => CreateTimeSpan(context));

            return registry;
        }

        private static UiWidget? CreatePath(UiEditorContext context, Func<PathEditor> factory)
        {
            var editor = factory();
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.IsReadOnly = context.IsReadOnly;
            // 传解析器而不是服务实例：编辑器在首帧布局前就造好，那时
            // Context.Root 还是 Empty，此刻取 Root.Host 只会拿到 null。
            editor.PickerResolver = context.PathPickerResolver;
            editor.AsyncPickerResolver = context.AsyncPathPickerResolver;

            // 弹层服务同样只能递解析器：这个 context 是在首帧布局之前造的，
            // 那时 context.PopupService 恒为 null，递实例等于永远收不到收层通知。
            editor.PopupServiceResolver = context.PopupServiceResolver;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateMultiField(Func<MultiFieldEditor> factory, UiEditorContext context)
        {
            var editor = factory();
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsReadOnly = context.IsReadOnly;
            editor.IsEnabled = !context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;

            // 跨字段校验（Min ≤ Max、数值字段合法性）在编辑器里判定，
            // 但报错要落在网格的状态面板上——否则用户只看到值被弹回去，不知道为什么。
            if (context.ReportError != null) editor.ValidationFailed += context.ReportError;
            return editor;
        }

        private static UiWidget? CreateNumeric(UiEditorContext context, bool isInteger)
        {
            var editor = new NumericEditor(string.Empty, context.DisplayText);
            editor.IsInteger = isInteger;
            editor.Minimum = context.Minimum;
            editor.Maximum = context.Maximum;
            editor.Unit = context.Unit;
            editor.UseThousandsSeparators = context.UseThousandsSeparators;
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateDateTime(UiEditorContext context, bool isOffset)
        {
            var editor = new DateTimeEditor(string.Empty, context.DisplayText);
            editor.IsOffset = isOffset;
            editor.Format = isOffset ? "yyyy-MM-dd HH:mm:ss zzz" : DateTimeEditor.DefaultFormat;
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.IsReadOnly = context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateTimeSpan(UiEditorContext context)
        {
            var editor = new TimeSpanEditor(string.Empty, context.DisplayText);
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateDuration(UiEditorContext context)
        {
            var editor = new DurationEditor(string.Empty, context.DisplayText);
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateGuid(UiEditorContext context)
        {
            var editor = new GuidEditor(string.Empty, context.DisplayText);
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateUri(UiEditorContext context)
        {
            var editor = new UriEditor(string.Empty, context.DisplayText);
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateColor(UiEditorContext context)
        {
            var editor = new ColorEditor(string.Empty, context.DisplayText);
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.IsReadOnly = context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }

        private static UiWidget? CreateMultiLine(UiEditorContext context)
        {
            var editor = new MultiLineTextEditor(string.Empty, context.DisplayText);
            editor.Engine = context.Engine;
            editor.Focusable = false;
            editor.IsEnabled = !context.IsReadOnly;
            editor.IsReadOnly = context.IsReadOnly;
            editor.ValueChanged += context.WriteBack;
            return editor;
        }
    }
}
