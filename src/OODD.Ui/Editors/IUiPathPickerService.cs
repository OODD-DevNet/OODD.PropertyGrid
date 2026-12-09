// 平台路径选择器契约。
//
// 为什么要有这一层：文件 / 目录对话框是 OS 原生的模态窗口，自绘内核画不出来，
// 也不该画（交接文档第 1 节把它明确留给宿主）。但「浏览按钮」是单元格内的自绘区域，
// 必须住在内核里。把两者接起来的最小契约就是一个接口：编辑器说"我要挑一个路径"，
// 宿主说"挑好了，是这个字符串"。
//
// 关键取舍：**接口实例只在真正实现了选择器的宿主上出现**。
// 没有实现的腿拿不到服务，PathEditor 就干脆不画按钮——画一个点了没反应的按钮
// 是本项目明令禁止的假功能。测试与无 GUI 环境可以直接给网格注入一份假件。
//
// 第二层取舍：契约分同步与异步两份（见 IUiAsyncPathPickerService）。
// 不是图省事照搬平台形状，而是 WinForms / WPF / Eto 的对话框当场就能返回路径，
// Avalonia / WinUI / Uno / MAUI 的原生选择器只能异步完成——把同步那份强行改成异步，
// 代价是整个指针与键盘派发链都要跟着变 async，而收益只是少一个接口。
//
// 代理不启动任何 GUI：本文件只定义调用形状，不 new 任何对话框。

using System;
using System.Collections.Generic;

namespace OODD.Ui.Editors
{
    /// <summary>要挑的是文件还是目录。</summary>
    public enum UiPathPickerKind
    {
        /// <summary>选一个文件。</summary>
        File = 0,

        /// <summary>选一个目录。</summary>
        Directory = 1,
    }

    /// <summary>一次路径选择请求。宿主只读它，编辑器只写它。</summary>
    public sealed class UiPathPickerRequest
    {
        /// <summary>构造请求。</summary>
        /// <param name="kind">文件还是目录。</param>
        /// <param name="currentPath">当前路径，用于让对话框停在同一个位置。</param>
        public UiPathPickerRequest(UiPathPickerKind kind, string currentPath)
        {
            Kind = kind;
            CurrentPath = currentPath ?? string.Empty;
            Filter = string.Empty;
            Title = string.Empty;
        }

        /// <summary>文件还是目录。</summary>
        public UiPathPickerKind Kind { get; set; }

        /// <summary>当前路径（可能为空串）。</summary>
        public string CurrentPath { get; set; }

        /// <summary>
        /// 文件过滤器。语法见 <see cref="ParseFilters"/>；目录选择器忽略它。
        /// 空串表示"不给过滤器"，由各腿用平台默认（通常是"所有文件"）。
        /// </summary>
        public string Filter { get; set; }

        /// <summary>对话框标题；空串表示用宿主默认标题。</summary>
        public string Title { get; set; }

        /// <summary>
        /// 把 <see cref="Filter"/> 拆成（名称, 模式）序列。
        ///
        /// 为什么要进内核：这套语法取自 WinForms / WPF 的 <c>OpenFileDialog.Filter</c>
        /// （<c>名称|模式|名称|模式</c>），而六个平台各自要求不同的表示——
        /// Avalonia 要 <c>FilePickerFileType(名称, 模式数组)</c>、WinUI 只认扩展名集合、
        /// MAUI 要 <c>FileTypeFilter.ParseFromPattern</c>、Eto 要 <c>FileDialogFilter</c>。
        /// 拆分规则只写这一份，六条腿只做"映射"，不再各发明一遍切法。
        ///
        /// 丢弃规则（都是实测出来的口径）：末尾落单的项（只有名称没有模式）丢弃；
        /// 模式为空串的项丢弃；名称为空时用模式当名称，免得对话框里出现一行空白选项。
        /// </summary>
        /// <returns>拆好的过滤器序列；<see cref="Filter"/> 为空时返回空表。</returns>
        public IReadOnlyList<UiPathFilter> ParseFilters()
        {
            var result = new List<UiPathFilter>();
            string raw = Filter ?? string.Empty;
            if (raw.Length == 0) return result;

            string[] parts = raw.Split('|');
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                string pattern = parts[i + 1].Trim();
                if (pattern.Length == 0) continue;
                string name = parts[i].Trim();
                result.Add(new UiPathFilter(name.Length > 0 ? name : pattern, pattern));
            }

            return result;
        }
    }

    /// <summary>一条过滤器：显示名 + 模式串（<c>*.txt</c> 这种，多条以 <c>;</c> 分隔，原样交给平台）。</summary>
    public sealed class UiPathFilter
    {
        /// <summary>构造过滤器。</summary>
        /// <param name="name">显示名。</param>
        /// <param name="pattern">模式串。</param>
        public UiPathFilter(string name, string pattern)
        {
            Name = name ?? string.Empty;
            Pattern = pattern ?? string.Empty;
        }

        /// <summary>显示名。</summary>
        public string Name { get; }

        /// <summary>模式串。</summary>
        public string Pattern { get; }
    }

    /// <summary>宿主提供的原生路径选择器。</summary>
    public interface IUiPathPickerService
    {
        /// <summary>
        /// 此刻是否真的能打开选择器。
        ///
        /// 为什么不能省：很多宿主把「纯逻辑层」编在 netstandard2.0 上，真正能开对话框的
        /// 框架壳层是**可选**的。逻辑层实现了本接口、但壳层没注入处理函数时，
        /// 服务存在却什么都挑不了——若据此画按钮，就是点了没反应的假功能。
        /// PathEditor 只在 CanPick 为 true 时画按钮。
        /// </summary>
        bool CanPick { get; }

        /// <summary>
        /// 打开原生选择器。返回选中的路径；用户取消或选择器不可用时返回 null 或空串。
        /// 返回值必须是可直接写回模型的字符串——编辑器不认识平台路径对象。
        /// </summary>
        /// <param name="request">请求。</param>
        string? Pick(UiPathPickerRequest request);
    }

    /// <summary>
    /// 只能异步完成的原生选择器（Avalonia / WinUI / Uno / MAUI）用的形状。
    /// 与 <see cref="IUiPathPickerService"/> 的分工是"平台能不能当场返回"，不是新旧两版。
    ///
    /// 为什么不用阻塞等待糊过去：原生选择器的完成续体要投递回 UI 线程，而 UI 线程正被我们挡着；
    /// 而且只有 WPF 有 <c>DispatcherFrame</c> 这类嵌套泵原语，WinUI 3 的 <c>DispatcherQueue</c> 根本没有公开的。
    /// 每条腿各造一套模态循环，结果是七种取消语义、七种焦点归还路径——那比多一个接口糟得多。
    /// </summary>
    public interface IUiAsyncPathPickerService
    {
        /// <summary>
        /// 此刻是否真的能发起选择。同 <see cref="IUiPathPickerService.CanPick"/>：
        /// 判据必须是"平台那边现在拿得到窗口 / provider"，不是"这个类实现了接口"。
        /// 无头环境与没有 provider 的后端要给出 false，路径编辑器据此不画按钮。
        /// </summary>
        bool CanPick { get; }

        /// <summary>
        /// 发起一次选择。
        ///
        /// 契约（每条腿都要有对应断言，不能只靠注释）：
        /// · 返回 <c>false</c> = 连发起都失败，此时**不得**调用 <paramref name="callback"/>；
        /// · 返回 <c>true</c>  = 已发起，<paramref name="callback"/> 必须被调用**恰好一次**；
        /// · <c>null</c> 或空串表示用户取消；
        /// · <paramref name="callback"/> 必须投递回发起它的那个线程——编辑器写回后要领一次重绘，
        ///   在别的线程上调会撞上"渲染通道内同步失效"那一类崩溃。
        /// </summary>
        /// <param name="request">请求。</param>
        /// <param name="callback">结果出口。</param>
        /// <returns>是否成功发起。</returns>
        bool BeginPick(UiPathPickerRequest request, Action<string?> callback);
    }
}
