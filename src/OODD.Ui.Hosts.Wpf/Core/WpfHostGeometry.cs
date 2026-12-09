// WPF 坐标换算：全部是纯函数，没有框架类型，可以被无头测试直接调用。
//
// 口径（全工程只有这三个动作，各自只做一次）：
//   1. WPF 的输入坐标（e.GetPosition）**本来就是 DIP**（96dpi 逻辑像素），
//      所以 ToLogicalX / ToLogicalY 是恒等映射。
//      这里看着"什么都没做"，其实是这条腿上最容易错的地方：
//      在 WPF 的坐标上再除一次 scale 就是换算两遍，
//      症状是 200% 缩放下点击命中偏下的一格——"点 A 却打中了 B"。
//      所以这两个函数把 scale 收下、明确地**不用**，好让调用点把口径写在脸上，
//      也让无头自检有一条能钉住"不许再除一次"的断言。
//   2. 逻辑 → 设备：乘一次（ToDeviceX / ToDeviceY）。
//   3. 设备 → DIP：除一次，且**只在摆放处**（DeviceToDipX / DeviceToDipY /
//      DeviceToDipWidth / DeviceToDipHeight）——脏区、插入符候选窗、弹层位置都走这里。
//
// 尺寸与偏移一律用同一个函数换算，宽高也不例外：
// 弹层的宽度也是设备像素，同样要除一次 scale 才能摆进 WPF 的 DIP 坐标系。

namespace OODD.Ui.Hosts.Wpf
{
    /// <summary>
    /// WPF 宿主坐标换算。纯函数，无框架依赖，无头可测。
    /// </summary>
    public static class WpfHostGeometry
    {
        /// <summary>
        /// WPF 的 x（DIP）→ 内核的逻辑 x。
        /// 恒等映射：WPF 的输入坐标已经是逻辑坐标，这里**不再除 scale**。
        /// </summary>
        /// <param name="dip">WPF 给的 x（DIP）。</param>
        /// <param name="scale">设备像素 / 逻辑单位。收下只是为了签名与其它宿主腿同形。</param>
        /// <returns>逻辑 x。</returns>
        public static double ToLogicalX(double dip, float scale)
        {
            return dip;
        }

        /// <summary>
        /// WPF 的 y（DIP）→ 内核的逻辑 y。
        /// 恒等映射：WPF 的输入坐标已经是逻辑坐标，这里**不再除 scale**。
        /// </summary>
        /// <param name="dip">WPF 给的 y（DIP）。</param>
        /// <param name="scale">设备像素 / 逻辑单位。收下只是为了签名与其它宿主腿同形。</param>
        /// <returns>逻辑 y。</returns>
        public static double ToLogicalY(double dip, float scale)
        {
            return dip;
        }

        /// <summary>逻辑 x → 设备像素 x。乘一次。</summary>
        /// <param name="dip">逻辑 x。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>设备像素 x。</returns>
        public static double ToDeviceX(double dip, float scale)
        {
            return dip * SafeScale(scale);
        }

        /// <summary>逻辑 y → 设备像素 y。乘一次。</summary>
        /// <param name="dip">逻辑 y。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>设备像素 y。</returns>
        public static double ToDeviceY(double dip, float scale)
        {
            return dip * SafeScale(scale);
        }

        /// <summary>设备像素 x → DIP x。摆位处除一次。</summary>
        /// <param name="devicePixels">设备像素 x。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>DIP x。</returns>
        public static double DeviceToDipX(double devicePixels, float scale)
        {
            return devicePixels / SafeScale(scale);
        }

        /// <summary>设备像素 y → DIP y。摆位处除一次。</summary>
        /// <param name="devicePixels">设备像素 y。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>DIP y。</returns>
        public static double DeviceToDipY(double devicePixels, float scale)
        {
            return devicePixels / SafeScale(scale);
        }

        /// <summary>设备像素宽 → DIP 宽。摆位处除一次。</summary>
        /// <param name="devicePixels">设备像素宽。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>DIP 宽。</returns>
        public static double DeviceToDipWidth(double devicePixels, float scale)
        {
            return devicePixels / SafeScale(scale);
        }

        /// <summary>设备像素高 → DIP 高。摆位处除一次。</summary>
        /// <param name="devicePixels">设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>DIP 高。</returns>
        public static double DeviceToDipHeight(double devicePixels, float scale)
        {
            return devicePixels / SafeScale(scale);
        }

        private static double SafeScale(float scale)
        {
            return scale > 0f ? scale : 1.0;
        }
    }
}
