# TermFold 界面全面迁移到 AtomUI

> **状态**：进行中　**建立**：2026-12-12　**基线**：`a74dbba`（0.1.0-preview.6），AtomUI 6.3.3
> **目标**：桌面端只使用 AtomUI 控件与主题，去掉 FluentTheme 与 Avalonia 原生模板控件，按 AtomUI 官方最佳实践编写，使 TermFold 可以作为 AtomUI 仓库下的示范项目。

## 1. 已确认的决定

| 议题 | 决定 | 依据 |
|---|---|---|
| 外观 | **Token 驱动**：AntDesign 语言 + 暗色 + 紧凑密度；5 套配色预设改为 AtomUI 主题定义文件（`*.theme.xml`）。删除 `App.axaml` 中 68 条手写样式，不复制控件模板 | AtomUI《主题定制指南》§7、§18：能用 Token 表达的不写 ControlTheme |
| 主窗口 | 改为 `atom:Window`，使用 CSD 默认标题栏；项目/工作区面包屑放 `LeftAddOn`，命令面板/主题/设置放 `RightAddOn`（`WindowTitleBarButton`）；删除手绘的最小化/最大化/关闭按钮 | 《Window 跨平台定制指南》：Windows 11 贴靠布局、macOS 红绿灯、Linux 装饰由框架负责 |
| 透明材质 | **保留**。`Win32PlatformOptions` 继续把 `WinUIComposition` 放在首位，接受拖动左/上边缘时对向边缘错帧 | 同上指南 §5：需要 AcrylicBlur/Mica 的应用自行调整合成顺序并接受该代价 |
| 代码规范 | 迁移到的代码一律按 AtomUI 仓库规范：控制流必须带 `{}`；能用 AXAML/ControlTheme 表达的界面不在 C# 中拼装；注释说明"为什么" | AtomUI `AGENTS.md`、`docs/engineering/development/code-style-guidelines.md` |

## 2. 关键约束

1. **去掉 FluentTheme 后，任何残留的原生模板控件都会因为没有主题而显示为空白。** AtomUI 只为少数 Avalonia 基础类型提供主题（`ScrollBar`、`ScrollViewer`、`PopupRoot`、`OverlayPopupHost`、`WindowDrawnDecorations` 等）。原生 `Window`、`Button`、`TextBox`、`ComboBox`、`CheckBox`、`ToolTip`、`ContextMenu`、`MenuItem`、`ProgressBar`、`GridSplitter` 都必须替换。因此 FluentTheme 只能在最后一个阶段移除。
2. 第三方终端控件 `Iciclecreek.Avalonia.Terminal` 的模板只用到原生 `ScrollBar`，由 AtomUI 的 `AvaScrollBarTheme` 覆盖，可以去掉 Fluent。
3. Tooltip 必须改用 `atom:ToolTip.Tip` 附加属性；`ToolTip.Tip`（Avalonia）在无 Fluent 时没有模板。
4. 主题切换统一走 `IThemeManager.ApplyAsync(ThemeSelection)`，由 AtomUI 写回 `RequestedThemeVariant`；不再自行维护 `Canvas`/`Surface` 等画刷资源。

## 3. 映射表

| 现状（原生 / 自绘） | AtomUI 替代 |
|---|---|
| `Window`（主窗口、表单对话框、更新窗口） | `atom:Window`；表单类对话框改为 `atom:Dialog` + `atom:Form` |
| `Button` + `Path` 图标（`title-icon`、`status-icon`、`flat`、`accent` 等样式类） | `atom:Button`（`ButtonType` Primary/Default/Text/Link，`SizeType`）+ AntDesign 图标；标题栏内用 `atom:WindowTitleBarButton` |
| `TextBox` | `atom:LineEdit`；多行用 `atom:TextArea`；行内重命名用 `StyleVariant=Borderless` |
| `ComboBox` | `atom:Select` |
| `CheckBox` | `atom:CheckBox` / `atom:ToggleSwitch` |
| `ContextMenu` / `MenuItem` | `atom:ContextMenu` / `atom:MenuItem` |
| `ToolTip.Tip` | `atom:ToolTip.Tip` |
| `ProgressBar` | `atom:ProgressBar` |
| 底部提示条（`NoticeBorder`） | `atom:Alert`（可关闭、带操作按钮） |
| 空状态面板 | `atom:Empty` |
| 自绘分隔线 `Border Height=1` | `atom:Separator` |
| `{DynamicResource Canvas/Surface/Raised/Line/Ink/Muted/Accent}` | `{atom:SharedTokenResource ColorBgLayout/ColorBgContainer/ColorBgElevated/ColorBorderSecondary/ColorText/ColorTextSecondary/ColorPrimary}` |
| `AppThemeCatalog`（C# 常量配色） | `Themes/*.theme.xml`（`AtomUIThemeDefinition` 构建项，生成注册入口） |

## 4. 分阶段计划

| 阶段 | 内容 | 完成标志 |
|---|---|---|
| **1 主题基础** | 5 套配色写成主题定义文件并注册；启动时 `WithInitialTheme`；设置页主题切换走 `ApplyAsync`；所有画刷资源改为 Token 资源 | 切换配色与明暗时全部界面跟随；`AppThemeCatalog` 删除 |
| **2 对话框** | `FormDialog` 改为 `atom:Dialog` + `atom:Form`；设置、项目设置、工具预设、快捷键、更新窗口全部迁移 | 对话框内不再有原生控件 |
| **3 主窗口** | `atom:Window` + 标题栏 add-on；侧栏、状态栏、窗格标题、提示条、空状态、右键菜单、Tooltip 全部迁移 | 主窗口内不再有原生模板控件 |
| **4 收尾** | 删除 `Avalonia.Themes.Fluent` 引用与 `App.axaml` 手写样式；更新 `MainWindow.Verification.cs` 中依赖控件类型的断言；跑 UI 验收、冒烟、数据验证；评估裁剪/AOT 告警 | 构建 0 警告；三套验收全部通过 |

## 5. 进度记录

| 日期 | 阶段 | 记录 |
|---|---|---|
| 2026-12-12 | — | 方案确定，开始阶段 1 |
| 2026-12-12 | 阶段 1–4 | 主题包（5 套 `Themes/*.theme.xml`）、对话框（`FormDialog` / `UpdateWindowBase`）、主窗口（`atom:Window` + add-on + `Alert` / `Empty` / `MenuItem` / `ToolTip`）迁移完成，移除 `Avalonia.Themes.Fluent` 与 `AppThemeCatalog`。Release 构建 0 警告；数据验证（91 项）、会话冒煙测试、UI 验收（59 项）及 `win-x64` 自包含发布均已通过（NativeAOT 需 .NET SDK 10.0.403+，本机为 10.0.402） |
