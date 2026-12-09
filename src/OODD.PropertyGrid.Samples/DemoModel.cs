// 七个宿主样例共用的模型。
//
// 这份模型刻意覆盖属性编辑器最容易翻车的地方：
//   · 各类型属性（文本、数值、布尔、枚举、日期、时间跨度、GUID、Uri）；
//   · 嵌套子对象（能展开的那一层）；
//   · 集合（能展开成很多行的那一层）；
//   · 只读属性、说明文字、分类、默认值。
//
// 七个宿主引用的是**这一份**代码，不是七段抄来的相似代码：
// 哪一宿主显示出来的属性不一样，就是内核的锅，不是样例的锅。

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Drawing;
using OODD.Ui.Editors;
using OODD.PropertyModel;

namespace OODD.PropertyGrid.Samples
{
    /// <summary>样例模型：一个设备。</summary>
    public sealed class DeviceModel
    {
        /// <summary>设备名称。</summary>
        [DisplayName("名称")]
        [Description("这台设备在现场的称呼。")]
        [Category("基本")]
        public string Name { get; set; } = "一号泵";

        /// <summary>维护备注（多行）。</summary>
        [DisplayName("维护备注")]
        [Description("可换行的多行文本：Enter 插入换行，Ctrl+Enter 或失焦提交。")]
        [Category("基本")]
        [EditorType(typeof(MultiLineTextEditor))]
        public string MaintenanceNotes { get; set; } = "首次开机验收\n更换过密封圈\n下次保养 2027-01";

        /// <summary>是否启用。</summary>
        [DisplayName("启用")]
        [Description("关掉之后设备不再参与采集。")]
        [Category("基本")]
        public bool Enabled { get; set; } = true;

        /// <summary>采样间隔（毫秒）。</summary>
        [DisplayName("采样间隔")]
        [Description("两次采样之间的间隔，单位毫秒。")]
        [Category("采集")]
        [DefaultValue(1000)]
        [RangeAttribute(10, 60000)]
        [OODD.PropertyModel.Unit("ms")]
        public int IntervalMs { get; set; } = 1000;

        /// <summary>量程上限。</summary>
        [DisplayName("量程上限")]
        [Description("超过这个值的读数按越界处理。")]
        [Category("采集")]
        [RangeAttribute(0.0, 1000.0)]
        public double RangeMax { get; set; } = 100.0;

        /// <summary>额定功率（千瓦）。</summary>
        [DisplayName("额定功率")]
        [Description("设备的额定输出功率，带单位与区间，数值编辑器据此右对齐、钳制、显示后缀。")]
        [Category("采集")]
        [RangeAttribute(0.5, 500.0)]
        [OODD.PropertyModel.Unit("kW")]
        public double RatedPower { get; set; } = 12.5;

        /// <summary>累计采样数（千分位分组显示）。</summary>
        [DisplayName("累计采样数")]
        [Description("开机以来的累计采样次数，位数多，数值编辑器按千分位分组显示成 1,234,567,890。")]
        [Category("采集")]
        [OODD.PropertyModel.ThousandsSeparator]
        public long TotalSamples { get; set; } = 1234567890;

        /// <summary>出厂日期。</summary>
        [DisplayName("出厂日期")]
        [Description("点右侧日历按钮打开月视图弹层挑一天，也可以直接打字或按 ↑↓ 步进。")]
        [Category("基本")]
        public DateTime ManufacturedOn { get; set; } = new DateTime(2024, 3, 1);

        /// <summary>上次维护（带时区偏移）。</summary>
        [DisplayName("上次维护")]
        [Description("带时区偏移的时间点，按 zzz 格式显示；日历挑日保留时分秒与偏移。")]
        [Category("运行")]
        public DateTimeOffset LastServiceAt { get; set; } =
            new DateTimeOffset(2024, 3, 1, 8, 0, 0, TimeSpan.FromHours(8));

        /// <summary>运行时长。</summary>
        [DisplayName("运行时长")]
        [Category("运行")]
        public TimeSpan Uptime { get; set; } = TimeSpan.FromHours(72);

        /// <summary>设备编号（只读）。</summary>
        [DisplayName("设备编号")]
        [Description("出厂就定死了，改不了。")]
        [Category("基本")]
        [ReadOnly(true)]
        public string SerialNumber { get; } = "SN-2024-0001";

        /// <summary>运行模式。</summary>
        [DisplayName("运行模式")]
        [Category("运行")]
        public RunMode Mode { get; set; } = RunMode.Auto;

        /// <summary>访问权限（位组合）。</summary>
        [DisplayName("访问权限")]
        [Description("位组合枚举：多个权限可以同时生效，属性网格按复选下拉编辑。")]
        [Category("运行")]
        public AccessRights Rights { get; set; } = AccessRights.Read | AccessRights.Execute;

        /// <summary>设备标识（GUID）。</summary>
        [DisplayName("标识")]
        [Category("基本")]
        public Guid Id { get; set; } = new Guid("6f9619ff-8b86-d011-b42d-00cf4fc964ff");

        /// <summary>回传地址。</summary>
        [DisplayName("回传地址")]
        [Category("网络")]
        public Uri Endpoint { get; set; } = new Uri("http://127.0.0.1:8080/report");

        /// <summary>指示灯颜色。</summary>
        [DisplayName("指示灯颜色")]
        [Description("带透明度的颜色：点左侧色块打开调色板弹层挑色，也可写十六进制、拖 Alpha 条。")]
        [Category("运行")]
        public Color LampColor { get; set; } = Color.FromArgb(255, 32, 128, 220);

        /// <summary>安装位置（点）。</summary>
        [DisplayName("安装位置")]
        [Description("点：X / Y 两个数值字段可以分开编辑。")]
        [Category("几何与区间")]
        public Point Location { get; set; } = new Point(3, 4);

        /// <summary>外形尺寸（尺寸）。</summary>
        [DisplayName("外形尺寸")]
        [Description("尺寸：W / H 两个数值字段可以分开编辑。")]
        [Category("几何与区间")]
        public Size ViewSize { get; set; } = new Size(30, 40);

        /// <summary>标定矩形（矩形）。</summary>
        [DisplayName("标定矩形")]
        [Description("矩形：X / Y / W / H 四个数值字段可以分开编辑。")]
        [Category("几何与区间")]
        public Rectangle CalibRect { get; set; } = new Rectangle(1, 2, 3, 4);

        /// <summary>二维偏移（浮点二维类型）。</summary>
        [DisplayName("二维偏移")]
        [Description("PointF：X / Y 两个浮点字段可以分开编辑。")]
        [Category("几何与区间")]
        public PointF Offset2D { get; set; } = new PointF(1.5f, 2.5f);

        /// <summary>速度向量（二维向量）。</summary>
        [DisplayName("速度向量")]
        [Description("Vector2D：X / Y 两个双精度字段可以分开编辑。")]
        [Category("几何与区间")]
        public Vector2D Velocity { get; set; } = new Vector2D(1.25, -3.5);

        /// <summary>压力区间（区间）。</summary>
        [DisplayName("压力区间")]
        [Description("区间：Min / Max 两个数值字段，且强制 Min ≤ Max。")]
        [Category("几何与区间")]
        public IntRange PressureRange { get; set; } = new IntRange(10, 90);

        /// <summary>日志文件（带原生文件选择器）。</summary>
        [DisplayName("日志文件")]
        [Description("右侧「…」按钮打开宿主的文件对话框；没接选择器的腿仍可直接打字。")]
        [Category("路径与字体")]
        [EditorType(typeof(FilePathEditor))]
        public string LogFile { get; set; } = @"C:\logs\device.log";

        /// <summary>数据目录（带原生目录选择器）。</summary>
        [DisplayName("数据目录")]
        [Description("右侧「…」按钮打开宿主的目录对话框。")]
        [Category("路径与字体")]
        [EditorType(typeof(DirectoryPathEditor))]
        public string DataDirectory { get; set; } = @"C:\data";

        /// <summary>标题字体（族名 / 字号 / 样式）。</summary>
        [DisplayName("标题字体")]
        [Description("三个字段：族名、字号（> 0）、样式（Regular / Bold / Italic / Bold Italic）。")]
        [Category("路径与字体")]
        public FontSpec CaptionFont { get; set; } = new FontSpec("Segoe UI", 14, true, false);

        /// <summary>运行参数。</summary>
        [DisplayName("运行参数")]
        [Description("展开后可以编辑里面的项。")]
        [Category("运行")]
        public RuntimeSettings Settings { get; set; } = new RuntimeSettings();

        /// <summary>采样点。</summary>
        [DisplayName("采样点")]
        [Description("展开后是一张表，可以增删。")]
        [Category("采集")]
        public List<Channel> Channels { get; set; } = new List<Channel>
        {
            new Channel("进口温度", 0.0),
            new Channel("出口温度", 0.0),
        };

        /// <summary>报警规则。</summary>
        [DisplayName("报警规则")]
        [Description("元素类型是抽象类：点＋先挑规则类型（阈值 / 区间），再编辑规则内容。")]
        [Category("采集")]
        public List<AlarmRule> AlarmRules { get; set; } = new List<AlarmRule>
        {
            new ThresholdRule { Name = "超温报警", Limit = 85.0 },
        };
    }

    /// <summary>报警规则（抽象元素类型：新增时先挑具体类型）。</summary>
    public abstract class AlarmRule
    {
        /// <summary>规则名。</summary>
        [DisplayName("规则名")]
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>阈值报警：读数超过上限就报。</summary>
    public sealed class ThresholdRule : AlarmRule
    {
        /// <summary>报警上限。</summary>
        [DisplayName("报警上限")]
        public double Limit { get; set; } = 100.0;
    }

    /// <summary>区间报警：读数落在区间外就报。</summary>
    public sealed class RangeRule : AlarmRule
    {
        /// <summary>下限。</summary>
        [DisplayName("下限")]
        public double Min { get; set; } = 0.0;

        /// <summary>上限。</summary>
        [DisplayName("上限")]
        public double Max { get; set; } = 100.0;
    }

    /// <summary>运行模式。</summary>
    public enum RunMode
    {
        /// <summary>自动。</summary>
        Auto = 0,

        /// <summary>手动。</summary>
        Manual = 1,

        /// <summary>维护。</summary>
        Maintenance = 2,
    }

    /// <summary>
    /// 访问权限：位组合枚举。
    ///
    /// 为什么要专门放一个这样的成员在样例里：flags 的编辑路径（复选下拉、
    /// 位运算写回、组合值显示）与普通枚举完全不同，七条腿的样例里
    /// 没有它，就等于这一整条路径没有任何一条腿看得见。
    /// </summary>
    [Flags]
    public enum AccessRights
    {
        /// <summary>无权限。</summary>
        None = 0,

        /// <summary>读取。</summary>
        Read = 1,

        /// <summary>写入。</summary>
        Write = 2,

        /// <summary>执行。</summary>
        Execute = 4,

        /// <summary>读写（组合成员）。</summary>
        ReadWrite = Read | Write,
    }

    /// <summary>运行参数（子对象）。</summary>
    public sealed class RuntimeSettings
    {
        /// <summary>重试次数。</summary>
        [DisplayName("重试次数")]
        public int RetryCount { get; set; } = 3;

        /// <summary>超时（毫秒）。</summary>
        [DisplayName("超时")]
        public int TimeoutMs { get; set; } = 5000;

        /// <summary>是否记录日志。</summary>
        [DisplayName("记录日志")]
        public bool LogEnabled { get; set; } = true;
    }

    /// <summary>采样点（集合元素）。</summary>
    public sealed class Channel
    {
        /// <summary>构造采样点。</summary>
        /// <param name="name">名字。</param>
        /// <param name="offset">偏移。</param>
        public Channel(string name, double offset)
        {
            Name = name;
            Offset = offset;
        }

        /// <summary>名字。</summary>
        [DisplayName("名称")]
        public string Name { get; set; }

        /// <summary>偏移。</summary>
        [DisplayName("偏移")]
        public double Offset { get; set; }
    }
}
