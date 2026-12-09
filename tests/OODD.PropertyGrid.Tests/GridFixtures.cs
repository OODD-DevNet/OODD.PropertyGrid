// G 腿（属性网格本体）的公共装置：离屏宿主、被测模型、像素取证。
//
// 三条纪律贯穿本腿全部用例：
//   1. 期望值现场量取：行数、可见行数、物化行数、编辑器实例都在断言当下从被测对象上读，
//      不写死记忆里的数字。
//   2. 零结果断言必须配正对照：说"这里没有墨"的地方，同一块表面上必须另有一条"这里有墨"。
//   3. 非白阈值不得超过 247——抗锯齿边缘会差一两个通道，阈值再高就把浅色底当成了墨。
//
// 装置自带一套而不复用别的腿的：别的腿正在同一批目录里写测试，
// 它们随时可能改自己的装置类，本腿的用例只认这份文件里的类型。

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>G 腿的离屏宿主。宿主画布已经是设备像素，内核按 ScaleFactor 自己换算。</summary>
    public sealed class GridHost : IUiHost, IDisposable
    {
        private readonly SKSurface _surface;
        private bool _disposed;

        /// <summary>构造离屏宿主。</summary>
        /// <param name="pixelWidth">设备像素宽。</param>
        /// <param name="pixelHeight">设备像素高。</param>
        /// <param name="scaleFactor">设备像素 / 逻辑单位。</param>
        public GridHost(int pixelWidth = 420, int pixelHeight = 320, float scaleFactor = 1f)
        {
            PixelSize = new SKSizeI(pixelWidth, pixelHeight);
            ScaleFactor = scaleFactor;
            _surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
        }

        /// <inheritdoc />
        public SKCanvas Canvas
        {
            get { return _surface.Canvas; }
        }

        /// <inheritdoc />
        public SKSizeI PixelSize { get; set; }

        /// <inheritdoc />
        public float ScaleFactor { get; set; }

        /// <inheritdoc />
        public void Invalidate(SKRectI dirtyPixelRect)
        {
        }

        /// <inheritdoc />
        public void RequestRepaint()
        {
        }

        /// <inheritdoc />
        public void SetCursor(UiCursor cursor)
        {
        }

        /// <inheritdoc />
        public ITextInputSource? TextInput
        {
            get { return null; }
        }

        /// <inheritdoc />
        public IPopupLayerHost? PopupHost
        {
            get { return null; }
        }

        /// <summary>把画布内容刷进像素缓冲。</summary>
        public void Flush()
        {
            _surface.Flush();
        }

        /// <summary>取像素视图（不复制）。</summary>
        public SKPixmap? PeekPixels()
        {
            _surface.Flush();
            return _surface.PeekPixels();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
        }
    }

    /// <summary>像素取证：数一块区域里的非白像素。</summary>
    public static class GridPixels
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int NonWhiteThreshold = 247;

        /// <summary>统计一块区域里"非白"像素的个数。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域（设备像素）。</param>
        /// <param name="threshold">阈值，不得高于 <see cref="NonWhiteThreshold"/>。</param>
        public static int CountNonWhite(SKPixmap pixmap, SKRectI rect, int threshold)
        {
            if (threshold > NonWhiteThreshold)
                throw new ArgumentOutOfRangeException(nameof(threshold), "非白阈值不得高于 " + NonWhiteThreshold);

            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= threshold || c.Green <= threshold || c.Blue <= threshold) count++;
                }
            }

            return count;
        }

        /// <summary>统计一块区域里"与底色不同"的像素个数。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域（设备像素）。</param>
        /// <param name="background">底色。</param>
        /// <param name="tolerance">允许的通道差。</param>
        public static int CountDifferent(SKPixmap pixmap, SKRectI rect, SKColor background, int tolerance)
        {
            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (Math.Abs(c.Red - background.Red) > tolerance
                        || Math.Abs(c.Green - background.Green) > tolerance
                        || Math.Abs(c.Blue - background.Blue) > tolerance)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// 统计一块区域里"接近某个目标色"的像素个数。
        /// 用来数焦点框：笔画是 theme.FocusColor，抗锯齿边缘会差十几个通道，
        /// 所以判定用"与目标色的通道差都 ≤ tolerance"，而不是"非白"。
        /// 底色（白）、选中底（#ADD8E6）、正文（近黑）与 #0078D7 的通道差都远大于 24，
        /// 不会串味。
        /// </summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域（设备像素）。</param>
        /// <param name="target">目标色。</param>
        /// <param name="tolerance">每个通道允许的最大偏差。</param>
        public static int CountColorNear(SKPixmap pixmap, SKRectI rect, SKColor target, int tolerance)
        {
            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (Math.Abs(c.Red - target.Red) <= tolerance
                        && Math.Abs(c.Green - target.Green) <= tolerance
                        && Math.Abs(c.Blue - target.Blue) <= tolerance)
                    {
                        count++;
                    }
                }
            }

            return count;
        }
    }

    /// <summary>被测用的可观察子对象：改属性会发通知。</summary>
    public sealed class ObservableChild : INotifyPropertyChanged
    {
        private string _text = "child";

        /// <summary>文本值。</summary>
        public string Text
        {
            get { return _text; }
            set
            {
                _text = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            }
        }

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>被测用的主模型：各种类型的属性各一。</summary>
    public sealed class SampleModel
    {
        /// <summary>文本属性。</summary>
        [DisplayName("名称")]
        [Description("对象的名称。")]
        [Category("常规")]
        public string Name { get; set; } = "sample";

        /// <summary>数值属性。</summary>
        [DisplayName("数量")]
        [Description("对象的数量。")]
        [Category("常规")]
        public int Count { get; set; } = 7;

        /// <summary>布尔属性。</summary>
        [DisplayName("启用")]
        [Description("是否启用。")]
        [Category("高级")]
        public bool Enabled { get; set; } = true;

        /// <summary>枚举属性。</summary>
        [DisplayName("模式")]
        [Description("运行模式。")]
        [Category("高级")]
        public Mode Mode { get; set; } = Mode.Normal;

        /// <summary>位组合枚举属性。</summary>
        [DisplayName("权限")]
        [Description("位组合：多个权限可以同时生效。")]
        [Category("高级")]
        public Access Rights { get; set; } = Access.Read | Access.Exec;

        /// <summary>颜色属性。</summary>
        [DisplayName("颜色")]
        [Description("带 alpha 的颜色。")]
        [Category("高级")]
        public Color Tint { get; set; } = Color.FromArgb(255, 32, 64, 128);

        /// <summary>只读属性。</summary>
        [DisplayName("只读")]
        [Description("不可写的属性。")]
        [Category("常规")]
        public string ReadOnlyText { get; } = "constant";

        /// <summary>子对象。</summary>
        [DisplayName("子对象")]
        [Description("可展开的子对象。")]
        [Category("常规")]
        public ObservableChild Child { get; set; } = new ObservableChild();
    }

    /// <summary>被测用的枚举。</summary>
    public enum Mode
    {
        /// <summary>普通。</summary>
        Normal = 0,

        /// <summary>快速。</summary>
        Fast = 1,

        /// <summary>精确。</summary>
        Precise = 2,
    }

    /// <summary>setter 会抛异常的模型。</summary>
    public sealed class ThrowingModel
    {
        private string _fragile = "原值";

        /// <summary>setter 一定抛异常的属性。</summary>
        public string Fragile
        {
            get { return _fragile; }
            set { throw new InvalidOperationException("setter 拒绝了写入：" + value); }
        }

        /// <summary>正常属性，用来对照。</summary>
        public string Fine { get; set; } = "好";
    }

    /// <summary>一万条目的模型。</summary>
    public sealed class BigModel
    {
        /// <summary>构造模型。</summary>
        /// <param name="count">条目数。</param>
        public BigModel(int count)
        {
            Items = new List<BigItem>(count);
            for (int i = 0; i < count; i++) Items.Add(new BigItem(i));
        }

        /// <summary>条目集合。</summary>
        public List<BigItem> Items { get; }

        /// <summary>标题。</summary>
        public string Title { get; set; } = "big";
    }

    /// <summary>一万条目的模型里的一条。</summary>
    public sealed class BigItem
    {
        /// <summary>构造条目。</summary>
        /// <param name="index">序号。</param>
        public BigItem(int index)
        {
            Index = index;
            Name = "item-" + index;
        }

        /// <summary>序号。</summary>
        public int Index { get; set; }

        /// <summary>名字。</summary>
        public string Name { get; set; }
    }

    /// <summary>带候选值来源的模型：指定路径上的属性用下拉编辑。</summary>
    public sealed class CandidateModel : IPropertyCandidateSource
    {
        /// <summary>有候选值的属性。</summary>
        public string Choice { get; set; } = "b";

        /// <inheritdoc />
        public IReadOnlyList<string>? GetCandidates(PropertyPath path)
        {
            if (path.Count != 1 || path[0].Kind != PathSegmentKind.Name) return null;
            if (path[0].Name != nameof(Choice)) return null;
            return new[] { "a", "b", "c" };
        }
    }

    /// <summary>行多、又有可观察子对象的模型：滚动与通知合并的用例用它。</summary>
    public sealed class WideModel
    {
        /// <summary>构造模型。</summary>
        /// <param name="itemCount">集合里的条目数。</param>
        public WideModel(int itemCount = 300)
        {
            Items = new List<string>(itemCount);
            for (int i = 0; i < itemCount; i++) Items.Add("item-" + i);
        }

        /// <summary>标题。</summary>
        public string Title { get; set; } = "wide";

        /// <summary>可观察的子对象。</summary>
        public ObservableChild Child { get; set; } = new ObservableChild();

        /// <summary>字符串集合：每一项都是一个可编辑的标量。</summary>
        public List<string> Items { get; }
    }

    /// <summary>多态集合的抽象元素类型：不能直接造，候选由登记决定。</summary>
    public abstract class GridShape
    {
        /// <summary>标签。</summary>
        public string Label { get; set; } = string.Empty;
    }

    /// <summary>圆：多态候选之一。</summary>
    public sealed class GridCircle : GridShape
    {
        /// <summary>半径。</summary>
        public int Radius { get; set; }
    }

    /// <summary>矩形：多态候选之二。</summary>
    public sealed class GridRect : GridShape
    {
        /// <summary>宽。</summary>
        public int Width { get; set; }
    }

    /// <summary>多态集合模型：抽象元素类型的集合（走类型选择弹层）＋具体元素类型的集合（对照）。</summary>
    public sealed class PolyModel
    {
        /// <summary>抽象元素类型的集合。</summary>
        [DisplayName("形状")]
        [Description("元素类型是抽象类，新增时先挑类型。")]
        public List<GridShape> Shapes { get; set; } = new List<GridShape>();

        /// <summary>具体元素类型的集合。</summary>
        [DisplayName("圆们")]
        [Description("元素类型是具体类，新增直接追加。")]
        public List<GridCircle> Circles { get; set; } = new List<GridCircle>();
    }

    /// <summary>属性网格的测试台：内核根对象 + 输入处理 + 网格。</summary>
    public sealed class GridHarness : IDisposable
    {
        private bool _disposed;

        /// <summary>构造测试台。</summary>
        /// <param name="root">被描述的根对象。</param>
        /// <param name="options">属性模型边界参数。</param>
        /// <param name="width">表面宽（像素）。</param>
        /// <param name="height">表面高（像素）。</param>
        public GridHarness(object root, PropertyModelOptions? options = null, int width = 420, int height = 320)
        {
            Host = new GridHost(width, height);
            Root = new UiRoot(Host);
            Events = new UiEventHandler(Root);
            Root.Events = Events;
            Session = new PropertyModelSession(root, options);
            Grid = new PropertyGridWidget(Session);
            Root.Root.Add(Grid);
            Root.SetFocus(Grid);
            Root.Render();
        }

        /// <summary>离屏宿主。</summary>
        public GridHost Host { get; }

        /// <summary>表面宽（像素）。</summary>
        public int SurfaceWidth
        {
            get { return Host.PixelSize.Width; }
        }

        /// <summary>表面高（像素）。</summary>
        public int SurfaceHeight
        {
            get { return Host.PixelSize.Height; }
        }

        /// <summary>内核根对象。</summary>
        public UiRoot Root { get; }

        /// <summary>输入处理。</summary>
        public UiEventHandler Events { get; }

        /// <summary>属性模型会话。</summary>
        public OODD.PropertyModel.PropertyModelSession Session { get; }

        /// <summary>被测网格。</summary>
        public PropertyGridWidget Grid { get; }

        /// <summary>再画一帧。</summary>
        public void Render()
        {
            Root.Render();
        }

        /// <summary>按下一个键。</summary>
        /// <param name="key">按键。</param>
        public void Key(KeyInfo key)
        {
            Root.OnKeyDown(key);
        }

        /// <summary>在表面坐标上按一下指针。</summary>
        /// <param name="x">表面 x。</param>
        /// <param name="y">表面 y。</param>
        public void Click(float x, float y)
        {
            Root.OnPointerDown(new PointerPoint(x, y, 96d, PointerButton.Primary));
            Root.OnPointerUp(new PointerPoint(x, y, 96d, PointerButton.Primary));
        }

        /// <summary>输入一段文本（走字符输入那条路，空格也在这条路上）。</summary>
        /// <param name="text">文本。</param>
        public void Type(string text)
        {
            Root.OnTextInput(new TextInputEvent(text));
        }

        /// <summary>取当前表面的像素视图。</summary>
        public SKPixmap Pixels()
        {
            Root.Render();
            return Host.PeekPixels() ?? throw new InvalidOperationException("取像素视图失败");
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Grid.Dispose();
            Root.Dispose();
            Host.Dispose();
        }
    }
}
