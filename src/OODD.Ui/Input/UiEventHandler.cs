// L4 输入：控件树的事件入口。
//
// 宿主只做一件事——把归一化事件交给这里。怎么落到控件上、焦点怎么走、
// 弹层怎么关、滚轮谁消费，全在这一个类里，避免七个宿主各写一遍。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Controls;
using OODD.Ui.Layer;
using OODD.Ui.Editors;

namespace OODD.Ui.Input
{
    /// <summary>
    /// 把归一化输入事件落到控件树上的处理器。
    /// </summary>
    public sealed class UiEventHandler : IUiEventHandler
    {
        private readonly UiRoot _root;
        private UiWidget? _capture;
        private UiModifiers _modifiers;
        private UiWidget? _imeTarget;
        private bool _imeComposing;
        private UiWidget? _hover;

        /// <summary>构造处理器，并把弹层管理器挂在它身上。</summary>
        public UiEventHandler(UiRoot root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            Popups = new PopupLayerManager(root);
        }

        /// <summary>内核根对象。</summary>
        public UiRoot Root
        {
            get { return _root; }
        }

        /// <summary>弹层管理器。三条关闭路径都落在这里。</summary>
        public PopupLayerManager Popups { get; }

        /// <summary>当前修饰键状态。</summary>
        public UiModifiers Modifiers
        {
            get { return _modifiers; }
        }

        /// <summary>当前持有指针捕获的控件。</summary>
        public UiWidget? CapturedWidget
        {
            get { return _capture; }
        }

        /// <summary>是否有控件持有指针捕获。</summary>
        public bool IsPointerCaptured
        {
            get { return _capture != null; }
        }

        /// <summary>
        /// 最近一次滚轮是否被消费。归一化输入的 OnPointerWheel 返回 void，
        /// 宿主要判断"该不该自己滚"就得看这个标志——越界与到头都不消费。
        /// </summary>
        public bool LastWheelConsumed { get; private set; }

        // ---------- 命中 ----------

        /// <summary>自顶向下找最深命中控件。不可见、不可用的控件不参与命中。</summary>
        public UiWidget? HitTest(SKPoint point)
        {
            return DeepestHit(_root.Root, point);
        }

        private static UiWidget? DeepestHit(UiWidget node, SKPoint point)
        {
            if (!node.HitTest(point)) return null;
            UiWidget? deeper = node.HitChild(point);
            return deeper ?? node;
        }

        // ---------- 指针 ----------

        /// <summary>指针按下：先关弹层（点外面），再命中、给焦点、派发。</summary>
        public void OnPointerDown(PointerPoint point)
        {
            SKPoint p = new SKPoint(point.X, point.Y);

            if (Popups.IsOpen)
            {
                if (Popups.HitTest(p))
                {
                    Popups.SelectAt(p);
                    Kick();
                    return;
                }
                // 点外面默认只收层、吃掉这一击：防点空白误触底层控件
                // （既有契约，见 UiEventHandlerContractTests）。
                // 但落点是"另一个能开弹层的格"时不能吞：用户从 A 下拉直接点 B 下拉，
                // 这一击本该一次切换到 B；吞掉的表现就是"下拉框有时候点不开"，
                // 必须再点一次才开。收掉旧层后继续走常规派发即可。
                UiWidget? anchor = HitTest(p);
                var anchorHost = anchor as IPopupAnchorHost;
                bool handoff = anchorHost != null && anchorHost.HasPopupAnchor;
                Popups.Close();
                if (!handoff)
                {
                    Kick();
                    return;
                }
            }

            UiWidget? hit = HitTest(p);
            _capture = hit;

            if (hit == null)
            {
                // 点在空白处：清焦点，顺带触发上一个编辑器的失焦提交。
                _root.SetFocus(null);
                ReconcileImeTarget();
                Kick();
                return;
            }

            EnsurePopupService(hit);
            _root.SetFocus(FocusTargetOf(hit));

            IUiPointerHandler? handler = hit as IUiPointerHandler;
            if (handler != null) handler.OnPointerDown(point);

            ReconcileImeTarget();
            PushCaretToDevice();
            Kick();
        }

        /// <summary>指针移动：捕获期间只送给捕获者。悬停高亮/描述行随移动变化，也要补帧。</summary>
        public void OnPointerMove(PointerPoint point)
        {
            UiWidget? target = _capture;
            if (target == null) target = HitTest(new SKPoint(point.X, point.Y));

            // 命中控件变了：旧控件（及其子树）不再被指针覆盖，通知它清悬停态。
            // 这一手修掉了"指针移出网格后，最后悬停那一行高亮卡住不消"的视觉残留
            // —— 宿主把指针移到控件外（例如坐标落在表面之外）时 HitTest 返回 null，
            // 旧代码不会把这件事告诉网格，高亮就一直留着。
            // 同一控件内移动不重复通知（避免无谓的清-设抖动，也省一次遍历）。
            if (!ReferenceEquals(target, _hover))
            {
                NotifyPointerLeave(_hover);
                _hover = target;
            }

            IUiPointerHandler? handler = target as IUiPointerHandler;
            if (handler != null)
            {
                handler.OnPointerMove(point);
                Kick();
            }
        }

        /// <summary>指针抬起：送完就释放捕获。</summary>
        public void OnPointerUp(PointerPoint point)
        {
            UiWidget? target = _capture;
            _capture = null;
            if (target == null) return;
            IUiPointerHandler? handler = target as IUiPointerHandler;
            if (handler != null)
            {
                handler.OnPointerUp(point);
                Kick();
            }
        }

        /// <summary>
        /// 捕获丢失：宿主失焦、窗口隐藏或宿主自己撤销了捕获。
        /// 捕获者必须回滚未决操作，不能留下半截状态。
        /// </summary>
        public void OnCaptureLost()
        {
            UiWidget? target = _capture;
            _capture = null;
            if (target != null)
            {
                IUiPointerHandler? handler = target as IUiPointerHandler;
                if (handler != null)
                {
                    handler.OnPointerCaptureLost();
                    Kick();
                }
            }

            // 捕获丢失通常伴随着指针离开（窗口失焦 / 隐藏），顺手清掉悬停态，
            // 否则最后悬停的那一行高亮会卡在控件上。
            if (_hover != null)
            {
                NotifyPointerLeave(_hover);
                _hover = null;
            }

            // 宿主不在了，弹层通常也该收掉——但"开重量层"这一步本身就会让宿主
            // 把焦点移进弹层窗口，主控件随即 LostFocus → CaptureLost，于是这条链路
            // 会在弹层刚打开的同一瞬间跑到这里。旧实现无条件 Popups.Close() 的表现
            // 就是「层刚开就被自己收掉」，而 Close 回灌的 HidePopup 又会在
            // Popup.IsOpen=true 的 setter 里反向写 false（Avalonia 真机重入崩溃）。
            //
            // 打开事务留给一次豁免（见 PopupLayerManager.TryConsumeOpeningFocusLoss）：
            // 无论那次失焦是同步到达还是排在 Dispatcher 队列里，都只豁免这一次；
            // 用户真的切走窗口时的下一次失焦仍按既有契约收层。轻量层不消费豁免，
            // 老契约一字不改。
            if (!Popups.TryConsumeOpeningFocusLoss()) Popups.Close();
        }

        /// <summary>滚轮：从命中的控件向上找能消费的；越界与到头都不消费，交给父级或宿主。</summary>
        public void OnPointerWheel(PointerPoint point, float delta)
        {
            LastWheelConsumed = false;
            if (Popups.IsOpen)
            {
                // 窗口化列表（字体族下拉）的滚轮是滚弹层自己的可见窗口，不是关层；
                // 内容不认滚轮才走既有关层路径——老弹层（下拉/flags/日历）行为一字不改。
                if (Popups.WheelScroll(delta))
                {
                    LastWheelConsumed = true;
                    Kick();
                    return;
                }

                // 滚动是弹层的三条关闭路径之一：滚动时列表留在原地就是错的。
                Popups.Close();
                LastWheelConsumed = true;
                return;
            }

            SKPoint p = new SKPoint(point.X, point.Y);
            UiWidget? node = HitTest(p);
            while (node != null)
            {
                IUiWheelHandler? wheel = node as IUiWheelHandler;
                if (wheel != null && node.Bounds.Contains(p))
                {
                    if (wheel.OnWheel(delta, p))
                    {
                        LastWheelConsumed = true;
                        Kick();
                        return;
                    }
                }
                node = node.Parent;
            }
        }

        // ---------- 键盘 ----------

        /// <summary>按键按下：焦点控件先拿机会，没消费才走焦点管理。</summary>
        public void OnKeyDown(KeyInfo key)
        {
            _modifiers = UiModifiers.FromKey(key);

            if (Popups.IsOpen && key.Action == KeyAction.Escape)
            {
                Popups.Close();
                Kick();
                return;
            }

            // 弹层开着且内容认键盘：方向键挪高亮、回车确认，先于焦点控件处置——
            // 内容不认（flags 复选 / 日历 / 测试假件）HandleKey 返回 false，
            // 按键原样落到焦点控件，老契约一字不改。
            if (Popups.IsOpen && Popups.HandleKey(key))
            {
                Kick();
                return;
            }

            UiWidget? focused = _root.FocusedWidget;
            if (focused != null)
            {
                IUiKeyHandler? handler = focused as IUiKeyHandler;
                if (handler != null && handler.OnKey(key))
                {
                    // 方向键 / Home / End 都挪光标，宿主的候选窗与 IME 代理得跟着走。
                    ReconcileImeTarget();
                    PushCaretToDevice();
                    Kick();
                    return;
                }
            }

            switch (key.Action)
            {
                case KeyAction.Tab:
                    _root.SetFocus(UiFocusRing.Next(_root.Root, focused, key.Shift));
                    Kick();
                    return;
                case KeyAction.Left:
                case KeyAction.Up:
                    _root.SetFocus(UiFocusRing.SiblingNext(_root.Root, focused, false));
                    Kick();
                    return;
                case KeyAction.Right:
                case KeyAction.Down:
                    _root.SetFocus(UiFocusRing.SiblingNext(_root.Root, focused, true));
                    Kick();
                    return;
                case KeyAction.Home:
                    _root.SetFocus(UiFocusRing.FirstFocusable(_root.Root));
                    Kick();
                    return;
                case KeyAction.End:
                    _root.SetFocus(UiFocusRing.LastFocusable(_root.Root));
                    Kick();
                    return;
                default:
                    return;
            }
        }

        /// <summary>按键抬起。</summary>
        public void OnKeyUp(KeyInfo key)
        {
            _modifiers = UiModifiers.FromKey(key);
        }

        /// <summary>文本输入：只送给焦点控件。</summary>
        public void OnTextInput(TextInputEvent text)
        {
            if (string.IsNullOrEmpty(text.Text)) return;
            UiWidget? focused = _root.FocusedWidget;
            IUiTextInputHandler? handler = focused as IUiTextInputHandler;
            if (handler == null) return;
            if (!handler.OnTextInput(text.Text)) return;

            // 直接键入的正文不属于任何组合串。上一笔组合还挂着的话先收尾，
            // 否则宿主以为仍在组合里，候选窗会一直跟着这个格子。
            CloseHostComposition();
            PushCaretToDevice();
            Kick();
        }

        /// <summary>输入法组合区变化：送给焦点控件，再把组合状态与插入符位置交还宿主。</summary>
        public void OnComposition(TextCompositionEvent composition)
        {
            UiWidget? focused = _root.FocusedWidget;
            IUiTextInputHandler? handler = focused as IUiTextInputHandler;
            if (handler == null) return;
            if (!handler.OnComposition(composition.Composing, composition.Start, composition.Length)) return;

            ITextInputSource? input = _root.Host.TextInput;
            if (input == null) return;

            // 只在"刚开始组合"或"组合换到了别的格子"时发 StartComposition。
            // 每次都发，宿主就会反复重建候选窗，字还没选完窗就跳回第一个候选。
            if (!_imeComposing || !ReferenceEquals(_imeTarget, focused))
            {
                _imeComposing = true;
                _imeTarget = focused;
                input.StartComposition();
            }
            input.UpdateComposition(composition.Composing, composition.Start + composition.Length);
            PushCaretToDevice();
            Kick();
        }

        /// <summary>
        /// 输入法组合结束并提交：送给焦点控件，然后无条件告诉宿主"组合结束了"。
        ///
        /// 无条件是因为这一路的发起方是宿主：它已经从平台输入法那儿收到了提交，
        /// 就算网格里没有编辑器接住（只读格、没焦点格），宿主的组合态也必须落地。
        /// 只在内核消费时才通知的表现是候选窗还挂着，而格子里一个字都没有。
        /// </summary>
        public void OnCompositionCompleted(string text)
        {
            UiWidget? focused = _root.FocusedWidget;
            IUiTextInputHandler? handler = focused as IUiTextInputHandler;
            if (handler != null) handler.OnCompositionCompleted(text);

            _imeComposing = false;
            _imeTarget = null;
            ITextInputSource? input = _root.Host.TextInput;
            if (input != null) input.EndComposition(text);
            PushCaretToDevice();
            Kick();
        }

        /// <summary>
        /// 输入处理完之后补的"那一脚"：请宿主安排一次重绘。
        ///
        /// 帧调度器的 kick 通道（RequestFrame → 宿主 RequestRepaint）
        /// 早就建好了，但内核的输入分发从不调用它——控件状态在指针/键盘事件里变了，
        /// 画面却停在旧帧，表现就是"点了没反应"，而且七个宿主全都一样。
        /// headless 探针永远直接调 RenderTo，不走这条通道，所以测不出来。
        /// 在这里统一补：任何被分发的输入之后都请一次帧；调度器负责合并与空闲停表。
        /// </summary>
        private void Kick()
        {
            _root.Frames.RequestFrame();
        }

        /// <summary>内核这一侧认为的组合是否还挂着。</summary>
        public bool IsCompositionReported
        {
            get { return _imeComposing; }
        }

        // ---------- 宿主回程 ----------

        /// <summary>收掉宿主那头的组合态。没报过开始就是 no-op。</summary>
        private void CloseHostComposition()
        {
            if (!_imeComposing) return;
            _imeComposing = false;
            _imeTarget = null;
            ITextInputSource? input = _root.Host.TextInput;
            if (input != null) input.EndComposition(string.Empty);
        }

        /// <summary>焦点换了人：上一格没结完的组合收掉，别让候选窗挂在旧格上。</summary>
        private void ReconcileImeTarget()
        {
            if (_imeComposing && ReferenceEquals(_imeTarget, _root.FocusedWidget)) return;
            CloseHostComposition();
        }

        /// <summary>
        /// 把焦点控件的插入符换算成**设备像素**矩形交还宿主。
        ///
        /// 换算只有这两步：先逐层套视口把内容坐标换成表面坐标，再乘一次 DPI。
        /// 宿主要自己反推就得把这两步各写一遍，七个宿主七遍。
        /// </summary>
        private void PushCaretToDevice()
        {
            UiWidget? widget = _root.FocusedWidget;
            IUiCaretRectProvider? provider = widget as IUiCaretRectProvider;
            if (provider == null) return;

            SKRect logical = provider.CaretLogicalRect;
            if (logical.Height <= 0f) return;

            ITextInputSource? input = _root.Host.TextInput;
            if (input == null) return;

            SKRect surface = UiSurfaceMapping.ToSurface(logical, widget);
            float scale = _root.Host.ScaleFactor > 0f ? _root.Host.ScaleFactor : 1f;
            input.SetCaretDeviceRect(new SKRect(
                surface.Left * scale,
                surface.Top * scale,
                surface.Right * scale,
                surface.Bottom * scale));
        }

        // ---------- 内部 ----------

        /// <summary>
        /// 焦点该落在谁身上：命中控件本身可获焦就落它，否则沿父链找最近的可获焦祖先。
        /// </summary>
        private static UiWidget? FocusTargetOf(UiWidget hit)
        {
            UiWidget? node = hit;
            while (node != null)
            {
                if (UiFocusRing.IsFocusable(node)) return node;
                node = node.Parent;
            }
            return null;
        }

        /// <summary>
        /// 会开弹层的编辑器没被显式接上弹层服务时，就地接上本处理器的弹层管理器。
        /// 少这一步的表现是"箭头点了没反应"，很难在别的宿主上查出来。
        /// </summary>
        private void EnsurePopupService(UiWidget hit)
        {
            UiWidget? node = hit;
            while (node != null)
            {
                // 这里认的是接口而不是具体编辑器：新增一种会开弹层的编辑器
                // （flags 复选、颜色拾色器……）不必再回来改这一处。
                var hosting = node as IPopupHostingEditor;
                if (hosting != null && hosting.PopupService == null)
                {
                    hosting.PopupService = Popups;
                }
                node = node.Parent;
            }
        }
        /// <summary>
        /// 指针离开旧命中控件：沿父链找最近的 <see cref="IUiPointerLeave"/> 通知它清悬停态。
        ///
        /// 控件树可能在两次移动之间被重建（虚拟化把一批行控件换掉了），旧控件已被摘出树，
        /// 父链断开就找不到通知目标——这没关系，新命中会重新设置悬停，不会留下错误的常亮高亮。
        /// </summary>
        private static void NotifyPointerLeave(UiWidget? widget)
        {
            UiWidget? node = widget;
            while (node != null)
            {
                var leave = node as IUiPointerLeave;
                if (leave != null)
                {
                    leave.OnPointerLeave();
                    return;
                }

                node = node.Parent;
            }
        }
    }
}
