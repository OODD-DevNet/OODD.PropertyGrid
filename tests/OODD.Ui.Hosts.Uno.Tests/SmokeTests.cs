// 冒烟：Uno 的壳层程序集能不能在无头进程里被加载。
using System;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class SmokeTests
    {
        [Fact]
        public void 壳层类型可加载()
        {
            Type t = typeof(global::OODD.Ui.Hosts.Uno.UnoPropertyGridControl);
            Assert.NotNull(t.FullName);
            Type vk = typeof(Windows.System.VirtualKey);
            Assert.True(vk.IsEnum);
        }
    }
}
