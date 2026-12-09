// MAUI 应用装配：只注册 App，不注册字体/图标/资源。
//
// 为什么这里一行 Resources 都没有：本工程在中央包管理之下，
// Microsoft.Maui.Sdk 的 BundledVersions.targets 在 CPM 下把 DisableMauiImplicitPackageReferences
// 默认置为 true，Microsoft.Maui.Resizetizer 不会被隐式引用；
// 此时任何 <MauiIcon/> <MauiSplashScreen/> <MauiFont/> 项都会在构建期找不到生成任务。
// 样例要演示的是"宿主腿怎么接"，图标与字体对它没有任何信息量，索性一项不配
// （与 tools/probes/OODD.Probe.Maui 同一条纪律，理由实测见它的 csproj 注释）。

using Microsoft.Maui;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;

namespace OODD.Sample.Maui
{
    /// <summary>MAUI 应用的装配入口。</summary>
    public static class MauiProgram
    {
        /// <summary>装配并返回 <see cref="MauiApp"/>。</summary>
        public static MauiApp CreateMauiApp()
        {
            MauiAppBuilder builder = MauiApp.CreateBuilder();
            builder.UseMauiApp<SampleApp>();
            return builder.Build();
        }
    }
}
