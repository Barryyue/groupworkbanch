# TermFold 问题清单与整改方案

> **评审日期**：2026-12-10　**评审基线**：`main@1aab11f` + 工作区未提交改动（0.1.0-preview.1）
> **评审范围**：`src/` 全部 5 个项目、`tests/`、`scripts/`、`.github/workflows/`、README 与 docs
> **配套文档**：[竞品分析](competitive-analysis.md)（"该做什么"）· [深度对比](competitive-deep-dive.md)（"别人做到哪一步"）· [版本规划](roadmap.md)（"什么时候做"）· [优化执行清单](optimization-backlog.md)（**当前唯一的执行与状态记录**）· 本文（历史问题评审记录）
>
> ⚠️ **状态迁移说明（2026-12-10）**：本文是**历史评审记录**，不再作为待办的唯一来源。仍然有效的待办已按 TF-P0/P1/P2 编号迁入 [optimization-backlog.md](optimization-backlog.md) 并带验收口径；本文保留原始发现与整改思路，供追溯。新增问题请直接进 backlog，不要在本文件追加编号。

严重度：**P0** 数据/会话丢失、发布阻塞 ｜ **P1** 核心体验缺陷或文档与实现不符 ｜ **P2** 健壮性/性能 ｜ **P3** 工程卫生

---

## 当前整改状态（2026-12-10，源码 0.1.0-preview.2）

以下原始走查保留为评审记录；历史代码行号、仓库状态和结论不再代表当前实现。整改基于 `c8c2632`，未提交或推送；已交付安装包仍为 preview.1。

| 条目 | 当前状态与证据 |
|---|---|
| #1 会话/工作区恢复 | 已修核心链路：历史标记、保留窗格/布局/标题/cwd、单格/工作区重启、ask/auto/never。真实 UI 验收含杀 Host 后恢复三窗格并全部启动。ResumeArguments 仅保存为可编辑模板，重启仍沿用原参数，尚未接入 AI 专属 resume。 |
| #2 退出窗格 | 已修：graceful 默认正常退出关闭、错误退出保留输出；always/never 设置，Enter 重启、Esc 关闭。UI 验收覆盖非零退出及错误输出。 |
| #3 Shell profile | 已修：普通新 Shell 走 EnvironmentResolver，加载用户 profile；验证模式仍可禁用 profile。 |
| #4 默认项目 | 已修：使用用户主目录及其目录名。 |
| #5 Host 路径 | 已修：显式数据目录隔离 pipe/state/log；默认路径导入旧 Host 历史、保留旧 pipe 兼容性；显示 Host 版本不匹配提示和空闲重启入口。 |
| #6 安装器 | 已增加受控 shutdown、等待 Host 退出、升级/卸载确认、静默运行阻止及按安装路径限定的旧版回退。Inno 编译通过；尚待干净机器完整安装/升级/卸载验收。 |
| #7 输出自动重连 | 已修：传输断线后自动重连同一会话，按输出偏移裁掉重叠回放、每字节只交付一次；回放缓冲已淘汰缺口或会话被替换时报告可读错误并且不伪造进程退出、不合并两段输出。持续失败仍会提示重新打开窗格以读取现有回放。 |
| #8 UI 轮询 | 部分完成：无会话变化时跳过全量导航重建；仍为 3 秒轮询，事件推送与数据绑定留待 preview.3。 |
| #9 写盘与日志 | 已修：状态脏标记，500 ms 定时合并异步变化；管理操作即时保存；日志保留一份 .1；ReplayEnabled/LogEnabled 在后台启动时实际传入。 |
| #10 关闭确认 | 已修：运行会话/工作区关闭前确认，可不再提示。 |
| #11 cwd | 已修：Host 解析输出中的 OSC 7（BEL/ST、跨读分片、有界），仅接受本机 file URI 且目录存在的值，更新会话目录并用于 restart 与恢复；无 OSC 7 输出时保留启动 cwd。多行提示符或非标准 shell 未报告时不会猜测目录。 |
| #12 未接线能力 | 部分完成：Replay/Log 生效、删除无用 first；LaunchPlan/Import 模式等待后续 UI 接线。 |
| #13 UI 架构 | 待 0.2.0 逐步迁移；移除未使用 Mvvm 包，不进行整窗重构。 |
| #14 测试 | 增加数据恢复回归和真实 UI 场景，Windows CI 接入真实 UI 验收及证据上传；xUnit/Headless 迁移待后续，云端运行尚未确认。 |
| #15 仓库卫生 | third_party 已忽略；本次取消跟踪 .idea（本机保留），删除依赖第三方源码的过时 GroupWorkbench.slnx，统一 TermFold.slnx。历史提交不改写。 |
| #16 竞品事实 | 保留此前修订，不把竞品能力当作本项目已完成能力。 |

协议仍为 v1，以新增可选字段保持旧 JSON 兼容；不对尚未实现的事件推送/字节恢复协议提前声明 v2。当前全量构建 0 警告/错误，数据 79 项、真实 UI 36 项及后端 PTY smoke 通过，详细执行范围和发布前剩余验收见 [整改验收记录](remediation-verification.md)。

## 0. 原始结论速览

架构底子是好的：双进程隔离（UI 关了 PTY 还在）、有界 replay、源生成 JSON、命名管道 `CurrentUserOnly`、Git 只读查询的防注入处理、更新包的仓库/版本/大小/SHA256 四重校验，这些都做得比多数竞品扎实。

**最大的问题是"持久化"这个核心卖点只做了一半**：后台进程重启（如电脑重启）之后，所有会话、工作区、分屏全部丢失；README 和 UI 文案承诺的"历史会话可重启"在 UI 中没有入口。而竞品（herdr、DPlex、Terry、ccmanager、Zellij）在 2026 年已经普遍做到"重启后恢复布局 + cwd + 启动命令 / agent resume"。这一项应作为 preview.2 的首要任务。

| # | 问题 | 严重度 | 建议版本 |
|---|---|:---:|---|
| 1 | 后台重启后会话/工作区被自动删除，"重启"按钮不存在 | **P0** | preview.2 |
| 2 | 进程退出即关闭窗格，崩溃输出无法查看 | **P1** | preview.2 |
| 3 | 默认 Shell 强制 `-NoProfile` / `--noprofile` | **P1** | preview.2 |
| 4 | 首次启动默认项目名硬编码 `groupcli-clone` | **P1** | preview.2 |
| 5 | Host 状态/日志目录不跟随 `TERMFOLD_DATA` | **P1** | preview.2 |
| 6 | 安装/升级/卸载不处理正在运行的 SessionHost | **P0** | preview.2 |
| 7 | 输出突发时附着断开且不自动重连，窗格"冻住" | **P2** | preview.3 |
| 8 | 3 秒轮询 + 全量重建侧边栏 | **P2** | preview.3 |
| 9 | Host 每秒无条件写状态文件；日志超限直接清空 | **P2** | preview.3 |
| 10 | Ctrl+Shift+W 关闭运行中会话无确认 | **P2** | preview.2 |
| 11 | cwd 只记录启动目录，Git 状态不跟随 `cd` | **P2** | preview.3（随 OSC 7） |
| 12 | 死代码 / 未接线的数据层能力 | **P3** | 持续 |
| 13 | MainWindow 命令式 UI，难测试 | **P3** | 0.2.0 起逐步 |
| 14 | 测试体系：无单测框架，UI 验收不进 CI | **P3** | preview.2 起 |
| 15 | 仓库卫生：394 MB 未忽略目录、提交粒度 | **P3** | 立即 |
| 16 | 竞品文档存在事实错误 | **P3** | 已在本次修订 |

---

## 1. P0 / P1：必须先修

### 1.1 后台重启后会话与工作区全部丢失（P0）

**现象**
- `SessionHost` 启动时把上次的会话全部标记为 `exited` 放入 `_history`（`src/Workbench.SessionHost/Program.cs` `LoadState`）。
- UI 的 `RefreshAsync` 对**所有** `State == "exited"` 的会话调用 `CloseExitedPane` + `DeleteAsync`（`src/Workbench.Desktop/MainWindow.axaml.cs:110-121`），历史在首次刷新时就被删掉。
- `RestoreRunningWorkspaces` 只保留 `running` 会话（`MainWindow.Workspaces.cs`），工作区随之被清空。
- `MainWindow.Panes.cs:127` 提示"点击上方「重启」"，但全项目没有任何地方调用 `SessionClient.RestartAsync`。
- README 写的是 "Host restart preserves historical session metadata"。**文档、文案与实现三者不一致。**

**影响**：电脑重启、Host 崩溃或被杀后，用户的项目分屏布局、终端标题全部消失。这正是产品定位"项目分组 + 每格标题 + 标题持久化"的核心。

**整改**
1. 区分两种 exited：`exitedThisRun`（本次 Host 生命周期内退出，可按现策略处理）和 `restoredHistory`（Host 重启后从状态文件恢复），在 `SessionInfo` 增加 `Origin` 或 `RestoredFromState` 字段（协议版本 +1，或用可选字段保持兼容）。
2. `RefreshAsync` 只自动清理 `exitedThisRun`，对 `restoredHistory` 保留窗格。
3. 历史窗格显示「重新启动」按钮（调用已存在的 `RestartAsync`），以及「全部重启此工作区」。
4. 设置项 `RestoreOnHostRestart`：`ask`（默认，横幅提示"检测到 N 个可恢复会话"）/ `auto` / `never`。
5. 对已知 AI CLI 提供恢复命令模板：`claude --continue`、`codex resume --last` 等，写在 ToolProfile 的 `ResumeArguments` 中（参考 DPlex / herdr / ccmanager 的做法，见竞品文档 §2.6）。
6. 修正 README 与 UI 文案，使三者一致。

**验收**：`verify-ui.ps1` 新增场景：创建 3 窗格分屏 → 杀 Host → 重启 UI → 布局、标题、cwd 完整显示为历史窗格 → 点「全部重启」后 3 个进程运行于原 cwd。

### 1.2 进程退出即关闭窗格（P1）

**现象**：`GetTerminalAsync` 订阅 `ProcessExited` 后立即走 `RefreshAsync → CloseExitedPane`（`MainWindow.axaml.cs:207-216`），只留一条"已退出，退出码 N"的通知。

**影响**：`claude` 鉴权失败、`npm run dev` 崩溃、脚本报错时，**用户看不到报错内容**，窗格就没了。WT、WezTerm 与 Terry 都把"退出后的行为"做成可配置项。

**整改**：增加 `AppSettings.CloseOnExit = "graceful" | "always" | "never"`（与 WT 的 `closeOnExit` 同义）。默认 `graceful`：退出码为 0 时关闭，非 0 时保留窗格，在底部显示 `[进程已退出，退出码 1] 按 Enter 重启 · Esc 关闭`。

### 1.3 默认 Shell 强制不加载用户配置（P1）

**现象**：`MainWindow.axaml.cs:340` 硬编码 `pwsh -NoLogo -NoProfile`、`bash --noprofile`。数据层默认的 ToolProfile（`-NoLogo`）在新建默认 Shell 时完全没有用到。

**影响**：用户的 oh-my-posh/starship 提示符、conda/nvm、别名、`PATH` 补丁全部失效，体验与 Windows Terminal 明显不一致；部分 AI CLI 依赖 profile 中设置的环境。

**整改**：新建默认 Shell 改走 `EnvironmentResolver.ResolveLaunch(settings, tool, project)`，参数取自 ToolProfile（默认 `-NoLogo`，不带 `-NoProfile`）；只在 UI 验收模式中显式传 `-NoProfile`。

### 1.4 首次启动默认项目名硬编码（P1）

`MainWindow.axaml.cs:66`：`Name = "groupcli-clone"`。普通用户首次打开会看到开发仓库的名字。
**整改**：`Path.GetFileName(cwd.TrimEnd(sep))`。如果 cwd 是安装目录或 `System32`，则改用用户主目录，或干脆不创建默认项目，直接显示"添加项目"欢迎页。

### 1.5 数据目录不统一（P1）

| 数据 | 实际位置 | 是否随 `TERMFOLD_DATA` |
|---|---|:---:|
| 配置 DB、桌面日志 | `%LOCALAPPDATA%\TermFold` | ✅ |
| Host 会话状态 | `%LOCALAPPDATA%\Workbench\sessions-*.json`（`SessionHost/Program.cs:26`） | ❌ |
| Host 日志 | `%LOCALAPPDATA%\Workbench\logs`（`Protocol/Messages.cs:96`） | ❌ |

**影响**：品牌迁移后仍在写旧目录；`TERMFOLD_DATA` 做不到完全隔离（多实例测试、便携版场景下两套 UI 会共享一份 Host 状态）。
**整改**：正常模式下 UI 也显式传入 `--state` / `--log`，路径取 `Program.DataDirectory/host/`；`Wire.DefaultLogPath` 改为 TermFold 目录；迁移逻辑一并搬运旧的 `sessions-*.json`。

### 1.6 安装器不处理运行中的 SessionHost（P0，发布阻塞）

**现象**：`scripts/installer.iss` 只有 `CloseApplications=yes`。`Workbench.SessionHost.exe` 被设计为 UI 退出后**继续运行**，会锁住 `{app}\host\*`。
- 升级：文件替换失败，或 Restart Manager 直接杀掉 Host，导致**所有用户会话被无提示结束**。
- 卸载：Host 进程残留，目录删不干净。
- 升级后：新 UI 可能连上旧 Host（`ProtocolVersion` 都是 1），行为不可预期。

**整改**
1. 在 Host 中加入 `shutdown` 管理动作（优雅保存状态后退出）；`ping` 返回 Host 的程序版本号。
2. Inno Setup 的 `[Code]` `PrepareToInstall` 检测 Host：提示"有 N 个运行中的终端，升级会结束它们"，用户确认后调用 `TermFold.exe --shutdown-host`。卸载时用 `[UninstallRun]` 做同样的处理。
3. UI 检测到 Host 版本与自身不一致时，横幅提示"后台为旧版本，空闲时重启后台"。
4. 与 §1.1 配合：升级前的会话在升级后以"历史会话"形式可一键恢复，这样升级就不再意味着丢工作。

---

## 2. P2：健壮性与性能

### 2.1 输出突发导致附着断开，窗格冻结
- Host 端：`Subscription` 有界队列 2048（`HostedSession.cs:194`），写不进时断开订阅者（`:185` "slow subscriber disconnected"）。
- 客户端：`PipePtyConnection.cs:72` 同样在队列满时抛出 "Terminal consumer is too slow"。
- UI 端：没有任何地方读取 `ConnectionError`，也没有重新附着，窗格停在最后一帧，用户无从察觉。

**整改**：在 `GetTerminalAsync` 中监听连接失败，并以"从 replay 偏移重新 attach"的方式自动恢复（协议里 `ReplayStart/End` 已具备）；Host 端改为按字节而不是按条数限流，并合并小帧。新增冒烟测试：`cat` 一个 50 MB 文件，或执行 `1..1e6 | % { $_ }`。

### 2.2 3 秒轮询 + 全量重建 UI
`_timer` 每 3 秒执行一次（`MainWindow.axaml.cs:37`）：新开一条管道调用 `list` → `RenderNavigation()` 清空并重建整个侧边栏（`:138`）→ 再计算一遍工作区 key。
**问题**：退出最多延迟 3 秒才反映；悬停/展开中的 ToolTip、ContextMenu 被打断；项目多时 CPU 空转（竞品文档 §9 实测空闲 CPU 0.5%，WT 为 0%）。
**整改**：Host 增加一条长连接 `subscribe-events` 推送 `created/exited/renamed`，UI 改为事件驱动，轮询退化成 30 秒一次的兜底；侧边栏改为数据绑定（见 §3.2），只做增量更新。

### 2.3 Host 磁盘写入
- `SessionHost/Program.cs:91`：每秒无条件 `SaveState()` 一次，全天每秒都在写文件，还会触发杀毒软件扫描。→ 改为脏标记加去抖（变更后 500 ms 再写）。
- `SessionHost/Program.cs:46`：日志超过 4 MB 直接 `WriteAllText("")` 清空，排障所需的历史一并丢失。→ 改为轮转保留一份 `.1`。

### 2.4 关闭运行中的会话无确认
Ctrl+Shift+W（`MainWindow.axaml.cs:513`）和工作区标签上的 × 会直接结束进程，Claude/Codex 正在执行任务时误触的代价很高。→ 会话正在运行且不是空闲 Shell 时弹确认；提供"不再提示"选项。该需求与 roadmap 中 preview.3 的"重开最近关闭会话"配套。

### 2.5 cwd 不跟随
`SessionInfo.WorkingDirectory` 永远是启动目录，用户 `cd` 到子仓库后，底栏的 Git 状态仍指向原目录。→ 解析 OSC 7（竞品文档 §6 #8），Host 记录最新的 cwd，"重启会话"时也使用它。

---

## 3. P3：工程与可维护性

### 3.1 死代码与未接线的能力
| 项 | 位置 | 处理 |
|---|---|---|
| `ProjectLaunchPlan`、`SessionMetadata` 的增删查 | `WorkbenchStore` | 只有验证程序在用。为它接上"工作区模板 / 启动计划"（roadmap 0.2.0），否则删除 |
| `ToolProfile.Color` | `Models.cs` | 用于窗格标题色点（竞品文档 §6 #2） |
| `AppSettings.ReplayEnabled/LogEnabled` | `Models.cs` | 仅被透传，Host 中没有生效。接线或删除 |
| `GitService.GetDiffAsync` | `GitService.cs` | 未使用，可留给 Diff 预览 |
| `CommunityToolkit.Mvvm` 包 | `Workbench.Desktop.csproj` | 没有任何引用。随 §3.2 启用，否则移除 |
| `NewToolSessionAsync` 中的 `first` 变量 | `MainWindow.axaml.cs:374-376` | 无意义的分支，删除 |
| `UpdateService.Repository = "Barryyue/groupworkbanch"` | `UpdateService.cs:57` | 拼写疑似 `groupworkbench`，并且是旧品牌名。确认实际仓库名后改为常量配置，避免更新通道 404 后被静默吞掉 |

### 3.2 UI 层结构
`MainWindow` 拆成 6 个 partial 文件，共约 1,400 行，全部采用 code-behind 并命令式构建控件，状态散落在十几个字段与 `SavedLayout` 中。UI 逻辑只能靠真机 UI 验收脚本测试。
**整改（渐进式，不推倒重来）**：
1. 先抽出 `WorkspaceController`（纯 C#，不依赖 Avalonia），把"创建/分屏/关闭/切换/恢复"的状态迁移移进去，用单元测试覆盖。`PaneLayout`、`WorkspaceLayout` 已经是这种风格，照着扩展即可。
2. 侧边栏与标签栏改为 `ObservableCollection` + DataTemplate（引入已经引用的 CommunityToolkit.Mvvm）。
3. 统一错误呈现：`Guard` 目前只显示 `ex.Message`，改为"可读消息 + 查看日志"链接。

### 3.3 测试体系
- 目前没有 xUnit/NUnit，`Workbench.Data.Verification` 与 `Workbench.Smoke` 都是自写的 runner，失败时定位困难，也无法单独运行某一项。→ 引入 xUnit，现有 runner 的断言可以逐条迁移。
- 24 项 UI 验收依赖真实桌面，**没有进入 CI**。→ 用 `Avalonia.Headless.XUnit` 迁移不依赖 PTY 渲染的场景（布局、标签、筛选、主题），在 CI 两个平台上运行；真机脚本保留给发布前验收。
- `release.yml` 在打包前没有跑 UI 验收，可以加 `windows-latest` 的真机 job（runner 有桌面会话）。

### 3.4 仓库卫生（建议立即处理）
- `third_party/`（AtomUI 385 MB + 两个参考仓库）**未跟踪且未加入 `.gitignore`**，一次 `git add .` 就会把近 400 MB 推上去。→ 加入 `.gitignore`，或改为 submodule / 只保留 LICENSE。
- `.idea/` 已被提交 → 移出版本库并加入忽略。
- 主分支上有 24 个修改文件 + 一批新文件未提交，最近两次提交信息为 `123`、`更新`。→ 按主题拆分提交（品牌迁移 / 工作区 / 更新链 / 打包与 CI / 文档），之后通过 PR 合入，让 `ci.yml` 真正把关。
- `GroupWorkbench.slnx` 已删除、`TermFold.slnx` 未跟踪：两者需要在同一次提交中完成，否则 CI 找不到解决方案文件。

---

## 4. 执行顺序建议

```text
第 0 步（半天）   §3.4 仓库卫生 → 拆分提交 → 打开 PR 让 CI 跑通
preview.2        §1.1 会话恢复  §1.2 CloseOnExit  §1.3 Profile  §1.4 默认项目
                 §1.5 数据目录  §1.6 安装器与 Host 生命周期  §2.4 关闭确认
                 + 竞品文档 §6 第一优先级：OSC 自动标题、标题色点
preview.3        §2.1 自动重连  §2.2 事件推送  §2.3 写盘  §2.5 OSC 7
                 + 注意力提示（等待输入/完成）、重开最近关闭
0.1.0            §3.3 Headless UI 测试进 CI；冻结数据/协议格式（协议 v2 一次到位）
0.2.0+           §3.2 UI 层重构随功能逐步推进；工作区模板接上 LaunchPlan
```

> 协议层的改动（Origin 字段、shutdown、版本号、事件订阅、按字节限流）建议**合并为一次 `ProtocolVersion = 2`**，避免 preview 阶段反复打破兼容。

## 5. 更新日志

| 日期 | 变更 |
|---|---|
| 2026-12-10 | 初版：基于完整代码走查，整理出 16 项问题与整改方案 |
