# Workbench session integration

Target framework: .NET 10. Porta.Pty is pinned to 2.2.4. Protocol and session libraries do not depend on the UI or terminal-control projects.

```csharp
using Porta.Pty;
using Workbench.Protocol;
using Workbench.Sessions;

using var client = new SessionClient();
await client.EnsureHostAsync();
var sessions = await client.ListAsync();
var session = await client.CreateAsync(new LaunchSpec
{
    Name = "PowerShell",
    ProjectId = "my-project",
    Executable = "powershell.exe",
    Arguments = new[] { "-NoLogo" },
    WorkingDirectory = projectDirectory,
    Environment = new Dictionary<string, string> { ["MY_VARIABLE"] = "value" }
});
IPtyConnection connection = await client.AttachAsync(session.Id);
terminalControl.AttachConnection(connection);

// Switch/close a terminal tab. The background session keeps running.
terminalControl.DetachConnection();
connection.Dispose();

// Reconnect into a fresh terminal buffer; the entire bounded suffix is replayed.
connection = await client.AttachAsync(session.Id);
terminalControl.AttachConnection(connection);

await client.RenameAsync(session.Id, "Build");
await client.StopAsync(session.Id); // Explicitly terminate the PTY and its process tree.
// After restart, dispose the old attachment and attach again to obtain the new process.
session = await client.RestartAsync(session.Id);
```

`SessionInfo` includes `Id`, `Name`, `ProjectId`, `Executable`, `Arguments`, `WorkingDirectory`, `Pid`, `State` (`running` or `exited`), nullable `ExitCode`, `ExitSignal`, `Columns`, `Rows`, `CreatedAt`, and `Launch`. `LaunchSpec` uses init properties; default initial terminal size is 120 columns by 32 rows. Argument arrays must contain actual arguments without shell quoting. Environment entries override inherited variables; an empty value removes the inherited entry, following Porta.Pty. Commands are executed directly, so shell operations require explicitly launching a shell with its command argument.

`AttachAsync` returns `IPtyConnection`, whose resize, input, exit status/event, cancellation-aware reading, and explicit kill operations cross the streaming pipe. It can be cast to `PipePtyConnection` for `ResizeAsync`, `SessionId`, `ReplayStart`, `ReplayEnd`, and `ConnectionError`. `ReaderStream` supports one active consumer and cancellation without consuming bytes. `Dispose` closes the attachment only. Transport loss does not create a fake process exit: use `ConnectionError`, refresh host status, and reattach.

One session permits one attached pipe. Immediate detach/reattach absorbs the server's short EOF-observation race; a genuinely simultaneous second attachment reports a `SessionException`. Reattach always replays the bounded raw suffix, so attach it to a fresh/reset terminal display. Reattaching the same connection to another terminal view instead can use the terminal library's cancellable-reader handover support.

## Deployment

Build the independent host and copy **its complete output directory**, including `.deps.json`, `.runtimeconfig.json`, Porta.Pty, and native ConPTY assets, under the UI output's `host` directory. The default path is:

```
AppContext.BaseDirectory/host/Workbench.SessionHost.exe
```

The library only references `Workbench.Protocol` and Porta.Pty; a reference to the host project is unnecessary. Tests/development may set `SessionClientOptions.HostExecutablePath` to the host executable or managed `.dll`. `PipeName`, `LogPath`, `StatePath`, `StartupTimeout`, and `RequestTimeout` are configurable. `EnsureHostAsync` probes readiness and starts a single mutex-protected host when necessary; its process is independent of the GUI. All named pipes use `CurrentUserOnly`.

The default log is `%LOCALAPPDATA%/Workbench/logs/session-host.log` (bounded to approximately 4 MiB). Logs include launch/failure/exit lifecycle data but never session input/output or environment values. Session metadata and exact launch specs are atomically saved under `%LOCALAPPDATA%/Workbench/sessions-<pipe-hash>.json` and refreshed periodically plus after management mutations. A GUI crash/close leaves PTYs and their replay in the existing host. A host restart restores metadata as `State=exited`, `Pid=0` (unknown prior exit uses `-1`); call `RestartAsync` before attaching such historical entries. PTYs and replay themselves are host-memory resources and do not survive host termination.

## Ordering and bounds

The host owns exactly one async PTY reader per session. Retaining replay, publishing live frames, and subscribing with a snapshot all use the same session lock. Output frames have monotonic byte offsets and base64 raw data, preserving split UTF-8 and escape sequences. The client verifies offsets and reports any discontinuity. Each session retains at most 1 MiB of raw output; a truncated suffix can begin mid-character or mid-escape sequence. The snapshot is coalesced into one frame. Live subscriber/client queues have at most 2048 frames; a slow client is disconnected rather than blocking the PTY reader or silently dropping bytes. Reattach recovers the retained suffix. Exit is published only after output EOF and native process reaping. Native process/job/pipe handles are released after exit while replay and metadata remain.

Requests are UTF-8 JSON lines with request ids, action, payload, and explicit error responses. Control calls use independent short-lived pipes; an attachment uses one duplex pipe, serialized writes, and one receive loop that dispatches replies independently of output consumption. Input writes are serialized and chunked; concurrent replies correlate by id. Input and resize acknowledgements report actual host completion. Protocol lines and input sizes are bounded. Each attach request owns its own cancellation/lifetime; cancellation during `AttachAsync` only cancels establishment.

## Verification

```powershell
dotnet build src/Workbench.SessionHost/Workbench.SessionHost.csproj
dotnet build src/Workbench.Sessions/Workbench.Sessions.csproj
dotnet run --project tests/Workbench.Smoke/Workbench.Smoke.csproj
# Optional custom host executable path:
dotnet run --project tests/Workbench.Smoke/Workbench.Smoke.csproj -- D:\path\Workbench.SessionHost.exe
```

The smoke runner uses a dedicated random pipe, temporary log/state files, a real PTY child, and cleans up its host processes. It checks exact argv including empty/quoted/Unicode values, cwd and env, interactive input, actual console dimensions, host errors, concurrent management/resize requests, canceled idle reads, live detach/reattach sequence ordering, immediate repeated byte-for-byte replay, parallel input, final output before exit, exit events/codes, restart/stop, over-limit bounded replay, and saved launches after host restart.
