// 二维网格弹层内容（拾色器调色板用）。
//
// 为什么要另立一个契约，而不是把 IPopupContent 改宽：
//   IPopupContent 的命中模型是**竖直列表**——管理器按 (y - top) / ItemHeight 算行号，
//   候选项是一列文本。拾色器要的是 rows × columns 的色块网格，
//   一个点落在哪一格得同时看 x 与 y，竖直列表那套算不出来：
//     · 同一行里有多格，只按 y 算会把整行当成一项；
//     · 格子之间有缝，点缝里不该选中任何一格。
//   把二维命中塞进 SelectItem(int index) 表达不了「点的是哪个坐标」，
//   而二义性的契约每加一个实现就多一份错法（与 IPopupCheckListContent 同一条理由）。
//
// 一条不能错的纪律：**命中几何是内容自己的事实，不是管理器的**。
// 管理器只把表面坐标的点递进来；哪一格、格多大、缝多宽，都由内容按它自己
// 绘制时用的同一份几何算——画出来的格与点得中的格必须是同一份，否则看得见点不中。
//
// 重量层分两种：WinForms 开窗后仍调内核 PaintContent，画的也是这张网格，命中经
// WinFormsPropertyGridHost.SelectPopupAt → 管理器 SelectAt 走二维（SelectAtPoint）；
// 其余六腿拿 Items（色块的 Hex 文本）画成竖直列表，点选回报下标走既有 SelectItem。
// 三路挑同一份色：六腿一个字不用改，WinForms 只把命中从「竖直下标」改成二维
// （老下标逻辑对网格会丢列错行＝画了点不中，见交接文档 0.25）。

using SkiaSharp;

namespace OODD.Ui.Layer
{
    /// <summary>二维网格弹层内容。</summary>
    public interface IPopupGridContent : IPopupContent
    {
        /// <summary>
        /// 二维命中：点落在哪一格就选哪一格。**表面坐标**（与 SurfaceBounds 同一空间）。
        /// 命中几何必须与 PaintContent 绘制时用的同一份，画与点同源。
        /// </summary>
        /// <param name="surfacePoint">指针位置（表面坐标）。</param>
        /// <returns>点中了一格 true；点在缝里或网格外 false。</returns>
        bool SelectAtPoint(SKPoint surfacePoint);
    }
}