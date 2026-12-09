// 坐标换算：MauiHostGeometry 里的四个纯函数。
//
// 这四个函数是 B 层唯一的换算入口，必须**无头可测**（不建窗口、不碰 MAUI 运行时）。
// 口径：设备像素 ÷ scale = 逻辑单位；逻辑单位 × scale = 设备像素。
// scale 非法（≤ 0）时按 1 处理——宁可不动，也不要把坐标变成无穷大。

using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiHostGeometryTests
    {
        [Theory]
        [InlineData(0f, 1f, 0f)]
        [InlineData(96f, 1f, 96f)]
        [InlineData(100f, 2f, 50f)]
        [InlineData(144f, 1.5f, 96f)]
        [InlineData(37f, 0.5f, 74f)]
        public void 设备像素除以scale回到逻辑(float device, float scale, float expected)
        {
            Assert.Equal(expected, MauiHostGeometry.ToLogicalX(device, scale), 3);
            Assert.Equal(expected, MauiHostGeometry.ToLogicalY(device, scale), 3);
        }

        [Theory]
        [InlineData(0f, 1f, 0f)]
        [InlineData(96f, 1f, 96f)]
        [InlineData(50f, 2f, 100f)]
        [InlineData(96f, 1.5f, 144f)]
        public void 逻辑乘scale得到设备像素(float logical, float scale, float expected)
        {
            Assert.Equal(expected, MauiHostGeometry.ToDeviceX(logical, scale), 3);
            Assert.Equal(expected, MauiHostGeometry.ToDeviceY(logical, scale), 3);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(-2.5f)]
        public void scale非法时按1处理(float scale)
        {
            Assert.Equal(12f, MauiHostGeometry.ToLogicalX(12f, scale), 3);
            Assert.Equal(12f, MauiHostGeometry.ToLogicalY(12f, scale), 3);
            Assert.Equal(12f, MauiHostGeometry.ToDeviceX(12f, scale), 3);
            Assert.Equal(12f, MauiHostGeometry.ToDeviceY(12f, scale), 3);
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(1.25f)]
        [InlineData(1.5f)]
        [InlineData(2f)]
        public void 来回换算不丢精度(float scale)
        {
            float logical = 137.5f;
            float device = MauiHostGeometry.ToDeviceX(logical, scale);
            Assert.Equal(logical, MauiHostGeometry.ToLogicalX(device, scale), 3);
        }
    }
}
