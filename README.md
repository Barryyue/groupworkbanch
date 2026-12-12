# TermFold

<img src="src/TermFold.Desktop/Assets/app.png" alt="TermFold folded terminal logo" width="96" height="96" />

**[English](#termfold) | [简体中文](#termfold-简体中文介绍)**

Cross-platform desktop CLI and AI terminal workspace built with .NET 10, Avalonia 12, official **AtomUI 6.3.3** (Ant Design + Token-driven themes, zero FluentTheme), and a persistent isolated PTY host (`TermFold.SessionHost`). Windows, Ubuntu 24.04 x64 and macOS (arm64 and x64) self-contained builds pass real PTY lifecycle regression; the Linux build is also validated inside Arch, Fedora, Debian and AlmaLinux containers. Windows UI acceptance covers 64 scenarios, and NativeAOT (`win-x64`) is supported on .NET SDK 10.0.403+.

## What's in 0.2.0

- **AtomUI-native desktop UI**: `atom:Window` CSD title bar with breadcrumb & `WindowTitleBarButton` actions, `Form` + `LineEdit` / `TextArea` / `Select` / `CheckBox` dialogs, `Alert`, `Empty`, `ContextMenu`, `ToolTip`, and 5 token-driven colour presets (`Themes/*.theme.xml`).
- **Protocol v2 & Live Event Push**: `subscribe-events` pushes `snapshot` / `upsert` / `removed` deltas in real time (30s fallback polling), structured `ErrorCodes`, and fire-and-forget PTY input without per-chunk ack latency.
- **Pane Title & Agent Status Hub**: Parses `OSC 0/2` titles, `OSC 133/633` command boundaries & exit codes, and `OSC 9/99/1337` attention cues; separates the clickable 3px marker bar from the live status dot; preserves manual titles (`TitleSource = "manual"`) with one-click restore; sidebar **Needs Attention** inbox jumps directly to blocked/failed panes.
- **Session Lifecycle & Resume**: Wires `ResumeArguments` for `Ctrl+Enter` resume, Command Palette **Resume Active Session**, and `auto` host-restart recovery; supports reopening recently closed terminals (`Ctrl+Shift+Alt+T`).
- **CLI Control Plane (`termfold`) & Identity Injection**: `TermFold.Cli` (`list`, `new`, `send`, `wait`, `events`, `state`, `hook-snippet`) plus automatic `TERMFOLD_SESSION_ID` & `TERMFOLD_PIPE` injection for spawned processes.
- **Productivity & Layouts**: Three-scope command templates (`global` / `project` / `session`) with `{project_dir}`, `{cwd}`, `{session_id}`, `{session_name}`, `{branch}` expansion; tiling presets (`grid` / `tall` / `fat`) and named layout templates; workspace broadcast input (`Ctrl+Alt+I`); missing-directory indicator & relocate; Windows Explorer context menu toggle.
- **Three-Language Localization (`zh-CN` / `zh-TW` / `en-US`)**: AOT-safe static resource catalog with live switching in Settings (plus `system` auto-detect).

## Run

Requires .NET SDK 10.0.403+ (for NativeAOT; 10.0.402+ for JIT/ReadyToRun) and PowerShell 7 (Windows PowerShell is also supported on Windows).

> **Note on running directly**: `TermFold.SessionHost` stays alive in the background so your terminal sessions survive UI restarts. If an existing `TermFold.SessionHost` is running from `bin/Debug/net10.0/host/`, rebuilding `Debug` will fail to overwrite `host/TermFold.SessionHost.exe`. Use `-Release`, or stop the background host first (`TermFold.exe --shutdown-host`).

```powershell
# Recommended on Windows (Release build)
./scripts/run.ps1 -Release

# Or Debug build (when no Debug SessionHost is locking bin/Debug/net10.0/host)
./scripts/run.ps1

# Or run directly via dotnet CLI
dotnet run --project src/TermFold.Desktop/TermFold.Desktop.csproj -c Release
```

## Build, test and publish

```powershell
# Data & diagnostics verification (91 checks)
dotnet run --project src/TermFold.Data/Verification/TermFold.Data.Verification.csproj -c Release

# Session host & PTY smoke tests
dotnet build src/TermFold.SessionHost/TermFold.SessionHost.csproj -c Release
dotnet run --project tests/TermFold.Smoke/TermFold.Smoke.csproj -c Release -- "$PWD/src/TermFold.SessionHost/bin/Release/net10.0/TermFold.SessionHost.exe"

# Windows UI acceptance (64 checks)
./scripts/verify-ui.ps1 -Configuration Release

# Self-contained (ReadyToRun + TieredPGO) or NativeAOT publish
./scripts/publish.ps1 -Runtime win-x64 -SelfContained
./scripts/publish.ps1 -Runtime win-x64 -Aot
```

## Components

- `src/TermFold.Desktop`: Avalonia / AtomUI workspace, terminal views, navigation, localization (`Strings.cs`), settings and dialogs.
- `src/TermFold.Cli`: `termfold` CLI control plane (`list` / `new` / `send` / `wait` / `events` / `state` / `hook-snippet`).
- `src/TermFold.Data`: SQLite configuration, environment resolution, diagnostics, and read-only Git status.
- `src/TermFold.Sessions`: Pipe client (`SessionClient`), event subscription, and PTY connection adapter.
- `src/TermFold.SessionHost`: Persistent isolated PTY/session host with OSC 0/2/7/9/99/133/633/1337 tracking.
- `src/TermFold.Protocol`: Versioned (v2) JSON-lines management protocol, `SessionEvent`, `ErrorCodes`, and raw output frames.
- `tests/TermFold.Smoke`: Real PTY lifecycle, reconnect, OSC, and protocol v2 regression suite.

## Docs

- [docs/atomui-migration.md](docs/atomui-migration.md) — AtomUI 全面迁移记录与约束。
- [docs/i18n-plan.md](docs/i18n-plan.md) — 多语言适配（简体中文 / 繁體中文 / English）架构与验收。
- [docs/optimization-backlog.md](docs/optimization-backlog.md) — 优化执行清单（TF-P0/P1/P2/Q）。
- [docs/roadmap.md](docs/roadmap.md) — 版本与交付规划。
- [scripts/RELEASING.md](scripts/RELEASING.md) — 发布与更新通道规范。

Third-party notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## License

TermFold is licensed under **LGPL-3.0-or-later** ([LICENSE](LICENSE), [COPYING](COPYING)).

---

# TermFold 简体中文介绍

> **一句话定位**：**原生的多 Agent 终端工作台**——基于 .NET 10 + Avalonia 12 + 官方 **AtomUI 6.3.3**（Ant Design 语言 + Token 驱动主题）与持久化隔离后台 `TermFold.SessionHost` 构建。每个窗格就是一个独立会话：自动标题、状态一目了然、关闭窗口任务仍在后台运行、重启后按各自的 resume 参数接回。

## 核心特性（0.2.0）

- **AtomUI 原生界面与 5 套预设主题**：全面移除 `FluentTheme`，采用 `atom:Window`、`Form`、`LineEdit`、`TextArea`、`Select`、`Alert`、`Empty`、`WindowTitleBarButton` 等组件，内置 5 套主题定义（`Themes/*.theme.xml`），支持深浅色切换与整窗透明材质（Acrylic / Mica / Blur / Transparent）。
- **协议 v2 事件推送与无阻塞输入**：`subscribe-events` 实时推送 `snapshot` / `upsert` / `removed` 变更（替代 3 秒轮询，30 秒兜底），附带结构化错误码 `ErrorCodes` 与无逐块 ack 延迟的终端输入。
- **窗格标题与状态中枢**：后台实时解析 `OSC 0/2` 标题、`OSC 133/633` 命令边界与退出码、`OSC 9/99/1337` 注意力提醒；左侧 3px 工具识别色条与状态色点分离；手动改名（`TitleSource = "manual"`）不被覆盖，右键支持「恢复自动标题」；侧栏顶部提供「需要你 · N」注意力收件箱一键跳转。
- **会话恢复与重开**：接通 `ResumeArguments`（支持退出窗格 `Ctrl+Enter` 续接、命令面板「续接当前会话」及后台重启 `auto` 自动续接）；支持重开最近关闭的终端（`Ctrl+Shift+Alt+T`）。
- **CLI 控制面 `termfold` 与身份注入**：子进程自动注入 `TERMFOLD_SESSION_ID` 与 `TERMFOLD_PIPE`；提供 `termfold list / new / send / wait / events / state / hook-snippet` 命令供脚本或 AI Agent Hook 调用。
- **效率增强**：三级命令模板（全局 / 项目 / 会话 + `{project_dir}`、`{cwd}`、`{session_id}`、`{branch}` 变量替换）；平铺预设（`grid` / `tall` / `fat`）与命名布局模板；工作区广播输入（`Ctrl+Alt+I`）；缺失目录健康提示与重定位；Windows 资源管理器右键菜单集成。
- **三语本地化**：内置 **简体中文**、**繁體中文**、**English** 与跟随系统，在设置页切换后实时生效（NativeAOT 零反射安全）。

## 如何启动本项目

> **为什么有时直接运行 Debug 启动会失败？**  
> `TermFold.SessionHost` 会在后台常驻以保持终端进程存活。如果本机已经有一个从 `bin/Debug/net10.0/host/` 启动的旧后台进程，再次编译 Debug 时会因 `TermFold.SessionHost.exe` 被占用而复制失败。建议直接用 **Release** 模式启动，或先关闭旧后台（`TermFold.exe --shutdown-host`）。

```powershell
# 推荐：构建并启动 Release 版本（不会与 Debug 后台锁冲突）
./scripts/run.ps1 -Release

# 或直接使用 dotnet CLI 启动
dotnet run --project src/TermFold.Desktop/TermFold.Desktop.csproj -c Release

# 若需 Debug 启动（确保没有旧 Debug 后台占用）
./scripts/run.ps1
```

## 常用快捷键

| 快捷键 | 功能 |
|---|---|
| `Ctrl+Shift+P` | 打开命令面板（也可点右上角放大镜图标） |
| `Ctrl+Shift+T` / `Ctrl+Shift+N` | 当前工作区新建终端 / 新建工作区 |
| `Ctrl+Shift+D` | 在同目录同程序复制当前终端窗格 |
| `Alt+Shift++` / `Alt+Shift+-` | 左右分屏 / 上下分屏 |
| `Alt+方向键` / `Alt+Shift+方向键` | 切换焦点窗格 / 调整分割大小 |
| `Ctrl+Tab` / `Ctrl+Alt+1..8` | 切换工作区 |
| `Ctrl+Alt+I` | 切换工作区广播输入 |
| `F2` / `Shift+F2` | 就地重命名终端 / 重命名工作区 |
| `Ctrl+Shift+Alt+T` | 重开最近关闭的终端 |
| `Ctrl+Alt+↑/↓/0` | 调整整窗透明度 / 重置为不透明 |
| `F11` / `Alt+Enter` | 切换全屏 |

## 构建、验证与发布

```powershell
# 1. 数据与诊断验证（91 项）
dotnet run --project src/TermFold.Data/Verification/TermFold.Data.Verification.csproj -c Release

# 2. 会话后台与 PTY 冒烟测试
dotnet build src/TermFold.SessionHost/TermFold.SessionHost.csproj -c Release
dotnet run --project tests/TermFold.Smoke/TermFold.Smoke.csproj -c Release -- "$PWD/src/TermFold.SessionHost/bin/Release/net10.0/TermFold.SessionHost.exe"

# 3. Windows 桌面 UI 验收（64 项）
./scripts/verify-ui.ps1 -Configuration Release

# 4. 打包自包含或 NativeAOT（NativeAOT 需 .NET SDK 10.0.403+）
./scripts/publish.ps1 -Runtime win-x64 -SelfContained
./scripts/publish.ps1 -Runtime win-x64 -Aot
```

## 开源协议

本项目基于 **LGPL-3.0-or-later** 协议开源，详见 [LICENSE](LICENSE) 与 [COPYING](COPYING)，第三方声明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
