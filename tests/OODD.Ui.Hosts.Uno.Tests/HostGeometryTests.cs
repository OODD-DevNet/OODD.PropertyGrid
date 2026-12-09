// 坐标换算那条线：全工程一共只有几次换算，都在这张表里。
//
// Uno 这一腿的形状决定了三条口径（实测事实，见壳层文件头）：
//   · 指针事件位置本来就是 DIP = 内核的逻辑单位，所以**恒等**，一次都不除；
//     200% 下再除一次 scale 的症状是命中的格子比看见的格子偏上半格。
//   · 表面是设备像素（SKXamlCanvas 在 IgnorePixelScaling=false 时），
//     所以"设备 → 逻辑"必须除一次；
//   · 缩放系数不可信（首帧之前可能是 0），除零会把候选窗推到无穷远，
//     所以非正数一律按 1 处理。
//
// 这张表全是纯函数：入参写死是允许的（它就是函数定义域里的点），
// 但**每条"翻不动"的断言都配一条"翻得动"**——否则整张表换成常数 0 也能全绿。

using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class HostGeometryTests
    {
        /// <summary>指针坐标（DIP）→ 逻辑坐标是恒等：不除 scale。</summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(37.5)]
        [InlineData(-12.0)]
        [InlineData(420.0)]
        public void 指针坐标恒等(double dip)
        {
            Assert.Equal(dip, UnoHostGeometry.ToLogicalX(dip), 6);
            Assert.Equal(dip, UnoHostGeometry.ToLogicalY(dip), 6);
        }

        /// <summary>
        /// 恒等的那一份与"除一次 scale"的那一份是两个重载，签名相近。
        /// 反证：200% 下同一个数走两条路结果必须**不同**（2 倍），
        /// 这条挡住"把指针坐标也顺手除了 scale"的改法——那两个入口一旦合并，
        /// 命中就整体偏上半格，而画面还是对的。
        /// </summary>
        [Fact]
        public void 反证_指针坐标与设备坐标不是同一条换算()
        {
            Assert.Equal(100.0, UnoHostGeometry.ToLogicalX(100.0), 6);
            Assert.Equal(50.0, UnoHostGeometry.ToLogicalX(100.0, 2.0), 6);
            Assert.NotEqual(UnoHostGeometry.ToLogicalX(100.0), UnoHostGeometry.ToLogicalX(100.0, 2.0));
        }

        /// <summary>设备像素 → 逻辑：除一次 scale，横竖同一条。</summary>
        [Theory]
        [InlineData(100.0, 2.0, 50.0)]
        [InlineData(100.0, 1.0, 100.0)]
        [InlineData(75.0, 1.5, 50.0)]
        [InlineData(-40.0, 2.0, -20.0)]
        public void 设备像素除一次缩放(double device, double scale, double expected)
        {
            Assert.Equal(expected, UnoHostGeometry.ToLogicalX(device, scale), 6);
            Assert.Equal(expected, UnoHostGeometry.ToLogicalY(device, scale), 6);
        }

        /// <summary>逻辑 → 设备：乘一次 scale，与上面那条互逆。</summary>
        [Theory]
        [InlineData(50.0, 2.0, 100.0)]
        [InlineData(100.0, 1.0, 100.0)]
        [InlineData(50.0, 1.5, 75.0)]
        [InlineData(-20.0, 2.0, -40.0)]
        public void 逻辑坐标乘一次缩放(double logical, double scale, double expected)
        {
            Assert.Equal(expected, UnoHostGeometry.ToDeviceX(logical, scale), 6);
            Assert.Equal(expected, UnoHostGeometry.ToDeviceY(logical, scale), 6);
        }

        /// <summary>来回一趟必须回到原点：换算里没有第四种口径藏在中间。</summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(1.25)]
        [InlineData(1.5)]
        [InlineData(2.0)]
        [InlineData(3.5)]
        public void 设备与逻辑之间来回一趟不变(double scale)
        {
            const double device = 233.0;
            double logical = UnoHostGeometry.ToLogicalX(device, scale);
            Assert.Equal(device, UnoHostGeometry.ToDeviceX(logical, scale), 6);
        }

        /// <summary>缩放系数不可信（首帧前可能是 0）：非正数按 1 处理，不能飞到无穷远。</summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        [InlineData(-0.0001)]
        public void 非正缩放按一处理(double badScale)
        {
            Assert.Equal(10.0, UnoHostGeometry.ToLogicalX(10.0, badScale), 6);
            Assert.Equal(10.0, UnoHostGeometry.ToLogicalY(10.0, badScale), 6);
            Assert.Equal(10.0, UnoHostGeometry.ToDeviceX(10.0, badScale), 6);
            Assert.Equal(10.0, UnoHostGeometry.ToDeviceY(10.0, badScale), 6);

            // 正对照：同一个数在正常缩放下**不**是恒等，否则上面四条是空话。
            Assert.Equal(5.0, UnoHostGeometry.ToLogicalX(10.0, 2.0), 6);
        }

        /// <summary>
        /// 横竖两条路必须同一条口径：这一条挡住"只在 x 上修了二次换算"的改法——
        /// 那种改法在 100% 下看不出问题，200% 下候选窗只偏半个格子的水平距离。
        /// </summary>
        [Fact]
        public void 横竖两条换算同口径()
        {
            Assert.Equal(
                UnoHostGeometry.ToLogicalX(180.0, 2.5),
                UnoHostGeometry.ToLogicalY(180.0, 2.5),
                6);
            Assert.Equal(
                UnoHostGeometry.ToDeviceX(180.0, 2.5),
                UnoHostGeometry.ToDeviceY(180.0, 2.5),
                6);
        }
    }
}
