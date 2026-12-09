// 会开弹层的编辑器：内核与宿主之间那两根线的共同接口。
//
// 为什么要有这个接口：弹层接线有两根线——
//   1. PopupService：弹层往哪儿开（宿主提供的弹层管理器）；
//   2. OwnerCellIndex：弹层挂在哪一格（宿主点击时才知道是哪一行）。
// 这两根线原本挂在 DropdownEditor 上，于是"新增一种会开弹层的编辑器"就等于
// "把七条腿里每一处 as DropdownEditor 都抄一遍"——抄漏一处，
// 表现是"箭头点了没反应"，而且只在那一腿出现。
//
// 抽出接口之后：宿主只认接口，新增编辑器不必再动七条腿。
// 这一条不是洁癖，是上一轮加 flags 编辑器时数出来的接线点数量。

using OODD.Ui.Layer;

namespace OODD.Ui.Editors
{
    /// <summary>会开弹层的编辑器。</summary>
    public interface IPopupHostingEditor
    {
        /// <summary>弹层服务。为空时点击不会打开弹层。</summary>
        IPopupService? PopupService { get; set; }

        /// <summary>
        /// 锚点格子下标。随弹层请求发给宿主，宿主据此把选择结果写回同一格；
        /// 没有锚点时为 -1。
        /// </summary>
        int OwnerCellIndex { get; set; }

        /// <summary>
        /// 单项高度（逻辑单位）。
        ///
        /// 为什么要放进契约：宿主画重量层时按它排行高，内核命中测试也按它算行号。
        /// 两边必须用同一个数——宿主那边若"从总高除以条目数"反推，
        /// 内核给最后一行留半个字高时就会整体偏一档，选中错行。
        /// </summary>
        float ItemHeight { get; set; }
    }
}
