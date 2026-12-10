# GroupWorkbench

Cross-platform desktop CLI and AI terminal workspace built with .NET 10, Avalonia 12, AtomUI, and a persistent isolated PTY host. Windows and Linux x64 managed deployment targets are configured; Linux runtime validation remains outstanding. NativeAOT is an opt-in publish mode.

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

Publish output is `artifacts/Workbench-<RID>-<mode>`; the script packages the session host under `host`, third-party notices and AtomUI license. Linux managed assets can be cross-published from Windows, but must be launched and exercised on Linux before release. The UI acceptance runner is `./scripts/verify-ui.ps1` and writes evidence under `artifacts/ui-*`.

NativeAOT is opt-in (`-Aot`) and requires the patched .NET 10.0.403 SDK or later; publish on the matching OS (especially Linux, which cannot be cross-AOT-published from Windows):

```powershell
./scripts/publish.ps1 -Runtime win-x64 -Aot
./scripts/publish.ps1 -Runtime linux-x64 -Aot
```

NativeAOT output is not release-validated yet: protocol JSON reflection paths and the Avalonia/AtomUI/terminal dependency graph need AOT-warning cleanup plus publish-and-run smoke tests on each OS.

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

Third-party notices and source attribution: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
