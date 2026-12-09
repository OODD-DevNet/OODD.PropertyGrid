# OODD.PropertyGrid

一个基于 **SkiaSharp 全自绘**的 .NET 属性网格：内核与宿主框架完全解耦，一套属性模型、一套编辑器、一套渲染/输入管线，配各宿主一层薄适配即可在 WinForms / WPF / Avalonia / Eto.Forms / WinUI 3 / Uno Platform / MAUI 七个平台上得到一致的行为和外观。

目标不是「能看」，而是能**编辑对象、编辑集合、深层嵌套不塌**——多数属性面板把「编辑子属性」实现成「克隆整个父对象→改→赋回」，于是事件断链、引用丢身份、集合不可变、深度一深就炸。OODD.PropertyGrid 从属性模型层根除这些问题。

## 为什么用它

- **路径寻址模型**：每个节点由段序列（`Name` / `Index` / `Key`）定位；读写、通知、撤销、序列化都走路径，绝不克隆父对象。
- **原位变更优先**：编辑子属性 = 在最终叶子上 `SetValue`；集合/字典的结构变更是一等算子（增删、移序、扩容、键值双编辑、重复键检测），不是整表替换。
- **身份图**：同一实例在树里出现多次，编辑三处同步，且只有一个通知订阅；自动检出环与深度超限（显示「引用回环（点击跳转）」而非递归爆栈）。
- **多对象选择**：N 个根对象取属性交集，差异显示 `<多值>`；写入对每个对象各生成一条变更并进同一撤销命令。
- **编辑器集（v1 满配 19 项）**：单行/多行文本、整数、浮点（步长/范围/单位/格式化）、布尔、三态、枚举、flags 多选、日期/时间/日期时间/时间跨度、GUID、Uri、可编辑字符串数组与字典、路径、字体、颜色（拾色器 + 十六进制 + Alpha）、点/尺寸/向量、区间。
- **机制齐备**：自定义编辑器（`EditorAttribute` / 注册表）、`TypeConverter` 双向、验证（`INotifyDataErrorInfo` / `IDataErrorInfo` / `ValidationAttribute`）、默认值回写与「加粗显示非默认」、分类/字母/属性三视图、描述面板、只读与灰化、复制粘贴、状态序列化（JSON 双向）。
- **输入法（IME）**：自绘文本格借窄接口 `ITextInputSource` 接收中文/日文/韩文组合输入；WinForms 走 IMM32，其余走零尺寸隐藏原生编辑控件，Avalonia 走 `TextInputMethodClient`。
- **弹层双路径**：轻量层（自身表面内绘制）与重量层（OS 弹出窗口、独立 Skia 表面）由 `IPopupLayerHost` 择路，最底行下拉也能完整可见。
- **大数据量**：惰性投影 + 会话级搜索索引 + 虚拟行；15 万子行下首帧约 44ms、展开约 28ms、滚屏约 8ms、搜索约 1050ms。
- **主题与 DPI**：颜色/度量令牌、亮暗两套、指标随 DPI 缩放、宿主主题同步握手；DPI 换算每段只做一次。

## 架构

三层产品库 + 七条宿主腿，依赖方向单向：

| 包 | 职责 | 关键约束 |
|---|---|---|
| `OODD.PropertyModel` | 纯托管属性模型：路径寻址、描述符、身份图、结构算子、命令与撤销、验证 | 完全不依赖 Skia，可被纯能力库反向复用 |
| `OODD.Ui` | 自绘内核（布局 / 输入路由 / 焦点 / 文本与输入法 / 弹层 / 主题 / 重绘调度） | 不认识任何宿主框架 |
| `OODD.PropertyGrid` | 网格本体 + 编辑器集 | 不认识任何宿主框架 |

宿主包按框架分包（`OODD.Ui.Hosts.WinForms` / `.Wpf` / `.Avalonia` / `.Eto` / `.WinUi` / `.Uno` / `.Maui`），只负责「把内核画到屏幕上」与平台服务（路径选择、IME、弹层窗口）。

## 支持的框架与目标

- 目标框架：`net461;net462;netstandard2.0;net8.0`（netstandard2.0 供旧框架消费方引用）。
- 宿主：WinForms / WPF / Avalonia / Eto.Forms / WinUI 3 / Uno Platform / MAUI。
- 依赖：仅 SkiaSharp 及其同族官方包（MIT）；不引入 `System.Drawing.Common`、COM Interop 或任何 AGPL / 商业授权依赖。
- 许可：Apache-2.0。

## NuGet 包

所有包都以同一版本号发布到 [nuget.org](https://www.nuget.org/profiles/OODD)，版本真源是仓库的 `v*` tag。

| 包 | 用途 |
|---|---|
| `OODD.PropertyModel` | 纯托管属性模型（路径寻址 / 描述符 / 结构算子 / 撤销 / 验证），不依赖 Skia |
| `OODD.Ui` | SkiaSharp 自绘内核（布局 / 输入 / 焦点 / IME / 弹层 / 主题），不依赖宿主框架 |
| `OODD.PropertyGrid` | 网格本体 + 编辑器集（依赖上面两个） |
| `OODD.Ui.Hosts.WinForms` / `.Wpf` / `.Avalonia` / `.Eto` / `.WinUi` / `.Uno` / `.Maui` | 七个宿主适配层；只需引用你用的那一个，核心库会作为依赖自动带入 |
| `OODD.Ui.Hosts.{WinForms,Wpf,WinUi,Uno,Maui}.Core` | 对应宿主的可复用纯逻辑层（通常无需直接引用，宿主包已依赖） |

每个包都带 `.snupkg` 符号包、Apache-2.0 许可、本 README 作包自述，以及指向本仓库提交的 SourceLink 元数据。

## 快速开始

### 1. 引用包

```bash
dotnet add package OODD.PropertyGrid
dotnet add package OODD.Ui.Hosts.WinForms   # 换成你的宿主
```

包版本跟随仓库 `Directory.Build.props` 中的统一版本。

### 2. 放置控件并绑定对象

各宿主腿提供同源同构的 `PropertyGridControl` / `PropertyGridHost`，共用同一份模型代码。以 WinForms 为例：

```csharp
using OODD.Ui.Hosts.WinForms;

var grid = new WinFormsPropertyGridControl();
grid.Grid.SetRoot(myObject);     // 换成你要编辑的对象
Controls.Add(grid);
```

其它宿主的控件类型：

| 宿主 | 控件类型 |
|---|---|
| WPF | `OODD.Ui.Hosts.Wpf.WpfPropertyGridControl` |
| Avalonia | `OODD.Ui.Hosts.Avalonia.AvaloniaPropertyGridControl` |
| Eto.Forms | `OODD.Ui.Hosts.Eto.EtoPropertyGridControl` |
| WinUI 3 | `OODD.Ui.Hosts.WinUi.WinUiPropertyGridControl` |
| Uno Platform | `OODD.Ui.Hosts.Uno.UnoPropertyGridControl` |
| MAUI | `OODD.Ui.Hosts.Maui.MauiPropertyGridControl` |

所有宿主的核心入口都是 `Grid.SetRoot(object)`——demo 里没有任何处理示例对象的代码，只负责换一个对象交给网格，其余全由库处理。

### 3. 直接跑样例

`samples/` 下每个宿主一个可运行工程，开箱即用：

```bash
dotnet run --project samples/OODD.Sample.WinForms
dotnet run --project samples/OODD.Sample.Wpf
dotnet run --project samples/OODD.Sample.Avalonia
```

WinUI / MAUI 样例在 Windows 上需要 `-p:Platform=x64` 与对应的 Windows SDK 工作负载。

### 4. 从源码构建

```bash
dotnet build OODD.PropertyGrid.slnx
```

`OODD.PropertyGrid.slnx` 收录四个产品工程（`OODD.PropertyModel` / `OODD.Ui` / 两侧测试）；七条宿主腿及其样例、探针工程刻意不在解决方案里，需单独构建（避免 WinUI/MAUI 的 x64 平台要求被解决方案配置改写）。

## 仓库结构

```
src/       产品库、七条宿主腿、内建示例模型
samples/   七个宿主的可运行样例（每宿主一个）
tests/     单元测试与无头行为回归
build/     MSBuild 原生资产补偿 targets（由 Directory.Build.props 导入）
```

## 已知限制（v1）

1. 屏幕阅读器 / 自动化树（各宿主 UIA / ATK / NSAccessibility 需自建）。
2. 复杂文字整形（阿拉伯文、天城文、泰文等连字/双向）——除非显式批准引入 HarfBuzzSharp 破例。
3. RTL 布局。
4. 原生外观一致（Windows 上看不到 Fluent 原生质感，macOS 上不是 AppKit 味）。
5. 拼写检查、自动完成、富文本编辑。
6. 跨控件 / 跨应用拖放。
7. 表格型编辑（`IList<T>` 展开成多列网格，v2）。
8. WebAssembly 头不在 v1 承诺范围。
9. **MAUI（Windows）仅保证编译通过，不保证可运行**：本机启动即崩的根因在 WinUI runtime 原生层（`XamlControlsResources` 的 WinRT 激活返回 `E_FAIL`），不在本仓库代码范围内。

## 维护者发版

发版只有一个动作——推 tag，其余全由 GitHub Actions 完成：

```bash
git tag v0.1.0
git push origin v0.1.0
```

工作流 `.github/workflows/publish-nuget.yml` 会：从 tag 名推导版本（去掉 `v`）→ 逐个 `dotnet pack` 全部 15 个包 → 校验包数量与命名 → 上传到 Actions 工件 → 推送到 nuget.org。已发布的相同版本会被 `--skip-duplicate` 跳过，重跑安全。

**一次性前置**：在仓库 Settings → Secrets and variables → Actions 新建 repository secret `NUGET_API_KEY`（nuget.org 的 API Key，建议只授予本包的 Push 权限）。不配置时工作流会在推送步骤明确报错，不会静默吞掉。

也可以从 Actions 页手动触发（`workflow_dispatch`），在输入框里填版本号即可。

## 许可

Apache License 2.0 —— 详见仓库根目录 [LICENSE](LICENSE)。
