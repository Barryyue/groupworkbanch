<div align="center">

<img src="src/TermFold.Desktop/Assets/app.png" width="104" height="104" alt="TermFold" />

# TermFold

**A multi-agent terminal workspace where every pane is its own persistent session.**

.NET 10 · Avalonia 12 · official AtomUI 6.3.3 (Ant Design tokens, zero FluentTheme) · isolated PTY host

[![Validate](https://github.com/AtomUICommunity/TermFold/actions/workflows/ci.yml/badge.svg)](https://github.com/AtomUICommunity/TermFold/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/AtomUICommunity/TermFold?label=release)](https://github.com/AtomUICommunity/TermFold/releases/latest)
[![License](https://img.shields.io/badge/license-LGPL--3.0--or--later-blue)](LICENSE)

**[English](#english) · [简体中文](#简体中文)**

</div>

<p align="center">
  <img src="docs/images/app-dark.png" width="49%" alt="TermFold main window, dark preset" />
  <img src="docs/images/app-light.png" width="49%" alt="TermFold main window, light preset" />
</p>

<p align="center">
  <img src="docs/images/tray-menu.png" width="42%" alt="Native tray menu" />
  <img src="docs/images/app-translucent.png" width="49%" alt="Translucent window" />
</p>

<p align="center"><sub>Dark / light presets · native tray menu (right-click) · translucent window with a DWM backdrop</sub></p>

---

## English

### Why TermFold

- **Sessions outlive the UI.** `TermFold.SessionHost` owns the PTYs, so closing the window (or crashing) never kills a running build, agent or REPL. Reopen and every pane replays its buffer and reattaches.
- **Every pane carries its own identity.** `OSC 0/2` titles, `OSC 133/633` command boundaries and exit codes, attention cues from `OSC 9/99/1337`: the sidebar shows a "needs you" inbox that jumps straight to the blocked pane.
- **An agent-friendly control plane.** The `termfold` CLI (`list` / `new` / `send` / `wait` / `events` / `state` / `hook-snippet`) talks to the same host, and spawned processes get `TERMFOLD_SESSION_ID` + `TERMFOLD_PIPE` injected, so scripts and AI agents can drive or observe panes without screen-scraping.
- **One process, one tray icon.** Since 0.2.2 a second launch surfaces the running window instead of starting a rival instance, and the tray menu is a real native menu with both "quit the UI" and "quit everything".

### What's new in 0.2.2

- **Native Windows tray**: built on `Shell_NotifyIcon` + `TrackPopupMenuEx` instead of Avalonia's themed popup, so right-click actually opens a menu; it survives Explorer restarts and restores the window on left click.
- **Real "quit the application"**: the tray menu and the command palette now offer *quit everything* (stops the host, ends the PTYs) next to *quit the UI* (keeps background sessions).
- **Single instance per data directory**: a named mutex plus a pipe that brings the existing window forward; verification runs stay isolated because the identity is the data-directory hash.
- **No more silent crashes**: sidebar handlers are guarded and a UI-thread exception handler logs the stack instead of taking the process down.
- **Localized installer**: the Windows setup wizard ships English and Simplified Chinese, follows the Windows UI language and remembers the choice for uninstall.

Everything from 0.2.x is still here: AtomUI-native dialogs and five token-driven colour presets, protocol v2 live event push, resume-on-restart, three-scope command templates, tiling and layout templates, broadcast input, and live zh-CN / zh-TW / en-US switching.

### Install

| Platform | Package |
| --- | --- |
| Windows 10/11 x64 | `TermFold-0.2.2-win-x64-setup.exe` (per-user install, no admin) or `…-win-x64.zip` for the self-updater |
| Ubuntu 24.04 / Debian / Fedora / RHEL / Arch | `.deb`, `.rpm`, `.pkg.tar.zst`, portable `.tar.gz` |
| macOS 12+ | `.dmg` (arm64 / x64) or portable `.tar.gz` |

Download from [Releases](https://github.com/AtomUICommunity/TermFold/releases/latest); each asset ships a `.sha256`. The app checks the stable channel (`stable.json` on the `channel-stable` release) and can download, verify (ECDSA-signed manifest + SHA-256) and install updates itself. macOS builds are unsigned: right-click → Open, or `xattr -dr com.apple.quarantine`.

### Build and test

Requires .NET SDK 10.0.403+ (NativeAOT) and PowerShell 7.

```powershell
./scripts/run.ps1 -Release                       # build and launch

dotnet run --project src/TermFold.Data/Verification/TermFold.Data.Verification.csproj -c Release   # data & diagnostics (91 checks)
dotnet run --project tests/TermFold.Smoke/TermFold.Smoke.csproj -c Release -- "$PWD/src/TermFold.SessionHost/bin/Release/net10.0/TermFold.SessionHost.exe"  # PTY lifecycle
./scripts/verify-ui.ps1 -Configuration Release    # Windows UI acceptance (64 checks, real window + real host)

./scripts/publish.ps1 -Runtime win-x64 -SelfContained   # ReadyToRun + TieredPGO
./scripts/publish.ps1 -Runtime win-x64 -Aot             # NativeAOT
./scripts/package.ps1 -Runtime win-x64                  # installer, zip, checksums
```

> The session host keeps running in the background. If a `Debug` build refuses to overwrite `bin/Debug/net10.0/host/TermFold.SessionHost.exe`, use `-Release` or run `TermFold.exe --shutdown-host` first.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+Shift+P` | Command palette |
| `Ctrl+Shift+T` / `Ctrl+Shift+N` | New terminal in workspace / new workspace |
| `Ctrl+Shift+D` | Duplicate the focused pane (same directory, same program) |
| `Alt+Shift++` / `Alt+Shift+-` | Split right/down · split down/right (nested) |
| `Alt+Arrows` / `Alt+Shift+Arrows` | Move focus between panes / resize the split |
| `Ctrl+Tab` / `Ctrl+Alt+1..8` | Next workspace / jump to workspace N |
| `F2` / `Shift+F2` | Rename pane / workspace in place |
| `Ctrl+Shift+Alt+T` | Reopen the last closed terminal |
| `Ctrl+Alt+↑/↓/0` | Step window opacity / reset to opaque |
| `Ctrl+Alt+I` | Toggle broadcast input to the workspace |
| `F11` / `Alt+Enter` | Full screen |

### Components

| Project | Role |
| --- | --- |
| `src/TermFold.Desktop` | Avalonia/AtomUI workspace, terminal views, navigation, settings, localization |
| `src/TermFold.Cli` | `termfold` control plane |
| `src/TermFold.Data` | SQLite configuration store, environment resolution, Git status |
| `src/TermFold.Sessions` | Pipe client, event subscription, PTY adapter |
| `src/TermFold.SessionHost` | Persistent isolated PTY/session host with OSC tracking |
| `src/TermFold.Protocol` | Versioned (v2) JSON-lines protocol, events, error codes |
| `tests/TermFold.Smoke` | Real PTY lifecycle, reconnect, OSC and protocol regression |

### Docs

[Architecture review](docs/architecture-review.md) · [AtomUI migration](docs/atomui-migration.md) · [i18n plan](docs/i18n-plan.md) · [Optimization backlog](docs/optimization-backlog.md) · [Roadmap](docs/roadmap.md) · [Release process](scripts/RELEASING.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

---

## 简体中文

### 为什么是 TermFold

- **界面退出，任务不停。** PTY 全都握在 `TermFold.SessionHost` 手里：关窗口、甚至界面崩了，正在跑的构建、Agent、REPL 都不受影响。再次打开时每个窗格回放缓冲并重新接上。
- **每个窗格都有自己的身份。** 解析 `OSC 0/2` 标题、`OSC 133/633` 命令边界与退出码、`OSC 9/99/1337` 注意力信号；侧栏「需要你」收件箱可一键跳到卡住的那个窗格。
- **给 Agent 用的控制面。** `termfold` CLI（`list` / `new` / `send` / `wait` / `events` / `state` / `hook-snippet`）直连同一个 host，子进程自动注入 `TERMFOLD_SESSION_ID` 与 `TERMFOLD_PIPE`，脚本与 AI Agent 不必去截屏。
- **一个进程、一个托盘图标。** 0.2.2 起重复启动只会把已有窗口拉到前面；托盘是原生 Win32 菜单，同时提供「退出界面」和「退出程序」。

### 0.2.2 更新要点

- **原生 Windows 托盘**：改用 `Shell_NotifyIcon` + `TrackPopupMenuEx`，右键真正能弹出菜单；资源管理器重启后自动重新注册，左键单击把窗口恢复出来。
- **真正的「退出程序」**：托盘菜单与命令面板新增 *退出 TermFold（结束后台会话）*，与「退出界面（后台会话继续）」并列。
- **按数据目录单实例**：命名互斥 + 管道唤起已有窗口；因为身份取自数据目录哈希，`verify-ui` 之类隔离运行互不影响。
- **不再无声闪退**：侧栏事件处理器加 `Guard`，UI 线程异常统一记录堆栈并保持进程存活。
- **安装向导多语言**：Windows 安装程序提供英语与简体中文，跟随系统 UI 语言，卸载沿用上次选择。

0.2.x 既有能力保持不变：AtomUI 原生对话框与 5 套 Token 主题、协议 v2 实时事件推送、重启续接、三级命令模板、平铺与命名布局、广播输入，以及简中 / 繁中 / 英文实时切换。

### 安装

| 平台 | 安装包 |
| --- | --- |
| Windows 10/11 x64 | `TermFold-0.2.2-win-x64-setup.exe`（每用户安装，无需管理员）或 `…-win-x64.zip`（自更新用） |
| Ubuntu 24.04 / Debian / Fedora / RHEL / Arch | `.deb`、`.rpm`、`.pkg.tar.zst`、便携 `.tar.gz` |
| macOS 12+ | `.dmg`（arm64 / x64）或便携 `.tar.gz` |

从 [Releases](https://github.com/AtomUICommunity/TermFold/releases/latest) 下载，每个包都附 `.sha256`。应用会检查 stable 通道（`channel-stable` 发布里的 `stable.json`），可自行下载、校验（ECDSA 签名清单 + SHA-256）并安装更新。macOS 包未签名：右键「打开」，或执行 `xattr -dr com.apple.quarantine`。

### 快捷键

| 快捷键 | 功能 |
|---|---|
| `Ctrl+Shift+P` | 打开命令面板（也可点右上角放大镜图标） |
| `Ctrl+Shift+T` / `Ctrl+Shift+N` | 当前工作区新建终端 / 新建工作区 |
| `Ctrl+Shift+D` | 在同目录同程序复制当前终端窗格 |
| `Alt+Shift++` / `Alt+Shift+-` | 左右分屏 / 上下分屏（支持递归嵌套） |
| `Alt+方向键` / `Alt+Shift+方向键` | 切换焦点窗格 / 调整分割大小 |
| `Ctrl+Tab` / `Ctrl+Alt+1..8` | 切换工作区 / 跳到第 N 个工作区 |
| `F2` / `Shift+F2` | 就地重命名终端 / 工作区 |
| `Ctrl+Shift+Alt+T` | 重开最近关闭的终端 |
| `Ctrl+Alt+↑/↓/0` | 调整整窗透明度 / 重置为不透明 |
| `Ctrl+Alt+I` | 切换工作区广播输入 |
| `F11` / `Alt+Enter` | 切换全屏 |

### 构建与验证

```powershell
./scripts/run.ps1 -Release                        # 构建并启动

dotnet run --project src/TermFold.Data/Verification/TermFold.Data.Verification.csproj -c Release   # 数据与诊断（91 项）
dotnet run --project tests/TermFold.Smoke/TermFold.Smoke.csproj -c Release -- "$PWD/src/TermFold.SessionHost/bin/Release/net10.0/TermFold.SessionHost.exe"  # PTY 生命周期
./scripts/verify-ui.ps1 -Configuration Release     # Windows 桌面验收（64 项，真窗口 + 真后台）

./scripts/publish.ps1 -Runtime win-x64 -SelfContained   # ReadyToRun + TieredPGO
./scripts/publish.ps1 -Runtime win-x64 -Aot             # NativeAOT
./scripts/package.ps1 -Runtime win-x64                  # 安装器、zip、校验和
```

> 后台常驻：若 `Debug` 编译提示 `host/TermFold.SessionHost.exe` 被占用，用 `-Release` 启动，或先执行 `TermFold.exe --shutdown-host`。

### 文档

[架构评审](docs/architecture-review.md) · [AtomUI 迁移](docs/atomui-migration.md) · [多语言方案](docs/i18n-plan.md) · [优化清单](docs/optimization-backlog.md) · [版本规划](docs/roadmap.md) · [发布流程](scripts/RELEASING.md) · [第三方声明](THIRD-PARTY-NOTICES.md)

---

## License

TermFold is licensed under **LGPL-3.0-or-later** — see [LICENSE](LICENSE) and [COPYING](COPYING); third-party notices in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
本项目基于 **LGPL-3.0-or-later** 开源。
