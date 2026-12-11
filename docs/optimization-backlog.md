# TermFold 优化执行清单

> **这份文档是什么**：TermFold 的**唯一下一步执行清单**。每条都有 ID、证据（代码位置）、验收口径、成本估算和状态列，可以直接开工、可以逐周回看。
> **它不是什么**：不是分析报告。分析过程与竞品核验见 [competitive-deep-dive.md](competitive-deep-dive.md)；历史问题清单见 [remediation-plan.md](remediation-plan.md)；版本节奏见 [roadmap.md](roadmap.md)。
> **建立日期**：2026-12-10　**维护人**：TermFold 本体开发
> **状态口径**：`待开始` / `进行中` / `待验收` / `已完成` / `暂缓`（暂缓必须写明原因与复审条件）

---

## 0. 产品原则（决定取舍，先读这 5 条）

| # | 原则 | 具体含义 | 反面案例 |
|---|---|---|---|
| 1 | **单点穿透** | 宁可把一件事做到竞品做不到，也不做三件只到及格线的事。我们的穿透点是「窗格标题 = agent 状态中枢」——它要求原生窗口 + 每格标题 + 事件驱动三者同时成立 | 去补 worktree 完成向导、11 类会话历史解析、用量看板，那是 CLI-Manager 用 2,526 commits 堆起来的阵地 |
| 2 | **不留死字段、不留假承诺** | 任何 UI 上能填、能勾的配置，必须有代码消费它；没有就删掉，不要写"预留" | `ToolProfile.ResumeArguments` 能填但重启不生效（TF-P0-3） |
| 3 | **状态宁缺勿错** | 无法确定就显示 `unknown`，绝不猜 `blocked`。误报的代价是用户不再相信这个指示器 | herdr 也只敢在严格匹配底部缓冲快照时才标 blocked |
| 4 | **原生优先，能力下沉** | 不引入 WebView / 浏览器内核；新能力先落到 Host 协议层，UI 只做消费 | 把 OSC 解析放在 Avalonia 控件里 → 换控件就全废 |
| 5 | **协议一次到位** | `ProtocolVersion` 从 1 跳到 2 时把事件订阅、状态字段、resume 模式、wait 全带上，preview 阶段不再反复破兼容 | 每次改协议都发一个 preview |

**一句话定位（对外统一口径）**：

> **TermFold：Windows 原生的多 agent 终端工作台。**
> 每个窗格就是一个 agent 会话——自动标题、状态一目了然、关掉窗口任务还在跑、重启后按各自的 resume 命令接回来。键位与 Windows Terminal 一致，装完就能用，不背一个浏览器。

**禁用词**：`轻量`。本机实测 412 MB / 1814 ms，是 Windows Terminal 的 2.0× / 1.6×，这个词目前不成立（见 [competitive-deep-dive.md §8.3](competitive-deep-dive.md)）。内存是一条技术债（TF-P1-6），不是一个卖点。

---

## 1. 总览看板

> 依赖列里的 ID 表示「必须先完成」。成本以「一个熟悉本仓库的开发者」计。

### P0 —— 先做，2 周内可交付（目标版本 `0.1.0-preview.3`）

| ID | 主题 | 依赖 | 成本 | 状态 |
|---|---|---|---:|:---:|
| **TF-P0-1** | 协议 v2：事件推送 + 状态字段 | — | 2–3 天 | 待开始 |
| **TF-P0-2** | 窗格标题变状态中枢（OSC 0/2 + 133 + 三态 + 注意力） | P0-1 | 3–4 天 | 待开始 |
| **TF-P0-3** | 接通 `ResumeArguments`（把死字段变成功能） | P0-1 | 0.5–1 天 | 待开始 |
| **TF-P0-4** | 中文输入法专项验证与修复（**战略级风险**） | — | 2–5 天 | 待开始 |

### P1 —— 4–6 周（目标版本 `0.1.0-preview.4`）

| ID | 主题 | 依赖 | 成本 | 状态 |
|---|---|---|---:|:---:|
| **TF-P1-1** | CLI 控制面 `termfold`（list / new / send / wait / events） | P0-1 | 2–3 天 | 待开始 |
| **TF-P1-2** | 会话身份注入 + hook 安装器 | P0-1 | 2 天 | 待开始 |
| **TF-P1-3** | 注意力收件箱（侧栏「需要你 · N」） | P0-2 | 1–2 天 | 待开始 |
| **TF-P1-4** | 重开最近关闭 + 历史会话 resume | P0-3 | 2 天 | 待开始 |
| **TF-P1-5** | 命令模板（三级作用域 + 变量替换） | — | 1–2 天 | 待开始 |
| **TF-P1-6** | 内存治理：从 412 MB 收敛到 ≤280 MB | — | 2–4 天 | 待开始 |
| **TF-P1-7** | 路径健康检查 + 资源管理器右键集成 | — | 1 天 | 待开始 |

### P2 —— 季度内（目标版本 `0.2.0` / `0.3.0`）

| ID | 主题 | 依赖 | 成本 | 状态 |
|---|---|---|---:|:---:|
| **TF-P2-1** | 平铺预设（grid / tall / fat / stack） | — | 2–3 天 | 待开始 |
| **TF-P2-2** | 命名布局模板 + 会话快照 | P2-1 | 3 天 | 待开始 |
| **TF-P2-3** | 广播输入 | — | 1 天 | 待开始 |
| **TF-P2-4** | 标题栏内嵌工作区标签条（零额外高度） | — | 2 天 | 待开始 |
| **TF-P2-5** | 快捷键自定义 | — | 2–3 天 | 待开始 |
| **TF-P2-6** | WT 快捷键 1:1 补齐 | P2-5 | 1 天 | 待开始 |

### 明确不做（见 §5，写了理由，避免反复讨论）

worktree 隔离与完成向导 · 多来源会话历史解析 · Diff 回看 · 用量看板 · 内嵌编辑器 · 内嵌浏览器 · SSH / 远程 / 手机 / Web 端 · 多来源屏幕状态推断。

---

## 2. P0 详述

### TF-P0-1 协议 v2：事件推送 + 状态字段

**问题**：UI 每 3 秒 `list` 一次并整块重建侧栏。终端退出最多延迟 3 秒才反映；ToolTip 和右键菜单被重建打断；空闲 CPU 0.5%（Windows Terminal 为 0%）；**状态点因为重绘会闪，等于没法做**。

**证据**：
- 定时器 3 秒：[MainWindow.axaml.cs:35](../src/Workbench.Desktop/MainWindow.axaml.cs#L35)
- 全量拉取：[:108](../src/Workbench.Desktop/MainWindow.axaml.cs#L108)
- 清空重建侧栏：[:146-271](../src/Workbench.Desktop/MainWindow.axaml.cs#L146-L271)
- `SessionInfo` 现有字段没有任何状态：[Messages.cs:22-39](../src/Workbench.Protocol/Messages.cs#L22-L39)

**竞品参照**：terry `/api/events`（SSE，`snapshot` / `agent_state` / `terminal_added` / `terminal_removed`）；herdr `events.subscribe` / `events.wait`；hive 自研 wire protocol（frame + JSON 控制消息）。

**方案**：
1. `Wire.ProtocolVersion` 1 → **2**（[Messages.cs:72](../src/Workbench.Protocol/Messages.cs#L72)），一次到位。
2. `SessionInfo` 增加 5 个字段：`Title`（OSC 0/2 得来）、`TitleSource`（`osc|manual`）、`AgentState`（`unknown|idle|working|blocked`）、`AttentionAt`（最后一次需要人介入的时间）、`StateSource`（`osc|hook|timeout`）。
3. Host 新增 `subscribe-events` 动作：`Server` 维护订阅者集合；`MarkDirty()` 处改为**广播差分**（只推变更的 session 与其字段），首次推一次全量快照。沿用现有 `ServeAttachedAsync` 的写锁模式（[Program.cs:122-206](../src/Workbench.SessionHost/Program.cs#L122-L206)）。
4. UI：`_timer` 从 3s 降级为 **30s 兜底**；新增 `ApplySessionDelta`；`RenderNavigation` 改为按 key 做增删改（**先做"事件驱动 + 全量重渲染"1 天版本，再做增量**，分两步降低风险）。
5. v1 客户端连 v2 Host：`ping` 返回 `ProtocolVersion=2`，客户端版本不匹配时给出**明确文案**而不是解析异常。

**改动文件**：`Workbench.Protocol/Messages.cs`、`ProtocolJsonContext.cs`、`Workbench.SessionHost/Program.cs`、`HostedSession.cs`、`Workbench.Sessions/SessionClient.cs`、`Desktop/MainWindow.axaml.cs`、`tests/Workbench.Smoke/Program.cs`

**验收**：
- [ ] 终端退出 ≤200 ms 反映到侧栏与状态点
- [ ] 空闲 CPU ≤0.1%（同一台机器、同一测量脚本，见 [competitive-analysis.md §9.6](competitive-analysis.md)）
- [ ] 20 个终端、切换 50 次：ToolTip 不打断、右键菜单不消失、无可见闪烁
- [ ] 订阅者断开重连后不丢状态（沿用 `ReplayStart/End` 语义，不引入第二套游标）
- [ ] 旧版客户端连新版 Host 报可读错误

**风险**：`RenderNavigation` 是 130 行的命令式重建，改增量时容易漏掉「折叠状态」「筛选命中」「workspace 归属」三条分支。**对策**：先加一条冒烟测试固定现有渲染结果（项目×工作区×终端的可见性矩阵），再改。

---

### TF-P0-2 窗格标题变状态中枢

**问题**：标题是纯手工字符串，不携带任何状态；而我们对外的主张就是"每格标题"。竞品 20 个里 15 个已经有 agent 三态。

**证据**：
- 标题文本取自 `session.Name`：[MainWindow.Panes.cs:119](../src/Workbench.Desktop/MainWindow.Panes.cs#L119)
- 色点是**工具配色**而非状态色：[:133-134](../src/Workbench.Desktop/MainWindow.Panes.cs#L133-L134)（`ToolProfile.Color`）
- 侧栏只有两字符状态（`●` / `○`）：[MainWindow.axaml.cs:242](../src/Workbench.Desktop/MainWindow.axaml.cs#L242)

**关键技术事实（必须先知道）**：`Iciclecreek.Avalonia.Terminal 4.2.1` 的 **`TerminalControl` 没有 `TitleChanged` 事件**，只有 `TerminalView` 有。我们用的是 `TerminalControl`，所以 **OSC 0/2 标题必须在 Host 侧解析**。可复用的现成实现：[OscDirectoryTracker.cs](../src/Workbench.SessionHost/OscDirectoryTracker.cs)（状态机 + 4096 上限 + 分段边界处理），喂入点在 [HostedSession.cs:144](../src/Workbench.SessionHost/HostedSession.cs#L144)。

**方案**：
1. 把 `OscDirectoryTracker` 泛化/并列出一个 `OscStatusTracker`，在同一处 Feed 调用，解析：
   - `OSC 0` / `OSC 2` → 标题
   - `OSC 133;A|B|C|D[;<exit>]`、`OSC 633;A|B|C|D;exit` → 命令边界与退出码 → 推导 `working` / `idle`
   - `OSC 9` / `OSC 99` / `OSC 1337` → `AttentionAt`
2. 状态推导规则（宁缺勿错）：
   - 收到 `133;A`（提示符就绪）→ `idle`
   - 收到 `133;B`/`C`（命令开始执行）→ `working`
   - 收到 `133;D;<code>` → `idle`，`code≠0` 则记一次失败（供红点/通知）
   - 一条 OSC 都没见过 → `unknown`（**不要默认 idle**）
3. UI：标题栏三段 `[状态色点][标题][git 分支]`；色点四态（灰 unknown / 蓝 working / 琥珀 blocked / 红 failed）。工具配色移到左侧 2px 竖条（保留可辨识度，不占语义位）。
4. 标题覆盖规则（必须写进 tooltip）：`TitleSource=manual` 时**永不覆盖**；`osc` 时随 OSC 更新；用户点「恢复自动标题」即清除 manual 标记。手工重命名入口已有（[Panes.cs:123-131](../src/Workbench.Desktop/MainWindow.Panes.cs#L123-L131)）。
5. 通知：`AttentionAt` 更新且窗口不在前台 → 托盘气泡 + 标题闪烁；提供全局开关（设置页）。

**改动文件**：新增 `Workbench.SessionHost/OscStatusTracker.cs`；`HostedSession.cs`、`Program.cs`、`Messages.cs`、`Workbench.Sessions/PipePtyConnection.cs`（订阅字段）、`Desktop/MainWindow.Panes.cs`、`MainWindow.axaml.cs`、`MainWindow.Settings.cs`、`Dialogs.cs`

**验收**：
- [ ] `pwsh` 里跑 `claude`（或任一设 OSC 标题的 CLI），标题自动变化，无需手改
- [ ] 一条运行 3 秒以上后失败的命令 → 红点 + 托盘通知；成功的长命令不打扰
- [ ] 旧 `cmd.exe`（不发 OSC）→ 显示 `unknown`，**不误报 blocked/idle**
- [ ] 手工标题后，OSC 再变也不覆盖；「恢复自动标题」后恢复跟随
- [ ] Host 重启后，历史窗格标题保留（`SessionInfo.Title` 落进状态文件）

**风险**：OSC 133 需要 shell 侧集成脚本才能发。**只承诺 pwsh 7+ / bash / zsh 三档**，并提供一键注入片段的说明；其余 shell 明确显示 unknown。不要为了覆盖率去做屏幕推断（违反原则 3）。

---

### TF-P0-3 接通 `ResumeArguments`

**问题**：字段存在、持久化、校验、UI 可填，**但没有任何代码消费**。重启永远用原始参数。这是当前唯一一处「说到做不到」。

**证据**：
- 字段：[Models.cs:23](../src/Workbench.Data/Models.cs#L23)
- 校验：[WorkbenchStore.cs:269](../src/Workbench.Data/WorkbenchStore.cs#L269)
- UI（含"预留模板……重启仍使用原启动参数"）：[MainWindow.Settings.cs:116](../src/Workbench.Desktop/MainWindow.Settings.cs#L116)
- 重启走原始 Launch：[SessionHost/Program.cs:262](../src/Workbench.SessionHost/Program.cs#L262)

**方案**：
1. `LaunchSpec` 增加 `IReadOnlyList<string> ResumeArguments`，随 `create` 一起下发并落状态文件。
2. Host `restart` 增加 `mode`：`original`（默认）| `resume`。`resume` 时用 `ResumeArguments` 替换 `Arguments`，**executable / cwd / env 一律不变**。
3. UI 双动作：窗格底部退出提示（[Panes.cs:149](../src/Workbench.Desktop/MainWindow.Panes.cs#L149)）改为 `Enter 重跑原命令` / `Ctrl+Enter 续接会话`；命令面板加「续接当前会话」。
4. `RestoreOnHostRestart=auto` 时：**只对配了 resume 的会话**用 resume，其余仍跑原命令。
5. 删除设置页那行"预留模板"文案，改为说明真实行为。

**验收**：
- [ ] 给 `claude` 预设配 `["--continue"]` → 关窗 → 重启 Host → 该窗格以 `claude --continue` 恢复
- [ ] 同一工作区里未配 resume 的窗格仍跑原命令，互不影响
- [ ] `mode=resume` 但 `ResumeArguments` 为空时，回退到 `original` 并在 UI 上说明（不静默）
- [ ] 状态文件里能读到 resume 参数（`session-host.log` 不含参数值，保持现有"不记录输入/环境"的约束）

---

### TF-P0-4 中文输入法专项验证与修复

**问题**：中文优先产品，但终端控件是第三方、输入框来自 AtomUI，**候选框定位/上屏/重绘漂移全部未验证**。这是唯一一条"如果不成立，产品不能卖给中文用户"的风险项。

**竞品参照**：CLI-Manager 把这件事做成卖点——"中文输入法完美支持：候选框锚点冻结 / 流式重绘免疫"，并额外处理了 macOS TUI 鼠标上报下的 Option 拖选。**没有任何其他竞品提到 IME，这是我们可以反超的位置。**

**做法**：
1. 建验证矩阵（5 场景 × 4 维度）：
   - 场景：`pwsh` / `bash`(WSL) / `vim` 插入模式 / `claude` 提示框 / 我们的重命名与命令面板输入框
   - 维度：候选框是否锚在光标处、连续上屏是否乱序、宽字符换行是否破格、`Ctrl+Space` 是否被终端吞掉
2. 若候选框漂移：优先在 `TerminalControl` 外包固定锚点（`Popup` + `CaretBounds`），其次评估切到 `TerminalView`。
3. 把矩阵写进 [scripts/verify-ui.ps1](../scripts/verify-ui.ps1) 成为回归项（至少覆盖"连续上屏"与"候选框位置"两项可自动判定的部分）。

**验收**：
- [ ] 上述 5 场景各输入中文 10 次，无错字、无乱序
- [ ] 候选框始终锚定在终端光标处（含滚动后）
- [ ] 全角标点与 emoji 不破格
- [ ] `Ctrl+Space` 在终端内仍能被 shell/编辑器收到（不被我们的快捷键层截走）

**风险**：如果是控件层缺陷，成本可能从 2 天涨到 5+ 天，并可能需要自己写 IME 桥接。**若确认是控件缺陷，本项优先级升到 P0-1 之前**，因为其它功能做得再好也没用。

---

## 3. P1 详述

| ID | 问题与证据 | 方案要点 | 验收口径 |
|---|---|---|---|
| **TF-P1-1** CLI 控制面 | 协议已有 6 个动词（[Program.cs:208-275](../src/Workbench.SessionHost/Program.cs#L208-L275)），但没有对外入口，agent 和脚本都无法驱动工作台 | 新增 `termfold` 子命令：`list --json` / `new --cwd X --tool claude` / `send <id> "text"` / `wait <id> --state blocked --timeout 10m` / `events --json` / `stop` / `restart --resume`。全部复用现有命名管道，**不加新服务、不开端口** | 命令与 GUI 状态一致；`wait` 在目标已 blocked 时立即返回；超时返回非零退出码与原因；`--json` 输出稳定可脚本化 |
| **TF-P1-2** 会话身份 + hook | `EnvironmentResolver` 不注入任何变量（[EnvironmentResolver.cs](../src/Workbench.Data/EnvironmentResolver.cs)），agent 无法自证身份 → 状态只能靠 OSC | 子进程环境注入 `TERMFOLD_SESSION_ID` / `TERMFOLD_PIPE` / `TERMFOLD_TOKEN`；提供 `termfold integration install --agent claude`，**只增删自己的 hook 段落**，支持 `--preview` 与 `--uninstall` | 装 hook 后可读到 `StateSource=hook`；卸载后不留残余条目；安装前能预览将被修改的文件与指纹 |
| **TF-P1-3** 注意力收件箱 | 无 | 侧栏顶部固定「需要你 · N」分组，聚合所有项目里 blocked 的会话；点击跳转并清除；可关闭；`AttentionAt` 超 30 分钟未处理标为"陈旧" | 5 个会话同时 blocked 时一眼看全；跳转后该条消失；重启后未处理的仍在 |
| **TF-P1-4** 重开最近关闭 / 历史 resume | `SessionMetadata` 只被验证程序使用（[Models.cs:94-106](../src/Workbench.Data/Models.cs#L94-L106)） | `Ctrl+Shift+Z` 重开最近关闭（区分"重跑原命令/续接会话"）；历史列表按项目分组，显示退出码、时长、最后 cwd | 关闭 5 个后连续重开顺序正确；历史项点击即以正确 cwd 与 resume 参数启动 |
| **TF-P1-5** 命令模板 | 只有静态 argv 的工具预设 | 三级作用域（全局/项目/会话）+ 变量 `${projectPath}` `${projectName}` `${sessionTitle}`；命令面板可搜索；**回车才执行，不自动跑** | 同一模板在不同项目替换出正确路径；含空格的路径不需要用户自己加引号 |
| **TF-P1-6** 内存治理 | 412 MB vs WT 213 MB（[competitive-analysis.md §9.3](competitive-analysis.md)） | ① 非当前工作区的终端控件延迟释放（现有 `ReleaseTerminal` 已按可见性释放，改为延迟 + LRU）；② `DOTNET_GCConserveMemory=5`；③ 软件渲染回退开关（低端机/远程桌面）；④ AtomUI 只引用实际用到的控件 | 合计 WorkingSet ≤280 MB；冷启动 ≤1400 ms；切换工作区不出现白屏或回放重放卡顿 |
| **TF-P1-7** 健康检查 + 集成 | 目录失效只在启动会话时报错 | 侧栏对失效目录显示警告 + 「重新定位」；安装器写入文件夹右键「在此处打开 TermFold」，冷启动/复用已有窗口两种路径都要 | 删除被引用目录后 5 秒内出现警告；右键菜单在 Win10/11 均生效；卸载后注册表清理干净 |

---

## 4. P2 详述（摘要）

| ID | 说明 | 关键点 |
|---|---|---|
| **TF-P2-1** 平铺预设 | 赛道里只有 terry 完整实现（8 种），不是入场券，但让 BSP 树更好用 | 由 N 个叶节点生成 BSP 树：`grid(4) = vertical(h(a,b), h(c,d))`；预设只重排**当前工作区**；保留每个窗格的 session 绑定 |
| **TF-P2-2** 命名布局模板 / 快照 | terry `session save/load` 是赛道唯一完整实现 | 复用 `ProjectLaunchPlan` + `SavedLayout`；模板**不含凭据**（环境变量值导出前提示）；区分"自动持久化"与"用户保存的模板" |
| **TF-P2-3** 广播输入 | terry 唯一实现（`ctrl-alt-b`） | 默认关闭；开启时标题栏显示明显标识；只对当前工作区内窗格生效；Esc 退出广播 |
| **TF-P2-4** 标题栏内嵌标签条 | 我们为省高度取消了第二排标签栏，但 WT 迁移用户的心智模型是标签栏 | 在 56px 标题栏中段（现 `ProjectTitle / WorkspaceTitleButton`，[MainWindow.axaml:9-14](../src/Workbench.Desktop/MainWindow.axaml#L9-L14)）放可横向滚动的紧凑标签条，**零额外高度** |
| **TF-P2-5** 快捷键自定义 | 键位写死在 [MainWindow.axaml.cs:619-639](../src/Workbench.Desktop/MainWindow.axaml.cs#L619-L639) | 抽出 `KeyBindingTable`；冲突检测；恢复默认；导入/导出键位 |
| **TF-P2-6** WT 键位补齐 | 缺 `Ctrl+Shift+D`（复制标签）、`Alt+Shift+D`（复制窗格）、`Ctrl+Alt+1..9`（跳第 N 个工作区）、`Ctrl+Shift+1..9`（移动标签） | 依赖 TF-P2-5（先有键位表才谈 1:1）；补齐后对外可以说"1:1"，否则只能说"对齐" |

---

## 5. 明确不做（写下来，避免反复讨论）

| 不做 | 理由 | 复审条件 |
|---|---|---|
| Git worktree 隔离 + 完成向导 | 10/20 有，但它是"编排台"的数据模型（一任务 = 一 worktree + 分支 + PR）。CLI-Manager 用 2,526 commits 才成型，正面撞必输 | 只有当用户明确要求"一个 prompt 扇出到 N 个隔离实验"且现有工作区模型无法表达时 |
| 多来源会话历史解析（11 类）/ Diff 回看 / 用量看板 | CLI-Manager 的护城河。我们只做**本产品自己的**会话历史 + resume | 如果 TermFold 自己的历史列表被用户认为不够用 |
| 内嵌编辑器 / 内嵌浏览器 | 与"终端工作台"定位冲突，且要写渲染器 | 不做 |
| SSH / 远程 / 手机 / Web 端 | 需要服务端与多端工程，20 个项目里做得好的都是专项产品 | 若未来定位转向"编排台" |
| 多来源屏幕状态推断（屏读兜底） | 误报代价高，违反原则 3。我们优先 hook + OSC | 只在 hook 与 OSC 都不可用、且用户显式开启"实验性推断"时 |
| 讲"轻量" | 实测数据不支持（2.0× WT） | TF-P1-6 达标且实测优于 Tauri/Electron 对照组 |

---

## 6. 迭代节奏与完成定义

### 6.1 每周节奏

| 时间 | 动作 |
|---|---|
| 周一 | 回看本文件：更新状态列，挑出本周 1–2 条，写清"本周验收哪几行" |
| 周三 | 中途检查：如果一条 P0 超过估算 2 倍，就地拆分或移出本周，**不硬扛** |
| 周五 | ① 跑 `tests/Workbench.Smoke` + `scripts/verify-ui.ps1`；② 更新状态列；③ 有事实变化就同步 [competitive-deep-dive.md](competitive-deep-dive.md) |

### 6.2 完成定义（DoD，缺一不算完成）

1. **代码**：功能可用，且没有新增"UI 能填但没人消费"的字段（原则 2）。
2. **验证**：冒烟测试或 UI 验收脚本里有对应用例；验收清单逐条勾掉。
3. **文档**：本文件的验收清单打勾 + 状态改 `已完成`；涉及定位/对外口径的同步改 [README.md](../README.md)。
4. **无回归**：`dotnet run --project tests/Workbench.Smoke/Workbench.Smoke.csproj` 通过；协议改动同步 `ProtocolVersion`。

### 6.3 版本映射

| 版本 | 包含 |
|---|---|
| `0.1.0-preview.2` | 源码已整改，**待发布**（先发它，把 TF-P0-3 的假承诺止血） |
| `0.1.0-preview.3` | TF-P0-1 ~ P0-4 |
| `0.1.0-preview.4` | TF-P1-1 ~ P1-7 |
| `0.2.0` | TF-P2-1、P2-2 |
| `0.3.0` | TF-P2-3 ~ P2-6 |

---

## 7. 与其它文档的关系

```
competitive-analysis.md        竞品总表（持续维护，新竞品加一行）
        │
competitive-deep-dive.md       本次深度核验 + 差距归因 + 定位修正
        │  §7 的优化项已全部转成 ID
        ▼
optimization-backlog.md        ★ 本文：唯一执行清单（状态、验收、成本）
        │
roadmap.md                     版本节奏（引用本文的 ID）
remediation-plan.md            历史问题清单（P0–P3，部分已并入本文）
```

**冲突处理**：执行口径以**本文**为准；竞品事实以 **deep-dive** 为准；版本节奏以 **roadmap** 为准。

---

## 8. 变更日志

| 日期 | 变更 |
|---|---|
| 2026-12-10 | 建立。从 [competitive-deep-dive.md §7](competitive-deep-dive.md) 迁入 17 项（P0×4、P1×7、P2×6），补齐产品原则、DoD、迭代节奏与版本映射 |
