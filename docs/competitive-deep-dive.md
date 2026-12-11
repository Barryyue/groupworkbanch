# TermFold 深度竞品对比与优化清单

> **核验日期**：2026-12-10（GitHub 页面 / raw README / releases 实测，非二手资料）
> **本体基线**：源码 `0.1.0-preview.2`，`src/` 5 个项目约 5,200 行 C#
> **与旧文档关系**：[competitive-analysis.md](competitive-analysis.md) 是持续维护的总表；本文是**一次独立重做的深度核验**，修正了旧文的若干事实错误，并把"可借鉴清单"落成带代码位置与验收标准的优化项。
> **判断口径**：只写抓取到页面证据的事实；抓取失败的标"未能核验"，不推断补全。

---

## 0. 结论摘要（先看这 5 条）

1. **我们最核心的产品主张已经落后于市场**。旧定位是"给 Windows Terminal 的分屏加上每窗格标题"。但 2026 年的赛道上，**"每个窗格 = 一个 agent 会话，标题位置显示状态"已经是共识**：20 个已核验项目里 15 个有 agent 三态（working / blocked / idle）或注意力队列。我们的窗格标题目前是**纯手工字符串**（[MainWindow.Panes.cs:119](../src/Workbench.Desktop/MainWindow.Panes.cs#L119)），不携带任何状态——等于把最有价值的一块 UI 位置空着。

2. **"双进程隔离宿主"不再是护城河，但仍是我们最值钱的资产**。shelldeck 用 `sd-ui` / `sd-pty` 做了同一件事并写进 README。真正稀缺的是：这套宿主**已经跑通**（协议、replay 偏移去重、断线重连、状态原子写、跨进程恢复）。terry / herdr / hive 都是从零建这套地基才拿到 CLI/IPC 能力。**我们必须把这套地基换成产品功能（事件推送 + CLI 控制面 + agent 状态），否则它只是一个没人能用的内部实现。**

3. **"恢复"这件事我们只做了一半，而半成品比没做更伤口碑**。`ToolProfile.ResumeArguments` 字段存在、持久化、校验、UI 可填，**但没有任何代码消费它**——[SessionHost/Program.cs:262](../src/Workbench.SessionHost/Program.cs#L262) 重启时用的是 `old.Info.Launch`（原始参数）。设置界面的说明文字自己写着"预留模板……重启仍使用原启动参数"（[MainWindow.Settings.cs:116](../src/Workbench.Desktop/MainWindow.Settings.cs#L116)）。竞品里 5 家会自动重放各 agent 的原生 resume 命令（`claude --continue` 这一类）。这是当前**投入产出比最高的一项修复**。

4. **"原生 / 轻量"这个卖点被自己的实测数字否掉了**。本机实测合计 WorkingSet 412 MB vs Windows Terminal 213 MB（2.0×），冷启动 1814 ms vs 1157 ms（1.6×）。而竞品阵营是：Tauri 35–48 MB 安装包、Rust 原生 90–100 MB、Electron 116–151 MB。**继续讲"轻量"会输给 Tauri 和 Rust 竞品；应该改讲"原生键盘体验 + Windows 一等公民 + 无运行时依赖"，并把内存当成 P1 技术债去还。**

5. **未来 12 个月真正决定生死的不是功能数量，而是"可编程性"**。20 个项目里 11 个有 CLI / socket / JSON 控制面（herdr、cmux、terry、shelldeck、gridbash、ntm、amux、Paseo……）。我们的命名管道协议**已经具备 list / create / attach / input / rename / restart**，缺的只是"事件订阅 + wait 原语 + 一个终端里的 CLI"。这是全世界成本最低的一个高价值功能。

---

## 1. 核验方法与对旧文档的更正

### 1.1 方法

| 数据项 | 来源 | 说明 |
|---|---|---|
| star / license / 语言 | `github.com/OWNER/REPO` 页面 `stargazerCount`，或 REST 只读镜像 | 页面徽标四舍五入（55k），精确值来自接口 |
| README 原文 | `raw.githubusercontent.com/OWNER/REPO/{main,master}/README.md` | 直接抓 `github.com` 主页会被导航壳截断，必须走 raw |
| release 版本 / 日期 | `/releases` 接口 | 版本号与日期以 releases 为准，README 常滞后 |
| commit 数 | `git clone --bare --filter=blob:none` + `git rev-list --count HEAD` | 等价页面 "N Commits" |

**本次核验失败 / 存疑项**（不粉饰）：
- GitHub 官方 REST API 本次整站 403 限流，star/license 部分改用只读镜像与页面徽标交叉验证。
- terry 的最新 release 命名是 CI build 号（`build-47530225452`，页面名 "Release 20261206"），没有语义版本。
- Connexio 页面星数 486 与第三方同步值（26）差两个数量级，星数可采信度低，**不作为趋势证据**。
- 竞品的 macOS/Linux 实机行为未验证；DPlex 是否在文档外支持 SSH 未找到证据。

### 1.2 对 [competitive-analysis.md](competitive-analysis.md) 的 6 处事实更正

| # | 旧文说法 | 核验结论 |
|---|---|---|
| 1 | Wave Terminal「已停更，2026-05-10 后零提交」 | **不成立**。最新提交 2026-12-10（当天），最新 tag `v0.14.6-beta.5`。准确表述：**活跃提交 + 维护模式 + stable 长期不发版**（stable 停在 `v0.14.5` / 2026-04-16，且同月提交把 `CONTRIBUTING.md` 改成 "maintenance-mode expectations"、删除 `ROADMAP.md`）。是可挖功能、不必怕紧跟的对手，不是"已死"。 |
| 2 | herdr「55k（页面显示，存疑待复核）」 | **复核为真**：55,076 / 55,055（两次独立取值），建仓 2026-03-27，10 个月 55k。是异常爆量型项目，应视为标杆而非可忽略。 |
| 3 | Terry「进程常驻守护仅支持 Unix，Windows 做不到 UI 关了进程还在」 | **成立但需补充**：terry 的后台 daemon 是 **opt-in**（`terminal.persistent_sessions`）且 **Unix only**。同时我们漏掉了它更强的地方：40+ JSON 端点 + SSE 事件 + `wait --state blocked`、8 种 kitty 式平铺、广播输入、会话模板。**terry 是自动化面最完整的直接对手。** |
| 4 | 「§6 #1 OSC 自动标题：`Iciclecreek.Terminal` 已暴露事件，在 `BuildPaneAsync` 里订阅，约 30 行」 | **一半不成立**。实测 `Iciclecreek.Avalonia.Terminal 4.2.1` 元数据：`TerminalControl` 暴露 `ShellStateChanged` / `NotificationRequested` / `AttentionRequested` / `OutputReceived` / `ShellReady`，**但没有 `TitleChanged`**；`TitleChanged` 只在 `TerminalView` 上（`TerminalView` 还多了 `BellRang` 与一组 window 事件）。我们用的是 `TerminalControl`，所以 **OSC 0/2 标题必须自己在 Host 侧解析**（照抄 `OscDirectoryTracker` 的写法规格最省事）。成本从"30 行"修正为"1.5–2 天"，但顺带把 OSC 133 一起做掉更划算。 |
| 5 | 「shelldeck：功能重合 80–90%，是最直接的竞品」 | **体量判断需要下调**：2★ / 22 commits / 单人 / v0.0.15（2026-11-12 后无提交）。但它的**机制设计是同类里最值得抄的**（PTY/UI 双进程 + `sd integration install` hook + `sd spawn/peek/tell/answer/handoff` + 一次性 10 分钟远程链接）。当作"设计样本"，不是"市场威胁"。 |
| 6 | 缺少 Windows 优先的新对手 | 旧文没有收录 **wmux（479★，ConPTY 原生 + Fleet 注意力列表 + iOS 答权限）**、**Connexio（486★，Tauri，项目即工作区）**、**gridbash（132★，`ctl --json` 控制面）**、**caprock（64★，Go daemon）**、**agentty（25★，Rust+GPUI）**。这 5 个 + CLI-Manager 才是真正与我们正面撞车的短名单。 |

---

## 2. 本体能力盘点（代码锚定）

> ✅ 已实现且可用 ｜ 🟡 半实现 / 有代码但未接线 ｜ ❌ 无

### 2.1 ✅ 已实现（这些是资产，别动）

| 能力 | 位置 | 说明 |
|---|---|---|
| 双进程隔离宿主（UI 关了进程还在） | `Workbench.SessionHost` + `Workbench.Sessions` | 命名管道 + 每用户 mutex 单例，UI 重启不杀 PTY |
| 输出回放 + 偏移去重 | [HostedSession.cs:134-196](../src/Workbench.SessionHost/HostedSession.cs#L134-L196)、[PipePtyConnection.cs:62-120](../src/Workbench.Sessions/PipePtyConnection.cs#L62-L120) | `OutputFrame.Offset` 精确续接；缺口显式报错而不是静默混流 |
| 断线自动重连 | [PipePtyConnection.cs:128-161](../src/Workbench.Sessions/PipePtyConnection.cs#L128-L161) | 会话身份校验（Pid + CreatedAt + RestoredFromState） |
| OSC 7 目录跟踪 | [OscDirectoryTracker.cs](../src/Workbench.SessionHost/OscDirectoryTracker.cs) | 状态机 + 4096 上限 + 只接受本机 file URI；比多数竞品更严谨 |
| 状态文件原子写 | [SessionHost/Program.cs:79-95](../src/Workbench.SessionHost/Program.cs#L79-L95) | tmp + `File.Move(overwrite)`，500ms 去抖 |
| BSP 分屏树 + 布局持久化 | [PaneLayout.cs](../src/Workbench.Data/PaneLayout.cs)、`WorkspaceLayout` | 归一化、非法 id 剔除、ratio 钳制 |
| 环境六层继承（进程→代理→全局→工具→项目→启动计划） | [EnvironmentResolver.cs](../src/Workbench.Data/EnvironmentResolver.cs) | **竞品普遍没有**，这是被低估的差异点 |
| 失败退出保留输出 / 退出策略 graceful·always·never | [MainWindow.Recovery.cs:36-38](../src/Workbench.Desktop/MainWindow.Recovery.cs#L36-L38) | 比"退出即关窗"的 DPlex 强 |
| 命令面板 + 工具预设 + 配置导入导出 + 更新通道 + 5 套配色 + 托盘 | [MainWindow.Settings.cs](../src/Workbench.Desktop/MainWindow.Settings.cs) | 产品化基线齐 |

### 2.2 🟡 半实现（有代码/字段，但用户拿不到价值）

| 项 | 证据 | 后果 |
|---|---|---|
| **`ResumeArguments` 完全没用** | 字段 [Models.cs:23](../src/Workbench.Data/Models.cs#L23)；校验 [WorkbenchStore.cs:269](../src/Workbench.Data/WorkbenchStore.cs#L269)；UI [MainWindow.Settings.cs:116](../src/Workbench.Desktop/MainWindow.Settings.cs#L116)；**重启走 `old.Info.Launch`** [Program.cs:262](../src/Workbench.SessionHost/Program.cs#L262) | 用户填了"`--continue`"以为能续会话，实际重跑原命令。**这是当前最伤信任的一处** |
| `ToolProfile.Color` | [Models.cs:25](../src/Workbench.Data/Models.cs#L25)；窗格标题色点 [MainWindow.Panes.cs:133-134](../src/Workbench.Desktop/MainWindow.Panes.cs#L133-L134) | 已接线，但颜色是**工具配色**，不是状态色 |
| `SessionMetadata` / `ProjectLaunchPlan` | 仅被验证程序使用 | 本来该是"历史会话列表 + 一键 resume"和"工作区模板"的数据基础 |
| `GitService.GetDiffAsync` | 未使用 | diff 能力零 |
| 会话身份注入 | `EnvironmentResolver` 不注入任何 `TERMFOLD_*` | agent 无法自证身份 → hook 无处回报（hive 用 `HIVE_SESSION_ID`/`HIVE_SOCKET`/`HIVE_SESSION_TOKEN`） |
| 3 秒轮询 + 全量重建 | [MainWindow.axaml.cs:35](../src/Workbench.Desktop/MainWindow.axaml.cs#L35) 定时器、[:108](../src/Workbench.Desktop/MainWindow.axaml.cs#L108) `list`、[:146-271](../src/Workbench.Desktop/MainWindow.axaml.cs#L146-L271) 清空重建侧栏 | 退出最多延迟 3s 反映；ToolTip/右键菜单被打断；空闲 CPU 0.5%（WT 为 0%）；**且状态点无法稳定显示（重绘会闪）** |

### 2.3 ❌ 未实现（差距清单）

OSC 0/2 自动标题 · OSC 133/633 提示符标记 · agent 三态 · 注意力收件箱 / 未读角标 · hook 集成 · 系统通知 · 广播输入 · 平铺预设 · 命名布局模板 · 会话快照 save/load · 重开最近关闭 · CLI / socket 控制面 · `wait` 原语 · 标签栏 · 命令模板（三级作用域）· 路径健康检查 · 资源管理器集成 · worktree · 内嵌编辑器 · SSH / 远程 / 手机 · 快捷键自定义 · 中文输入法专项验证.

---

## 3. 赛道分层与真正的对撞名单

| 层 | 代表（已核验） | 与我们的关系 |
|---|---|---|
| **① 项目感知终端管理器** | CLI-Manager 817★、**wmux 479★**、Connexio 486★、gridbash 132★、caprock 64★、agentty 25★、DPlex 22★、terry 9★、shelldeck 2★ | 🔴 **直接竞品**，正面同一批用户 |
| **② agent 运行时 / 多路复用器** | herdr 55k★、**cmux 29k★**、zellij 36.7k★、Wave 22.8k★ | 🟠 形态不同但解决同一问题；herdr/cmux 已把"三态 + socket API"变成事实标准 |
| **③ AI 编排台 / ADE** | Orca 171k★、Paseo 27.7k★、agent-orchestrator 15.7k★、Cate 2.3k★、agent-deck 1.4k★、ccmanager 1.3k★、Claude Squad 8.9k★、ntm 473★、amux 588★ | 🟡 功能更重（worktree / PR / Kanban），不是我们的战场 |
| **④ 传统终端** | Windows Terminal、WezTerm、Ghostty、Kitty、Alacritty、Tabby、Warp | ⚪ 参照系。**只有 WT 是我们要抢的用户来源** |

**真正对撞的 7 个（都是 Windows 桌面 + 原生 PTY，不是 tmux/WSL 套壳）**：
`CLI-Manager`（Windows 完整测试）、`wmux`（ConPTY 原生 + iOS）、`Connexio`、`caprock`、`agentty`、`gridbash`、`shelldeck`。
其中 `CLI-Manager` 是唯一"长期高频维护 + 功能已成型"的（2,526 commits，V1.5.4 / 2026-12-04）。

---

## 4. 2026 年赛道的 7 条趋势（带佐证数量）

| # | 趋势 | 佐证（已核验） | 我们的状况 |
|---|---|---|---|
| 1 | **状态从"进程活着"升级为"三态 + 注意力队列"** | 20 个里 15 个有。herdr `working/blocked/idle`；wmux Fleet「Needs you」置顶；DPlex approval/input/finished + 标题栏未读角标 + focus 自动消除 + 冷却；shelldeck 琥珀色 chip + 侧栏按"谁需要你"排序 | ❌ 只有"●运行中/○已退出"两个字符（[MainWindow.axaml.cs:242](../src/Workbench.Desktop/MainWindow.axaml.cs#L242)） |
| 2 | **状态靠 hook + OSC 上报，抓屏只是兜底** | shelldeck `sd integration install`（Claude Code/Codex/Gemini/Devin + 15 个 preview）；CLI-Manager Hook Bridge（127.0.0.1 + bearer token）；hive 三级降级（hook > 屏读 > 超时）+ 可解释；mosaic hooks+fsnotify+OSC 三路 | ❌ 零 |
| 3 | **客户端/服务端拆分 + 可编程控制面成为标配** | 11/20 有。herdr socket API + `api schema --json`；terry 40+ JSON 端点 + SSE + `wait --state`；cmux CLI + Unix socket；shelldeck `sd spawn/peek/tell/handoff/events`；gridbash `ctl --json` | 🟡 协议有 6 个动词，**没有对外 CLI、没有事件、没有 wait** |
| 4 | **恢复被诚实降级为"布局恢复 + 原生 resume 重放"** | 15/20 能重启恢复，其中 5 家自动重放 resume（cmux `Resume Commands` 可自定义、Cate、herdr、MulmoTerminal、ccmanager）。herdr README 直说 "the original processes do not survive" | 🟡 布局 + cwd 有了，**resume 断链** |
| 5 | **一 prompt 扇出到 N 个隔离 worktree** | wmux Multi Task（1 prompt → 最多 8 worktree，按 hunk 采纳）、gridbash `--worktrees`、CLI-Manager worktree 完成向导、Orchestrator.inc 数据模型 | ❌ 且**建议不做**（见 §7.4） |
| 6 | **注意力出口外移到手机** | wmux iOS 直接答 Claude 权限提示；caprock 手机 Approve/Deny；amux iPhone/iPad + Tailscale；Cate、Paseo、Orca、shelldeck（一次性 10 min 链接 + iOS E2E） | ❌ 无，短期也不该做 |
| 7 | **终端内嵌受控浏览器，浏览器也被 agent 驱动** | cmux browser pane 走同一 socket API（快照无障碍树/点击/填表）；wmux 内置浏览器 + MCP；Cate 画布面板 | ❌ 明确不做 |

**读法**：趋势 1/2/3/4 是**入场券**（不做就不是这一类产品）；趋势 5/6/7 是**编排台**的事（不是我们的战场）。

---

## 5. 深度对比矩阵（7 个直接对手）

> ✅ 有 ｜ 🟡 部分 ｜ ❌ 无 ｜ ❓ 未见证据（不等于没有）

| 能力 | **TermFold** | CLI-Manager | wmux | terry | shelldeck | DPlex | herdr |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| 项目分组树 | ✅ | ✅ 多层级+拖拽 | ❓ | ✅ | ✅ | ✅ Space | ✅ |
| 分屏 | ✅ BSP | ✅ 混合嵌套+Tab 跨 pane 拖 | ❓ | ✅ | ✅ 平铺+**自由浮动** | ✅ | ✅ |
| 标签栏 | ❌ 只有侧栏 | ✅ 每 pane 独立 Tab 栏 | ❓ | ✅ | ✅ | ✅ | ✅ |
| **关 UI 进程存活** | ✅ | ✅ daemon | ❓ | 🟡 opt-in·Unix only | ✅ sd-pty | ❌ 关即杀 | ✅ server |
| 重启恢复布局 | ✅ | ✅ | ❓ | ✅ | ✅ | ✅ | ✅ |
| cwd 跟随（OSC 7） | ✅ | 🟡 | ❓ | 🟡 | 🟡 | ❓ | 🟡 |
| **AI 会话 resume** | ❌ 字段未接线 | ✅ 按 CLI 分策略 | ❓ | 🟡 仅内置 tom | ✅ ask/auto/never | ✅ 存 resume 命令 | ✅ 18 个 agent 对照表 |
| 每窗格标题 | ✅ 手工 | ✅ Tab 元数据 | ❓ | ✅ **API 可写可清** | 🟡 显示上条命令 | ✅ | ✅ |
| **OSC 0/2 自动标题** | ❌ | ❌ | ❓ | ❌ | ❌ | ❌ | ✅ |
| **OSC 133 提示符标记** | ❌ | ✅ | ❓ | 🟡 | ❓ | ❓ | 🟡 |
| agent 三态 | ❌ | ✅ 四态（+failed） | ✅ Fleet | ✅ | ✅ | ✅ 三类 | ✅ + `explain` |
| 注意力收件箱 / 未读角标 | ❌ | 🟡 只弹窗 | ✅ Needs you 置顶 | ❌ | 🟡 排序 | ✅ 角标+冷却 | ✅ rollup |
| hook 集成 | ❌ | ✅ Claude/Codex（含远端签名 agent） | ❓ | ✅ +MCP | ✅ Claude/Codex/Gemini/Devin | ❌ 只读锁文件 | ✅ |
| 系统通知 | ❌ | ✅ 弹窗+桌面宠物 | ❓ | ✅ OSC 99 | ✅ chime | ✅ bell | ✅ |
| **CLI / socket 控制面** | 🟡 内部协议 | ❌ | ✅ `wmux` CLI | ✅ 40+ 端点 | ✅ `sd *` | ❌ | ✅ + JSON Schema |
| `wait --state` 原语 | ❌ | ❌ | ❓ | ✅ | ❓ | ❌ | ✅ |
| 广播输入 | ❌ | ❌ | ❓ | ✅ | ❌ | ❌ | ❌ |
| 平铺预设 | ❌ | ❌ | ❓ | ✅ 8 种 | 🟡 tiled/free | ❌ | 🟡 layout.apply |
| 命名布局模板 / 快照 | ❌ | 🟡 Workspan+WebDAV | ❓ | ✅ session save/load | ❌ | ❌ | ✅ 48 份快照 |
| 命令模板（三级作用域+变量） | ❌ | ✅ `${projectPath}` | ❓ | ✅ | ✅ `sd context` | ❌ | ❌ |
| 会话历史（多来源统一） | ❌ | ✅ 11 类来源 | ❓ | ❌ | ❌ | ✅ 全量可检索 | 🟡 |
| Diff / 内置编辑器 | ❌ | ✅ 最全 | ❓ | 🟡 编辑器 | 🟡 diff 对话框 | ✅ VSCode 式 | ❌ |
| Git worktree | ❌ | ✅ 完成向导 | ✅ Multi Task | ❌ | ❌ | ✅ | ❌ |
| SSH / 远程 / 手机 | ❌ | ✅ +Web/Tap | ✅ iOS 答权限 | ✅ 手机控制台 | ✅ +iOS E2E | ❌ | ✅ 多机 |
| 快捷键对齐 WT | ✅ 最接近 | 🟡 可自定义 | ❓ | 🟡 kitty 系 | ❌ `Ctrl+Alt+*` | 🟡 VS Code 系 | 🟡 tmux prefix |
| **中文输入法专项** | ❓ **未验证** | ✅ 候选框锚点冻结 | ❓ | ❓ | ❓ | ❓ | ❓ |
| 原生栈（非 WebView） | ✅ .NET/Avalonia | ❌ Tauri | ❌ Electron | ✅ Rust+GPUI | ❌ 浏览器 | ❌ Electron | ✅ Rust |
| 安装包体积 | 待实测（自包含含 .NET） | 35–48 MB | Electron 量级 | 90–98 MB | 58–63 MB | 116–151 MB | 单二进制 |
| 许可 | 自有 | AGPL-3.0 + 商业 | 未能核验 | GPL-3.0 | MIT | MIT | Apache-2.0 |

> **`❓` 的诚实说明**：wmux 的 README 只写清了「Fleet 注意力列表 / Multi Task worktree / 手机答权限 / 内置浏览器 + MCP」，分屏、标签、daemon 存活、resume 等未在其文档中找到证据。**未核验不等于没有**，评估它对我们的威胁时应先装一次。


**一句话读法**：`✅` 集中在"架构与终端语义"（原生、WT 键位、环境分层、退出策略、断线重连）；`❌` 集中在"**状态可观测 + 可编程 + 恢复闭环**"——恰好是 2026 年用户真正在意的三件事。

---

## 6. 差距归因：哪些我们补得起，哪些补不起

### 6.1 三个"我们成本远低于竞品"的结构性机会

| 机会 | 为什么我们便宜 | 竞品要付什么代价 |
|---|---|---|
| **A. 事件推送 + 状态模型** | Host 已经是长连接命名管道，`HostedSession` 已在 PTY 读循环里解析 OSC（`_directories.Feed`，[HostedSession.cs:144](../src/Workbench.SessionHost/HostedSession.cs#L144)）。加 OSC 0/2 + 133 只是扩展同一个状态机，再在 `SessionInfo` 加字段，UI 从轮询改订阅 | 浏览器架构（shelldeck）要过 WebSocket；Electron（DPlex/wmux）要过 IPC 序列化；TUI（ccmanager）做不了标题栏 |
| **B. CLI 控制面** | 协议已有 `list/create/attach/input/resize/rename/restart/stop/delete`（[Program.cs:208-275](../src/Workbench.SessionHost/Program.cs#L208-L275)）。补一个 `subscribe-events` + `wait` + 一个 `TermFold.exe --ctl` 子命令即可 | terry / herdr / hive 都是从零设计 IPC + token + 事件流 |
| **C. Hook 的挂载点** | 我们在 PTY 侧拥有完整生命周期与子进程环境，注入 `TERMFOLD_SESSION_ID` 即可让 agent 自报 | 浏览器/Electron 竞品要额外做 localhost HTTP + bearer token（CLI-Manager 就是这么干的） |

### 6.2 三个"短期补不回来，必须绕开"的劣势

1. **功能密度差距是数量级的**。CLI-Manager 2,526 commits 已覆盖 11 类会话历史解析、worktree 完成向导、用量看板、SSH 远端 Hook、WebDAV 同步、手机工作台。以我们 5,200 行的体量，**正面堆功能必输**。
2. **生态与社区**：他们 817★ / 2.5k commits / LINUX DO 社区推广；我们尚无外部用户反馈通道。功能之外的信任成本差距更大。
3. **许可与体积**：Tauri 35 MB、Rust 单二进制是"轻"的天花板；我们自包含 .NET 起步就比 Tauri 重。**"轻量"这个词不该再出现在叙事里。**

**结论**：正确的打法是**单点穿透**——把"窗格标题"这一个我们独有的 UI 位置，做成竞品做不了的状态中枢（因为它需要原生窗口 + 每格标题 + 事件驱动三者同时成立）。而不是去补 worktree / 手机 / 编辑器。

---

## 7. 优化清单（按 ROI 排序，带代码位置与验收标准）

> **执行已移交**：[optimization-backlog.md](optimization-backlog.md)。本节保留"为什么做"的推理；"做到什么程度算完"与状态以 backlog 为准，编号映射：P0-1→`TF-P0-1` … P1-7→`TF-P1-7`、P2-1..6→`TF-P2-1..6`。

> ROI = 用户价值 ÷ 实现成本。成本以"一个熟悉本仓库的开发者"计。

### 7.1 🥇 P0：先做，2 周内可交付（preview.3）

#### P0-1　协议 v2：事件推送 + 状态字段（**总闸，其余 4 项都建在它上面**）

- **问题**：UI 每 3 秒 `list` 一次并整块重建侧栏（[MainWindow.axaml.cs:35](../src/Workbench.Desktop/MainWindow.axaml.cs#L35)、[:108](../src/Workbench.Desktop/MainWindow.axaml.cs#L108)、[:146](../src/Workbench.Desktop/MainWindow.axaml.cs#L146)）。退出延迟 ≤3s、UI 抖动、空闲 CPU 0.5%，且**状态点无法稳定显示**。
- **竞品参照**：terry `/api/events`（SSE：`snapshot` / `agent_state` / `terminal_added` / `terminal_removed`）；hive wire protocol；herdr `events.subscribe` / `events.wait`。
- **实现要点**：
  1. `Wire.ProtocolVersion` 1 → 2（[Messages.cs:72](../src/Workbench.Protocol/Messages.cs#L72)），一次到位，preview 阶段不再反复破兼容。
  2. `SessionInfo` 增加：`Title`（OSC 0/2）、`AgentState`（`idle|working|blocked|unknown`）、`AttentionAt`（最后一次需要人介入的时间）、`StateSource`（`hook|osc|timeout`）。
  3. Host 新增 `subscribe-events` 动作：在 `Server` 里维护订阅者列表，`MarkDirty()` 时广播 `session-changed`（**只推变更字段**，不推全量快照）。
  4. UI：轮询降级为 30s 兜底；侧栏改为**增量更新**（`RenderNavigation` 里的清空重建改按 key diff）。
- **验收**：终端退出 ≤200ms 反映到侧栏；空闲 CPU 从 0.5% 降到 ≤0.1%；连开 20 个终端切换 50 次，ToolTip 不打断、无闪烁；协议 v1 客户端连 v2 Host 时给出明确版本错误而不是解析异常。
- **成本**：2–3 天。

#### P0-2　窗格标题变成状态中枢（OSC 0/2 标题 + agent 三态 + 注意力）

- **问题**：标题是手工字符串（[MainWindow.Panes.cs:119](../src/Workbench.Desktop/MainWindow.Panes.cs#L119)），ToolTip 还写着"双击或 F2 重命名工作区"（[:122](../src/Workbench.Desktop/MainWindow.Panes.cs#L122)），与"给每格标题"的定位不匹配。
- **核验结论（重要）**：`TerminalControl` **没有** `TitleChanged` 事件——只有 `TerminalView` 有。所以标题必须在 Host 侧解析（复用 `OscDirectoryTracker` 的状态机写法），顺带把 OSC 133 一起做：
  - `OSC 0/2` → `Title`
  - `OSC 133;A/B/C/D;<exit>`、`OSC 633;…` → 命令边界 + 退出码 → 推导 `working`（有命令未结束）/ `idle`（提示符就绪）
  - `OSC 9` / `OSC 99` / `OSC 1337` → `AttentionAt` + 通知
- **UI**：标题栏 = `[状态色点][自动标题 | 手工标题][分支名]`；色点四态（灰 idle / 蓝 working / **琥珀 blocked** / 红 failed）。注意**现有色点用的是工具配色**（[:133-134](../src/Workbench.Desktop/MainWindow.Panes.cs#L133-L134)），要把它改成状态色，工具配色挪到左侧小竖条或保留为背景描边。
- **竞品参照**：zellij OSC 133/633 全表 + 四路 cwd；CLI-Manager 四态 Tab 状态点；herdr `explain`（**必须能解释"为什么是 blocked"**）。
- **验收**：`pwsh` 里跑 `claude`，标题自动变成 agent 的 OSC 标题；命令跑完 3 秒以上才失败 → 红点 + 通知；不带 OSC 的旧 shell → 保持 `unknown`，不误报 blocked；标题与手工重命名共存时**手工优先**且有清晰规则（标题为空或用户显式改过 → 不覆盖）。
- **成本**：3–4 天（含 Host 解析器 + 单测）。

#### P0-3　接上 `ResumeArguments`（把死字段变成功能）

- **问题**：见 §2.2。**用户已经能填，但填了没用。**
- **实现要点**：
  1. `SessionInfo.Resume` 或 `LaunchSpec` 增加 `ResumeArguments`（随 create 下发）。
  2. Host `restart` 分支（[Program.cs:258-270](../src/Workbench.SessionHost/Program.cs#L258-L270)）加参数 `mode: "original" | "resume"`：`resume` 时用 `ResumeArguments` 替换 arguments，**其余（executable/cwd/env）不变**。
  3. UI：窗格底部"进程已退出"提示（[MainWindow.Panes.cs:149](../src/Workbench.Desktop/MainWindow.Panes.cs#L149)）改成两个动作：`Enter 重跑原命令` / `Ctrl+Enter 续接会话`；设置里 `RestoreOnHostRestart=auto` 时**只对配了 resume 的会话**用 resume。
  4. 删除那行"预留模板"说明文字。
- **竞品参照**：cmux「Resume Commands」可给任意 agent 自定义；herdr 18 个 agent 的 `--resume` 对照表；DPlex 存 resume 命令 + cwd 重放。
- **验收**：给 `claude` 预设配 `["--continue"]` → 关窗 → 重启 Host → 该窗格以 `claude --continue` 恢复，且**其他窗格不受影响**；未配 resume 的会话重启仍跑原命令；Host 状态文件里能读到 resume 参数。
- **成本**：0.5–1 天。**这是全清单里性价比最高的一项。**

#### P0-4　中文输入法专项验证与修复（**战略级风险，必须先验**）

- **问题**：我们是中文优先产品，终端控件是第三方（`Iciclecreek.Avalonia.Terminal 4.2.1`）+ `AtomUI` 输入框。**中文候选框定位、上屏、流式重绘时的候选框漂移，全部未验证。**
- **竞品参照**：CLI-Manager 把这件事写成卖点："中文输入法完美支持 — 候选框锚点冻结 / 流式重绘免疫"；macOS 侧还专门处理 TUI 鼠标上报下的 Option 拖选。
- **做法**：① 在 `pwsh` / `bash` / `wsl` / `vim` / `claude` 五种场景下测：候选框位置随光标、连续上屏不乱序、宽字符换行不破格、Alt+数字选词不被终端吞掉；② 若候选框漂移，在 `TerminalControl` 外包一层固定锚点的 `Popup` 或改用 `TerminalView`；③ 把结果写进 UI 验收脚本（`scripts/verify-ui.ps1`）成为回归项。
- **验收**：上述 5 场景输入"中文输入法测试"10 次无错字、候选框锚定在光标处、`Ctrl+Space` 不被终端拦截为其他功能。
- **成本**：2–5 天（不确定，取决于缺陷深度）。**若发现是控件层缺陷，这条会决定产品能不能卖给中文用户，优先级自动升到 P0-1 之前。**

### 7.2 🥈 P1：4–6 周（preview.4 / 0.1.x）

| # | 项 | 问题 / 证据 | 竞品参照 | 成本 | 验收 |
|---|---|---|---|---|---|
| P1-1 | **CLI 控制面（`termfold` 子命令）** | 协议有 6 个动词但没有对外入口（[Program.cs:208](../src/Workbench.SessionHost/Program.cs#L208)） | terry 40+ 端点、herdr `api schema --json`、shelldeck `sd *` | 2–3 天 | `termfold list --json` / `new --cwd X --tool claude` / `send <id> "text"` / `wait <id> --state blocked --timeout 10m` / `events --json`；全部走现有命名管道，不加新服务 |
| P1-2 | **注入会话身份 + hook 安装器** | `EnvironmentResolver` 不注入任何变量 | hive `HIVE_SESSION_ID`/`HIVE_SOCKET`/`HIVE_SESSION_TOKEN`；shelldeck `sd integration install` | 2 天 | 子进程环境含 `TERMFOLD_SESSION_ID`/`TERMFOLD_PIPE`；提供 `termfold integration install --agent claude`，只增删自己的 hook 段落，可预览、可回滚 |
| P1-3 | **注意力收件箱** | 无 | DPlex（角标 + focus 自动消除 + 冷却）、wmux Fleet | 1–2 天 | 侧栏顶部固定"需要你 · N"分组，列 blocked 会话，点击跳转并清除；可关闭 |
| P1-4 | **重开最近关闭 + 历史会话 resume** | `SessionMetadata` 未被使用 | DPlex 全量历史可检索；cmux resume 命令 | 2 天 | `Ctrl+Shift+Z` 重开最近关闭（区分"重跑原命令/续接会话"）；历史列表按项目分组，显示退出码与时长 |
| P1-5 | **命令模板（三级作用域 + 变量替换）** | 只有工具预设（静态 argv） | CLI-Manager `${projectPath}`/`${projectName}`、全局/项目/会话三级 | 1–2 天 | 模板可含 `${projectPath}` `${projectName}` `${sessionTitle}`；在命令面板里可搜索执行；不自动执行（需回车确认） |
| P1-6 | **内存治理（把 2× WT 拉回 1.3× 以内）** | 412 MB vs 213 MB；GPU 纹理 56 MB | CLI-Manager 隐藏终端 30s 释放 WebGL；AtomUI 裁剪 | 2–4 天 | ① 隐藏工作区时释放终端控件（已有 `ReleaseTerminal`，扩展为延迟释放）；② `DOTNET_GCConserveMemory=5`；③ 软件渲染回退开关；④ AtomUI 只引用实际用到的控件。目标：合计 WS ≤280 MB、冷启动 ≤1400 ms |
| P1-7 | **路径健康检查 + 资源管理器集成** | 项目目录失效只在启动时报错 | CLI-Manager 自动检测失效路径 + "在此处打开 CLI-Manager" | 1 天 | 侧栏对失效目录显示警告图标与"重新定位"；注册表/安装器写入文件夹右键菜单 |

### 7.3 🥉 P2：季度（0.2.0+，竞争差异化）

| # | 项 | 说明 | 成本 |
|---|---|---|---|
| P2-1 | **平铺预设（grid / tall / fat / stack）** | terry 8 种是唯一完整实现，赛道里只有 3/20 有——**不是入场券，但它能让我们的 BSP 树用起来更爽**。用 `PaneLayout` 生成 N 叶 BSP 树即可（grid(4) = `vertical(h(a,b), h(c,d))`） | 2–3 天 |
| P2-2 | **命名布局模板 + 会话快照** | terry `session save/load` 是赛道唯一完整实现；我们 `ProjectLaunchPlan` 已有数据基础 | 3 天 |
| P2-3 | **广播输入** | terry 唯一实现（`ctrl-alt-b`）；对"多项目跑同一条命令"有用 | 1 天 |
| P2-4 | **标题栏内嵌工作区标签条** | 我们为"省高度"取消了第二排标签栏，但 WT 迁移用户的心智模型是标签栏。折中方案：在 56px 标题栏中间区（现在是 `ProjectTitle / WorkspaceTitleButton`，[MainWindow.axaml:9-14](../src/Workbench.Desktop/MainWindow.axaml#L9-L14)）放一条紧凑的可滚动标签条，**零额外高度** | 2 天 |
| P2-5 | **快捷键自定义** | CLI-Manager / hive / zellij 全员可自定义；我们的键位写死在 `OnKeyDown`（[MainWindow.axaml.cs:619-639](../src/Workbench.Desktop/MainWindow.axaml.cs#L619-L639)） | 2–3 天 |
| P2-6 | **WT 快捷键 1:1 补齐** | 缺 `Ctrl+Shift+D`（复制标签）、`Alt+Shift+D`（复制窗格）、`Ctrl+Alt+1..9`（跳第 N 个工作区）、`Ctrl+Shift+1..9`（移动标签） | 1 天 |

### 7.4 明确不做（写下来，避免反复讨论）

| 项 | 理由 |
|---|---|
| Git worktree 隔离 / 完成向导 | 10/20 有，但它是"编排台"的数据模型（一任务=一 worktree+分支+PR），与"轻工作台"定位冲突；CLI-Manager 做了 2,500 commits 才成型 |
| 11 类会话历史解析 / Diff 回看 / 用量看板 | 这是 CLI-Manager 的护城河，正面撞必输；我们只做"本产品自己的会话历史 + resume" |
| 内嵌编辑器 / 内嵌浏览器 / SSH / 手机 / Web 端 | 需要服务端或多端工程；20 个项目里做得好的都是专项产品 |
| 多来源 agent 屏幕状态推断（屏读兜底） | 误报代价高（herdr 自己也只敢在严格匹配时才标 blocked）。我们优先 hook + OSC，**宁可不显示状态，也不显示错误状态** |

---

## 8. 定位与叙事修正

### 8.1 旧叙事的问题

> "给 Windows Terminal 的分屏，加上每个窗格的标题。"

- 这句话在 2026 年已经**不构成差异**：terry 有 API 可写标题、herdr 有 OSC 自动标题、CLI-Manager 有 Tab 状态点。
- 它把产品定义成"终端增强"，而用户 2026 年的真实问题是"**五个 agent 同时在跑，哪个在等我**"。

### 8.2 建议的新叙事

> **TermFold：Windows 原生的多 agent 终端工作台。**
> 每个窗格就是一个 agent 会话——自动标题、状态一目了然、关掉窗口任务还在跑、重启后按各自的 resume 命令接回来。
> 键位与 Windows Terminal 一致，装完就能用，不背一个浏览器。

三句话对应三个可验证的点：`自动标题+状态`（P0-2）、`关窗仍在跑`（已有）、`重启 resume`（P0-3）、`WT 键位`（已有 + P2-6）、`非 WebView`（真）。

### 8.3 性能叙事必须诚实

| 指标 | TermFold | Windows Terminal | 结论 |
|---|---:|---:|---|
| 冷启动 | 1814 ms | 1157 ms | 1.6× 慢 |
| 合计 WorkingSet | 412 MB | 213 MB | 2.0× 重 |

**不再使用"轻量"。** 改用："**无浏览器内核、无运行时依赖，单机离线可用；内存占用主要来自 .NET 运行时与 GPU 纹理，正在按 §7.2 P1-6 收敛。**" 同时**必须实测** Tauri（CLI-Manager）与 Electron（DPlex）对照组，否则连"比 Electron 轻"这句话都不能写。

### 8.4 竞争定位一句话（对外）

> 比 CLI-Manager **轻一个量级、快一个层级**（无 WebView）；比 Windows Terminal **多一整层 agent 状态与恢复**；比 tmux / zellij **不用学新键位**。

---

## 9. 风险清单

| 风险 | 现状 | 处置 |
|---|---|---|
| **中文输入法** | 未验证 | P0-4，验证前不做任何中文市场推广 |
| **"轻量"实证缺失** | 2× WT 内存 | §8.3 改口径 + P1-6 收敛 |
| **`ResumeArguments` 假承诺** | UI 可填但无效 | P0-3，**这是当前唯一的"说到做不到"** |
| **功能密度差距** | CLI-Manager 2,526 commits | 单点穿透（标题=状态中枢），不铺功能面 |
| **单点依赖第三方终端控件** | `Iciclecreek.Terminal` 无 `TitleChanged`、`TerminalControl` 能力弱于 `TerminalView` | 关键能力（OSC 解析、状态）放 Host 侧，降低控件替换成本；评估 `TerminalView` |
| **竞品许可差异** | CLI-Manager AGPL-3.0 + 商业双授权；terry GPL-3.0 | 我们自有许可在商业分发上是优势，可写进对比 |
| **发布流程** | `preview.2` 源码已改但未发版；preview.1 是唯一归档版本 | 先发 preview.2（含 P0-3 修复），再发 preview.3（含 P0-1/2） |

---

## 10. 来源

| 类别 | 链接 |
|---|---|
| 竞品索引（638 项目，2026-12 快照） | [erson/awesome-agent-orchestrators](https://github.com/erson/awesome-agent-orchestrators) |
| 跨工具特性矩阵（2026-12-06） | [kzahel/yepanywhere · feature-matrix.md](https://github.com/kzahel/yepanywhere/blob/main/docs/competitive/feature-matrix.md) |
| CLI-Manager | [dark-hxx/CLI-Manager](https://github.com/dark-hxx/CLI-Manager)（默认分支 `master`） |
| herdr | [herdrdev/herdr](https://github.com/herdrdev/herdr)（默认分支 `master`） |
| terry | [bindoffice/terry](https://github.com/bindoffice/terry) |
| wmux | [openwong2kim/wmux](https://github.com/openwong2kim/wmux) |
| Connexio | [yandanp/Connexio](https://github.com/yandanp/Connexio) |
| gridbash | [jasonsuhari/gridbash](https://github.com/jasonsuhari/gridbash) |
| caprock | [dspv/caprock](https://github.com/dspv/caprock) |
| agentty | [empty-user77/agentty](https://github.com/empty-user77/agentty) |
| DPlex | [Ron537/DPlex](https://github.com/Ron537/DPlex) |
| shelldeck | [codejunction/shelldeck](https://github.com/codejunction/shelldeck) |
| cmux | [manaflow-ai/cmux](https://github.com/manaflow-ai/cmux) |
| zellij | [zellij-org/zellij](https://github.com/zellij-org/zellij) |
| Wave Terminal | [wavetermdev/waveterm](https://github.com/wavetermdev/waveterm) |
| hive | [lucascaro/hive](https://github.com/lucascaro/hive) |
| ccmanager | [kbwo/ccmanager](https://github.com/kbwo/ccmanager) |
| 本体实测数据 | [competitive-analysis.md §9](competitive-analysis.md)（Release + R2R + PGO，2026-12-10） |

---

## 11. 更新日志

| 日期 | 变更 |
|---|---|
| 2026-12-10 | 初版。20 个竞品页面级核验；修正旧文 6 处事实；建立代码锚定的能力盘点、7 对手对比矩阵、P0/P1/P2 优化清单与定位修正 |
