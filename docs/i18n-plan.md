# TermFold 多语言适配（i18n）规划

> **目标语言**：简体中文（`zh-CN`，默认）、繁體中文（`zh-TW`）、English（`en-US`），支持 `system` 跟随系统语言。
> **核心约束**：必须兼容 NativeAOT / 裁剪（零反射、零动态 `ResourceManager` 运行时扫描），并与 AtomUI 内置控件语言包同步切换。

---

## 1. 整体架构

### 1.1 语言配置与持久化
- **`AppSettings.Language`**（`src/TermFold.Data/Models.cs`）：
  - 允许值：`"system"`（默认或按安装环境）、`"zh-CN"`、`"zh-TW"`、`"en-US"`。
  - 校验与持久化：在 `TermFoldStore.Validate(AppSettings)` 中校验白名单，非法值回退 `"zh-CN"`。
- **启动时机（`Program.cs`）**：
  - 在 `LoadStartupSettings()` 读取后，首帧创建 `MainWindow` 之前设定 `CultureInfo.CurrentUICulture` / `CultureInfo.CurrentCulture` 与 AtomUI 语言（`LanguageVariant` / `UseAtomUI` 语言配置），避免首帧闪现默认语言后二次重绘。

### 1.2 AtomUI 内置控件同步
- AtomUI 自带 `Empty`（如「暂无数据」）、`Form` 必填提示、`Window` 标题栏按钮辅助名称、`Select` 空态等文案，通过 AtomUI 的语言上下文随 `zh-CN` / `zh-TW` / `en-US` 同步切换。

### 1.3 应用自身文案方案（AOT 安全 + 支持热切换）
推荐采用 **强类型键 + 编译期静态字典 / ResourceDictionary**，不依赖 `.resx` 反射加载：

1. **键目录（`LocalizationKeys` / `Strings`）**：
   - 建立 `src/TermFold.Desktop/Localization/Strings.cs`（静态只读字典或 `FrozenDictionary<string, string>`，按 `zh-CN`、`zh-TW`、`en-US` 三份编译期内联映射，或从内嵌 JSON + SourceGen `DesktopJsonContext` 加载）。
   - 提供 `Strings.T(string key)` 与格式化 `Strings.F(string key, params object[] args)`。
2. **AXAML 绑定（`{l10n:Tr Key}` 标记扩展或 `DynamicResource`）**：
   - 为 `MainWindow.axaml` 与 `App.axaml` 提供轻量 `TrExtension : MarkupExtension`（配合 `IObservable<string>` 或语言变更时刷新 `DynamicResource`），这样 AXAML 中直接写 `Text="{l10n:Tr Sidebar.Projects}"`、`atom:ToolTip.Tip="{l10n:Tr Toolbar.SettingsTip}"`。
3. **热切换机制**：
   - 在设置页「外观与语言」中提供 `Select`（跟随系统 / 简体中文 / 繁體中文 / English）。
   - 切换后立即更新当前语言字典，重刷 `RenderNavigation()`、`RenderWorkspaceAsync()`、状态栏及窗口标题 AddOn；已打开的对话框关闭后下次打开自动使用新语言。

---

## 2. 需迁移的模块与清单

| 模块 | 文案范围 | 预计工作量 |
|---|---|---|
| **主窗口 AXAML**（`MainWindow.axaml`） | 标题栏提示、侧栏标题、欢迎页、状态栏初始文案、详情面板标题与按钮 | 0.5 天 |
| **主窗口逻辑**（`MainWindow.*.cs`） | 侧栏右键菜单、窗格右键菜单、状态点 Tooltip、命令面板项、退出提示、Notice 消息 | 1.5 天 |
| **对话框与更新窗口**（`Dialogs.cs`、`UpdateWindows.cs`、`Shortcuts.cs`） | `FormDialog` 按钮（保存/取消/重置）、设置页表单标签与说明、快捷键名称、更新下载/安装进度文案 | 1 天 |
| **数据与诊断错误文案**（`TermFold.Data` / `SessionHost`） | 尽量保留错误码 `ErrorCodes`，由桌面端按 `Code` 映射本地化错误提示（解决 `TF-Q-4` 的本地化前置条件） | 0.5 天 |
| **UI 验收断言改造**（`MainWindow.Verification.cs`） | 目前多处按中文文本匹配按钮（如 `"保存"`、`"重置"`、`"退出自动关闭验证"`），需改为按 `Name` / `AutomationProperties.AutomationId` 或 `Strings.T(...)` 断言，并新增 `zh-CN` / `zh-TW` / `en-US` 切换校验 | 0.5 天 |

---

## 3. 分阶段实施路线

1. **阶段 A（基础设施）**：`AppSettings.Language` 落库与校验；实现 `Strings` 三语字典（`zh-CN` / `zh-TW` / `en-US`）与 `TrExtension`；接通 AtomUI 语言与设置页语言下拉框。
2. **阶段 B（界面全量抽取）**：将 `MainWindow.axaml`、`MainWindow.*.cs`、`Dialogs.cs`、`UpdateWindows.cs`、`Shortcuts.cs` 全部硬编码中文替换为 `Strings` 键；补齐 `zh-TW` 与 `en-US` 翻译（`zh-TW` 注意术语本地化，如「工作區」「終端機」「分割畫面」「重新命名」等，不只是简繁字面转换）。
3. **阶段 C（错误码本地化 + 验收重构）**：桌面端将 `SessionException.Code`（`ErrorCodes.*`）映射为三语文案；改造 `MainWindow.Verification.cs` 摆脱硬编码中文断言，增加三语切换验收项。

---

## 4. 验收标准
- [ ] 设置页切换 `简体中文` / `繁體中文` / `English` 后，主窗口、侧栏、窗格右键菜单、命令面板、设置对话框、更新窗口均无残留未翻译文本。
- [ ] AtomUI 内置控件（如 `Empty`、`Form`、`Select`）文案与所选语言一致。
- [ ] 切换语言后无需重启即可生效，重启后持久化保留。
- [ ] Release + NativeAOT 构建 0 新增反射/裁剪警告；三语环境下 `verify-ui` 全部通过。
