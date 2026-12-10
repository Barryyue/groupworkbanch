# TermFold

<img src="src/Workbench.Desktop/Assets/app.png" alt="TermFold folded terminal logo" width="96" height="96" />

Cross-platform desktop CLI and AI terminal workspace built with .NET 10, Avalonia 12, official AtomUI NuGet packages, and a persistent isolated PTY host. Windows and Ubuntu 24.04 x64 self-contained builds pass real PTY lifecycle regression. Windows UI acceptance covers 24 scenarios. NativeAOT is an opt-in publish mode.

## Run

Requires .NET SDK 10.0.402 and PowerShell 7 (Windows PowerShell is supported on Windows). On Windows run:

```powershell
./scripts/run.ps1
```

On Linux, run the desktop project directly with `dotnet run --project src/Workbench.Desktop/Workbench.Desktop.csproj`. Linux launches bash/sh by default and opens project folders with `xdg-open`; a desktop session with Avalonia's native Linux dependencies is required. The app groups terminals under project folders, supports side-by-side Shell/AI CLI sessions, and retains output while navigating. Settings, tool presets, project profiles and window layout persist under the platform's local application-data directory.

## Build and publish

```powershell
./scripts/run.ps1 -Release
./scripts/publish.ps1 -Runtime win-x64
./scripts/publish.ps1 -Runtime linux-x64 -SelfContained
```

Publish output is `artifacts/TermFold-<RID>-<mode>`; the script packages the session host under `host`, third-party notices and AtomUI license. Linux managed assets can be cross-published from Windows, but must be launched and exercised on Linux before release. The UI acceptance runner is `./scripts/verify-ui.ps1` and writes evidence under `artifacts/ui-*`.

NativeAOT is opt-in (`-Aot`) and requires the patched .NET 10.0.403 SDK or later; publish on the matching OS (especially Linux, which cannot be cross-AOT-published from Windows):

```powershell
./scripts/publish.ps1 -Runtime win-x64 -Aot
./scripts/publish.ps1 -Runtime linux-x64 -Aot
```

Protocol, persisted data and update manifests use source-generated JSON metadata. A Windows NativeAOT diagnostic publish on SDK 10.0.402 passed all 24 UI acceptance scenarios with NuGetAudit disabled for that diagnostic run; Serilog emits IL2104. Production AOT scripts require the patched SDK above. Linux NativeAOT has not been validated.

## User data and upgrades

TermFold stores settings, projects, tool presets, session history, and window layout in `TermFold` beneath the platform's local application-data directory (`%LOCALAPPDATA%\TermFold` on Windows; typically `~/.local/share/TermFold` on Linux).

On the first launch, when the new location has no `workbench.db`, TermFold copies data from the previous `GroupWorkbench` location, or the older `Workbench` location. SQLite's backup API includes committed WAL data; the old files stay in place as a rollback copy. Existing files in the new location are preserved, and an existing new database takes precedence. If migration is interrupted or fails, TermFold opens the old location and retries on a later launch. Close older app versions before upgrading to avoid two versions writing to separate copies after migration.

Set `TERMFOLD_DATA` to select an explicit data location. The legacy `GROUPWORKBENCH_DATA` variable remains supported; `TERMFOLD_DATA` takes precedence when both are nonempty. Explicit locations are used directly without automatic migration. Existing project paths, namespace names, database names, and protocol identities are retained for compatibility.

## Brand assets

The TermFold mark combines a terminal prompt with a folded upper-right corner. `src/Workbench.Desktop/Assets/app.png` is a transparent 1024 px RGBA image with optical padding. `app.ico` contains transparent 16, 20, 24, 32, 40, 48, 64, 128, and 256 px variants. Neither asset uses a black background or a black outline; keep the transparent margins when embedding the icon.

## Components

- `src/Workbench.Desktop`: Avalonia/AtomUI workspace, terminal views, navigation, settings and dialogs.
- `src/Workbench.Data`: SQLite configuration, environment resolution, executable diagnostics, and read-only Git status.
- `src/Workbench.Sessions`: pipe client and terminal PTY connection adapter.
- `src/Workbench.SessionHost`: separately running PTY/session host; UI restarts do not end live child processes.
- `src/Workbench.Protocol`: versioned JSON-lines management protocol and raw terminal output frames.
- `tests/Workbench.Smoke`: real PTY lifecycle and reconnect regression checks.

Build and run backend smoke tests:

```powershell
dotnet run --project tests/Workbench.Smoke/Workbench.Smoke.csproj
dotnet build tests/Workbench.Smoke/Workbench.Smoke.csproj -c Release -v minimal
```

For deployment, copy the full session host output folder into the desktop output's `host` folder; `scripts/publish.ps1` does this. Host restart preserves historical session metadata and launch configuration; exited historical sessions must be explicitly restarted before attaching a terminal.

## Workspaces and shortcuts

Each top tab is a workspace with its own terminal split tree. Switching folders restores the selected workspace, pane ratios and focused terminal. Folder context menus open the directory, create a workspace, or remove its application entry while preserving files on disk.

- `Ctrl+Tab`: cycle workspaces.
- `Alt+Shift+Arrow`: resize the closest split along that axis.
- `Ctrl+Alt+Up/Down`: increase/decrease window opacity; `Ctrl+Alt+0` resets it.
- `Esc`: close a dialog.

## Installers and updates

Current delivery: **0.1.0-preview.1**. Final packages live under `artifacts/releases/<version>/packages/`; other build and test directories are not versioned releases. Local delivery notes sit beside the packages; temporary test logs and build outputs are excluded from the cleaned delivery archive. See the [incremental version roadmap](docs/roadmap.md) for planned release contents and the artifact directory convention.

`./scripts/package.ps1 -Runtime win-x64` builds a per-user Inno Setup installer. On Linux, `./scripts/package.ps1 -Runtime linux-x64` builds deb and tar.gz packages. Self-contained packages include .NET and the session host. `-SkipPublish` packages an existing publish directory. Each package has a SHA256 sidecar.

Version and update settings select stable or preview; downloads verify repository, version, size and SHA256 before asking to open an installer. Tag-driven GitHub Actions build both platforms and maintain monotonically advancing update channels. See [scripts/RELEASING.md](scripts/RELEASING.md) for the release procedure. WSLg defaults to X11 when available; an explicit `ATOMUI_WINDOWING_PLATFORM` override takes precedence.

## Docs

- [docs/data.md](docs/data.md) — 数据层 API：持久化、配置、环境解析、诊断、只读 Git。
- [docs/competitive-analysis.md](docs/competitive-analysis.md) — 竞品分析：同类产品的功能矩阵、优势提炼、可借鉴清单与路线图。
- [docs/remediation-plan.md](docs/remediation-plan.md) — 问题清单与整改方案：按 P0–P3 分级，含代码定位、修复方案与验收标准。

Third-party notices and source attribution: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
