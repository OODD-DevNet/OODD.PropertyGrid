// MAUI 侧的 Application：唯一的职责是把样例页装进第一个窗口。
//
// 没有 App.xaml——纯 C# 的 Application 子类不需要 XAML，少一份编译期不确定性
// （本工程的 csproj 里 EnableDefaultApplicationDefinition=false 就是为这一条）。
//
// 窗口在这里建、页面在这里 attach：MauiPropertyGridControl 的弹层要按主窗客户区原点定位，
// 所以它必须知道自己的窗口——attach 的时机由页面自己负责，与探针同一顺序。

using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace OODD.Sample.Maui
{
    /// <summary>样例应用。</summary>
    public sealed class SampleApp : Application
    {
        /// <summary>创建第一个窗口：装样例页，并把窗口交回给页面。</summary>
        /// <param name="activationState">平台的激活状态（样例不消费）。</param>
        protected override Window CreateWindow(IActivationState? activationState)
        {
            SamplePage page = new SamplePage();
            Window window = new Window(page)
            {
                Title = "OODD 属性网格 · MAUI 宿主",
            };
            page.AttachWindow(window);
            return window;
        }
    }
}
