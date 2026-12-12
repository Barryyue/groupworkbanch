# TermFold

<img src="src/TermFold.Desktop/Assets/app.png" alt="TermFold folded terminal logo" width="96" height="96" />

Cross-platform desktop CLI and AI terminal workspace built with .NET 10, Avalonia 12, official AtomUI NuGet packages, and a persistent isolated PTY host. Windows, Ubuntu 24.04 x64 and macOS (arm64 and x64) self-contained builds pass real PTY lifecycle regression; the Linux build is also validated inside Arch, Fedora, Debian and AlmaLinux containers. Windows UI acceptance covers 60 scenarios, including failed-process output, host-restart workspace recovery, vector window controls, and workspace-scoped terminal creation. NativeAOT is an opt-in publish mode.

## Run

Requires .NET SDK 10.0.402 and PowerShell 7 (Windows PowerShell is supported on Windows). On Windows run:

```powershell
./scripts/run.ps1
```

On Linux, run the desktop project directly with `dotnet run --project src/TermFold.Desktop/TermFold.Desktop.csproj`. Linux launches bash/sh by default and opens project folders with `xdg-open`; a desktop session with Avalonia's native Linux dependencies is required. On macOS the packaged `.app` bundle behaves the same way and the terminal host uses the login shell. The app groups terminals under project folders, supports side-by-side Shell/AI CLI sessions, and retains output while navigating. Settings, tool presets, project profiles and window layout persist under the platform's local application-data directory.

## Build and publish

```powershell
./scripts/run.ps1 -Release
./scripts/publish.ps1 -Runtime win-x64
./scripts/publish.ps1 -Runtime linux-x64 -SelfContained
./scripts/publish.ps1 -Runtime osx-arm64 -SelfContained
```

Publish output is `artifacts/TermFold-<RID>-<mode>`; the script packages the session host under `host`, third-party notices and AtomUI license. Linux managed assets can be cross-published from Windows, but must be launched and exercised on Linux before release; macOS builds must be produced on macOS. The UI acceptance runner is `./scripts/verify-ui.ps1` and writes evidence under `artifacts/ui-*`.

NativeAOT is opt-in (`-Aot`) and requires the patched .NET 10.0.403 SDK or later; publish on the matching OS (especially Linux, which cannot be cross-AOT-published from Windows):

```powershell
./scripts/publish.ps1 -Runtime win-x64 -Aot
./scripts/publish.ps1 -Runtime linux-x64 -Aot
./scripts/publish.ps1 -Runtime osx-arm64 -Aot
```

Protocol, persisted data and update manifests use source-generated JSON metadata. A Windows NativeAOT diagnostic publish on SDK 10.0.402 passed all 24 UI acceptance scenarios with NuGetAudit disabled for that diagnostic run; Serilog emits IL2104. Production AOT scripts require the patched SDK above. Linux and macOS NativeAOT have not been validated.

## User data and upgrades

TermFold stores settings, projects, tool presets, session history, and window layout in `TermFold` beneath the platform's local application-data directory (`%LOCALAPPDATA%\TermFold` on Windows; typically `~/.local/share/TermFold` on Linux).

On the first launch, when the new location has no `workbench.db`, TermFold copies data from the previous `GroupWorkbench` location, or the older `Workbench` location. SQLite's backup API includes committed WAL data; the old files stay in place as a rollback copy. Existing files in the new location are preserved, and an existing new database takes precedence. If migration is interrupted or fails, TermFold opens the old location and retries on a later launch. Close older app versions before upgrading to avoid two versions writing to separate copies after migration.

Set `TERMFOLD_DATA` to select an explicit data location. The legacy `GROUPWORKBENCH_DATA` variable remains supported; `TERMFOLD_DATA` takes precedence when both are nonempty. Explicit locations are used directly without automatic migration, with an independent host pipe, state file and log under that location. Replay and host diagnostic logging settings take effect when a host starts; they do not reconfigure an already running host. The default data location keeps the legacy `workbench.db` file name and imports existing legacy host metadata, and reports a host/application version mismatch so an idle host can be restarted from the command palette. Since 0.1.0-preview.5 the projects, assemblies and the session host executable are named TermFold, so an upgrade replaces `host\Workbench.SessionHost.exe` with `host\TermFold.SessionHost.exe` and the installer stops the old host first.

## Brand assets

The TermFold mark combines a terminal prompt with a folded upper-right corner. `src/TermFold.Desktop/Assets/app.png` is a transparent 1024 px RGBA image with optical padding. `app.ico` contains transparent 16, 20, 24, 32, 40, 48, 64, 128, and 256 px variants. Neither asset uses a black background or a black outline; keep the transparent margins when embedding the icon.

## Components

- `src/TermFold.Desktop`: Avalonia/AtomUI workspace, terminal views, navigation, settings and dialogs.
- `src/TermFold.Data`: SQLite configuration, environment resolution, executable diagnostics, and read-only Git status.
- `src/TermFold.Sessions`: pipe client and terminal PTY connection adapter.
- `src/TermFold.SessionHost`: separately running PTY/session host; UI restarts do not end live child processes.
- `src/TermFold.Protocol`: versioned JSON-lines management protocol and raw terminal output frames.
- `tests/TermFold.Smoke`: real PTY lifecycle and reconnect regression checks.

Build and run backend smoke tests:

```powershell
dotnet run --project tests/TermFold.Smoke/TermFold.Smoke.csproj
dotnet build tests/TermFold.Smoke/TermFold.Smoke.csproj -c Release -v minimal
```

For deployment, copy the full session host output folder into the desktop output's `host` folder; `scripts/publish.ps1` does this. Host restart restores historical panes, workspace layout, titles, startup directories and launch configuration. A session host started by an older build is switched automatically once it is idle, so the version notice appears at most once instead of on every launch. The sidebar width is draggable and persisted, and shell titles reported through OSC 0/2 appear in the status bar. Background opacity below 100% makes the entire window translucent - title bar, sidebar, splitters, status bar and the terminals share one alpha. The material is requested from DWM rather than the compositor, because the compositor acrylic brush is built from the desktop wallpaper and therefore never contains the windows behind the window: Windows 11 22H2+ gets the same system acrylic/mica Windows Terminal uses, older systems get the Win32 accent acrylic/blur, and the default `transparent` material applies no blur at all, which is Windows Terminal with `useAcrylic = false` - the windows behind stay sharp. Dialogs keep an opaque shell, and every pane carries its tint on the pane frame so the pane header and the gap around the terminal stay readable instead of sitting on the bare desktop. Each terminal has a marker dot in front of its title: click it to cycle through colours (the first entry follows the tool preset) and the choice is stored with the layout. The window chrome keeps a slightly higher alpha than the terminal so the layout keeps a visual hierarchy. Default shortcuts follow Windows Terminal (including Ctrl+Shift+wheel opacity in 1% steps, Ctrl+wheel zoom, Ctrl+Shift+D duplicate, Ctrl+Alt+Left previous pane, Ctrl+Alt+1..8 workspace N, F11/Alt+Enter fullscreen, Ctrl+, settings), and the cursor blink can be turned off in Settings to save about 1% of one core. The default recovery setting (`ask`) keeps historical panes with a restart button; workspace context menus can restart all panes. Settings also offer `auto` and `never`. Running processes and in-memory replay do not survive a host or machine restart. The default exit policy (`graceful`) closes successful exits and preserves failed-process output; `always` and `never` are available. Closing running sessions asks for confirmation. Normal shells load the user's profile. Terminals that emit OSC 7 (PowerShell, bash, zsh, WSL prompts) update the session directory, so restarts and recovery reopen where the shell last was; without OSC 7 the startup directory is kept. If the streaming pipe drops while the host is alive, the pane reconnects automatically and resumes after the last byte it received; when the gap was already evicted from bounded replay, the pane reports the break instead of silently mixing two output streams.

## Workspaces and shortcuts

Workspaces live in the sidebar under each folder; there is no second tab strip, so the terminal area keeps the full height. The sidebar collapses from the status-bar icon or `Ctrl+B`. Its header keeps only two icon actions: search (`Ctrl+F`) and add-folder (`Ctrl+O`); starting a search turns that header row into the filter field, and Enter/Esc restores the icons. Opening a folder stays on `Ctrl+Shift+E` and the folder menu. The title bar shows folder / workspace, and clicking that workspace name (or pressing `F2`) renames it in place. Switching folders restores the selected workspace, pane ratios and focused terminal. Folder context menus open the directory, create a workspace, or remove its application entry while preserving files on disk. The sidebar mirrors that hierarchy: a directory lists each workspace once, and each workspace lists only its own terminals.

A new terminal (`Ctrl+Shift+T` or the command palette) always becomes another pane of the workspace you are in; `Ctrl+Shift+N` or the folder context menu starts a new workspace. Click the pane title button (or press `F2`) to rename that terminal inline with a single underline and no input chrome; `Shift+F2` renames the current workspace. Every command gesture can be rebound in Settings → 自定义快捷键, and only real overrides are stored. Workspaces are renamed from the tab or sidebar context menu, and the new name is persisted. By default the sidebar shows only workspaces; enable “在侧栏工作区下显示终端节点” in settings when you also want terminal rows. Window buttons are vector icons that follow the theme, with a restore glyph while maximized.

- `Ctrl+Tab`: cycle workspaces.
- `Ctrl+Shift+T` / `Ctrl+Shift+N`: new terminal in the current workspace / new workspace.
- `Alt+Shift+Arrow`: resize the closest split along that axis.
- `Ctrl+Alt+Up/Down`: increase/decrease window opacity; `Ctrl+Alt+0` resets it.
- `Ctrl+Alt++/-`: increase/decrease terminal background opacity live; `Ctrl+Alt+Shift+0` restores 100%.
- `Esc`: close a dialog.

## Installers and updates

Current packaged delivery: **0.1.0-preview.6** ([release notes](https://github.com/Barryyue/TermFold/releases/tag/v0.1.0-preview.6)). Current source version: **0.1.0-preview.7**. Final packages live under `artifacts/releases/<version>/packages/`; other build and test directories are not versioned releases. Local delivery notes sit beside the packages; temporary test logs and build outputs are excluded from the cleaned delivery archive. See the [incremental version roadmap](docs/roadmap.md) for planned release contents and the artifact directory convention.

`./scripts/package.ps1 -Runtime win-x64` builds a per-user Inno Setup installer. On Linux, `./scripts/package.ps1 -Runtime linux-x64` builds deb, rpm, pacman (`.pkg.tar.zst`) and tar.gz packages from one publish; on macOS, `./scripts/package.ps1 -Runtime osx-arm64` builds a `.app` bundle inside a `.dmg` plus a portable tar.gz. Self-contained packages include .NET and the session host. `-SkipPublish` packages an existing publish directory. Each package has a SHA256 sidecar.

macOS builds are unsigned, so Gatekeeper asks for confirmation on first launch: right-click the app and choose Open, or run `xattr -dr com.apple.quarantine /Applications/TermFold.app` after dragging it out of the disk image.

Version and update settings select stable or preview (preview builds can switch the channel under Settings → Check for updates). Updates run inside the app: a status bar entry shows the available version, the download window reports progress, speed and remaining time and can be sent to the background, and a downloaded package stays installable after a restart or as "install later". Installing stops the session host, exits, swaps the verified payload into place from an updater copy in the data directory, rolls back if the new build cannot start, and reopens the app. Windows releases also ship a `TermFold-<version>-<runtime>.zip` self-update payload; the Inno Setup package is only needed for the first install and for uninstall. Downloads verify repository, version, size and SHA256. Tag-driven GitHub Actions build every platform and maintain monotonically advancing update channels. See [scripts/RELEASING.md](scripts/RELEASING.md) for the release procedure. WSLg defaults to X11 when available; an explicit `ATOMUI_WINDOWING_PLATFORM` override takes precedence.

## Docs

- [docs/data.md](docs/data.md) — 数据层 API：持久化、配置、环境解析、诊断、只读 Git。
- [docs/competitive-analysis.md](docs/competitive-analysis.md) — 竞品分析：同类产品的功能矩阵、优势提炼、可借鉴清单与路线图。
- [docs/competitive-deep-dive.md](docs/competitive-deep-dive.md) — 深度竞品对比：20 个竞品页面级核验、7 对手对比矩阵、代码锚定的能力盘点，以及定位修正。
- [docs/optimization-backlog.md](docs/optimization-backlog.md) — 优化执行清单：按 ROI 排序的 TF-P0/P1/P2 待办，含代码位置、验收口径、成本与状态列，是当前唯一的执行事实来源。
- [docs/architecture-review.md](docs/architecture-review.md) — 架构、性能与一致性走查结论。
- [docs/ui-walkthrough.md](docs/ui-walkthrough.md) — UI 走查记录与后续优化清单。
- [docs/remediation-plan.md](docs/remediation-plan.md) — 问题清单与整改方案：按 P0–P3 分级，含代码定位、修复方案与验收标准。

Third-party notices and source attribution: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## License

TermFold is free software: you can redistribute it and/or modify it under the terms of the **GNU Lesser General Public License, version 3 or (at your option) any later version** (SPDX: `LGPL-3.0-or-later`).

- [LICENSE](LICENSE) — the GNU Lesser General Public License version 3, including the copyright and warranty notice.
- [COPYING](COPYING) — the GNU General Public License version 3, whose terms the LGPL incorporates.

This program is distributed in the hope that it will be useful, but **without any warranty**; without even the implied warranty of merchantability or fitness for a particular purpose. See the GNU Lesser General Public License for more details.

TermFold links dynamically against LGPL-3.0 AtomUI assemblies, so the LGPL already governs the combined distribution. Redistributing a modified build must follow the LGPL's source-availability and relinking requirements; the notices for those components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
