// WinUI 宿主腿的坐标换算测试。
//
// WinUiHostGeometry.cs 全是纯函数（double 进 double 出 / SKRect 进 SKRect 出），
// 文档写明"换算写在哪一行必须能被无头测试直接看见"。本测试就是那条断言。
//
// 三条口径（与 src/OODD.Ui/Hosting/UiHostBase.cs 文件头一致）：
//   1. 内核一律用逻辑单位（96dpi 基准 = DIP）绘制；
//   2. 宿主给内核的指针坐标是逻辑坐标（DIP/pt），**不许再除一次 scale**；
//   3. 设备像素矩形由内核产出，宿主摆放时**只在摆放那一处**除一次 scale。

using OODD.Ui.Hosts.WinUi;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class GeometryTests
    {
        // ---- 指针坐标（DIP）→ 逻辑：输入路径恒等，一次都不换 ----

        [Theory]
        [InlineData(0.0)]
        [InlineData(123.4)]
        [InlineData(-57.0)]
        [InlineData(819.0)]
        public void ToLogicalX_IsIdentity(double dip)
        {
            Assert.Equal(dip, WinUiHostGeometry.ToLogicalX(dip), 6);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(321.5)]
        [InlineData(-12.0)]
        public void ToLogicalY_IsIdentity(double dip)
        {
            Assert.Equal(dip, WinUiHostGeometry.ToLogicalY(dip), 6);
        }

        // ---- 设备像素 ↔ 逻辑：摆放路径，只除/乘一次 ----

        [Theory]
        [InlineData(10.0, 2.0, 20.0)]
        [InlineData(0.0, 3.0, 0.0)]
        [InlineData(50.0, 1.5, 75.0)]
        public void ToDeviceX_MultipliesByScale(double logical, double scale, double expected)
        {
            Assert.Equal(expected, WinUiHostGeometry.ToDeviceX(logical, scale), 6);
        }

        [Theory]
        [InlineData(20.0, 2.0, 10.0)]
        [InlineData(75.0, 1.5, 50.0)]
        public void ToLogicalX_DividesByScale(double device, double scale, double expected)
        {
            Assert.Equal(expected, WinUiHostGeometry.ToLogicalX(device, scale), 6);
        }

        [Theory]
        [InlineData(10.0, 2.0, 20.0)]
        [InlineData(75.0, 1.5, 112.5)]
        public void ToDeviceY_MultipliesByScale(double logical, double scale, double expected)
        {
            Assert.Equal(expected, WinUiHostGeometry.ToDeviceY(logical, scale), 6);
        }

        [Fact]
        public void ToDeviceRect_ScalesEveryEdge()
        {
            SKRect logical = new SKRect(1, 2, 3, 4);
            SKRect device = WinUiHostGeometry.ToDeviceRect(logical, 2.0);
            Assert.Equal(new SKRect(2, 4, 6, 8), device);
        }

        [Fact]
        public void ToLogicalRect_DividesEveryEdge()
        {
            SKRect device = new SKRect(2, 4, 6, 8);
            SKRect logical = WinUiHostGeometry.ToLogicalRect(device, 2.0);
            Assert.Equal(new SKRect(1, 2, 3, 4), logical);
        }

        // ---- 缩放系数兜底：非正数按 1，除零不会让候选窗飞到无穷远 ----

        [Fact]
        public void ToDeviceX_ZeroScaleTreatedAsOne()
        {
            Assert.Equal(10.0, WinUiHostGeometry.ToDeviceX(10.0, 0.0), 6);
            Assert.Equal(10.0, WinUiHostGeometry.ToDeviceX(10.0, -1.0), 6);
        }

        [Fact]
        public void ToLogicalX_ZeroScaleTreatedAsOne()
        {
            Assert.Equal(10.0, WinUiHostGeometry.ToLogicalX(10.0, 0.0), 6);
        }
    }
}
