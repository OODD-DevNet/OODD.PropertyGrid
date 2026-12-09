// 系统字体族清单：SkiaSharp 的 SKFontManager 枚举（MIT，非 COM Interop），
// 进程内缓存一份并按 OrdinalIgnoreCase 排序。
//
// 为什么枚举放内核：FontEditor 的族名候选归编辑器自己（网格与样例都不该替它数字体）；
// SkiaSharp 在所有目标框架（net461/net462/netstandard2.0/net8.0）上都带 SKFontManager，
// 不引入新依赖，也不碰 Win32 枚举 API。

using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OODD.Ui.Editors
{
    /// <summary>系统字体族清单。首次访问枚举一次，此后进程内共享。</summary>
    public static class FontFamilyCatalog
    {
        private static readonly Lazy<string[]> _families = new Lazy<string[]>(Load);

        /// <summary>全部族名（已排序）。Windows 上至少有 Arial / Segoe UI 等常驻族。</summary>
        public static IReadOnlyList<string> Families => _families.Value;

        /// <summary>族名在清单里的下标；不在清单里（手打的自定义名）返回 -1。</summary>
        public static int IndexOf(string? family)
        {
            if (string.IsNullOrEmpty(family)) return -1;
            string[] list = _families.Value;
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], family, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static string[] Load()
        {
            // SkiaSharp 3.x：FontFamilies 属性已改成 GetFontFamilies() 方法（skiasharp3 坑位清单）。
            string[]? raw = SKFontManager.Default.GetFontFamilies();
            var list = new List<string>(raw == null ? 0 : raw.Length);
            if (raw != null)
            {
                foreach (string family in raw)
                {
                    if (!string.IsNullOrEmpty(family)) list.Add(family);
                }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list.ToArray();
        }
    }
}
