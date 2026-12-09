// WinFormsHostGeometry 的口径自检：换算到底发生了几次。
//
// 这一层是"设备像素 ↔ 逻辑单位"唯一的出入口，错了的表现是
// "200% 下点击命中偏下的一格"或"画面只画了左上四分之一"。
// 期望值全部现场算，不写死记忆里的数字。

using System;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class HostGeometryTests
    {
        /// <summary>96dpi 就是 1.0，144dpi 就是 1.5。</summary>
        [Theory]
        [InlineData(96, 1f)]
        [InlineData(120, 1.25f)]
        [InlineData(144, 1.5f)]
        [InlineData(192, 2f)]
        public void DPI换成缩放系数(int dpi, float expected)
        {
            Assert.Equal(expected, WinFormsHostGeometry.ScaleFromDpi(dpi), 6);
        }

        /// <summary>
        /// DPI 读数不合法时按 1.0 处理，**不能返回 0**：
        /// 返回 0 之后"除一次 scale"就变成除零，坐标全变 Infinity。
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-96)]
        public void DPI不合法时按一比一处理(int dpi)
        {
            float scale = WinFormsHostGeometry.ScaleFromDpi(dpi);
            Assert.Equal(1f, scale);
        }

        /// <summary>设备 → 逻辑是除一次，逻辑 → 设备是乘一次，来回一趟回到原值。</summary>
        [Theory]
        [InlineData(37f, 1.5f)]
        [InlineData(200f, 2f)]
        [InlineData(0f, 2f)]
        public void 设备与逻辑之间只换算一次(float deviceValue, float scale)
        {
            float logical = WinFormsHostGeometry.ToLogicalX(deviceValue, scale);
            Assert.Equal(deviceValue / scale, logical, 4);

            float back = WinFormsHostGeometry.ToDeviceX(logical, scale);
            Assert.Equal(deviceValue, back, 3);
        }

        /// <summary>缩放为 0 或负时原样透传，不产生 NaN/Infinity。</summary>
        [Theory]
        [InlineData(0f)]
        [InlineData(-2f)]
        public void 缩放非正数时不产生非有限数(float badScale)
        {
            float logical = WinFormsHostGeometry.ToLogicalX(120f, badScale);
            float device = WinFormsHostGeometry.ToDeviceX(120f, badScale);

            Assert.False(float.IsNaN(logical));
            Assert.False(float.IsInfinity(logical));
            Assert.Equal(120f, logical);
            Assert.Equal(120f, device);
        }

        /// <summary>
        /// 取整是"远离零"，不是银行家舍入：
        /// .5 落在哪个像素必须说得出唯一答案，否则相邻两行会抢同一像素，
        /// 行间 1px 的栅线就会在某个 DPI 下忽然变粗或消失。
        /// </summary>
        [Fact]
        public void 取整远离零而不是凑偶()
        {
            Assert.Equal(1, WinFormsHostGeometry.ToDevicePixelX(0.5f, 1f));
            Assert.Equal(3, WinFormsHostGeometry.ToDevicePixelX(1.5f, 2f));
            Assert.Equal(-1, WinFormsHostGeometry.ToDevicePixelX(-0.5f, 1f));
        }

        /// <summary>y 轴与 x 轴同一条纪律（两条各写一遍迟早写成两套）。</summary>
        [Fact]
        public void 纵轴与横轴口径一致()
        {
            Assert.Equal(
                WinFormsHostGeometry.ToDevicePixelX(123f, 1.5f),
                WinFormsHostGeometry.ToDevicePixelY(123f, 1.5f));
            Assert.Equal(
                WinFormsHostGeometry.ToLogicalX(123f, 1.5f),
                WinFormsHostGeometry.ToLogicalY(123f, 1.5f));
        }

        /// <summary>基准 DPI 是 96：这是全工程"逻辑单位"的定义处。</summary>
        [Fact]
        public void 逻辑单位的基准是96()
        {
            Assert.Equal(96f, WinFormsHostGeometry.BaseDpi);
        }
    }
}
