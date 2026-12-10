using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using Porta.Pty;
using Workbench.Protocol;

namespace Workbench.SessionHost;

internal static class Program
{
    // Keep mutex ownership on this OS thread for the complete host lifetime (async continuations may move threads).
    public static int Main(string[] args)
    {
        string Option(string key, string fallback) { var i = Array.IndexOf(args, key); return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback; }
        var pipe = Option("--pipe", Wire.DefaultPipeName);
        var logEnabled = !bool.TryParse(Option("--log-enabled", "true"), out var parsedLogEnabled) || parsedLogEnabled;
        var log = new HostLog(Option("--log", Wire.DefaultLogPath), logEnabled);
        if (!int.TryParse(Option("--replay-bytes", "1048576"), out var replay) || replay is < 0 or > 1048576)
        {
            log.Write("invalid --replay-bytes; expected 0..1048576");
            return 2;
        }
        if (!bool.TryParse(Option("--replay-enabled", "true"), out var replayEnabled))
        {
            log.Write("invalid --replay-enabled; expected true or false");
            return 2;
        }
        if (!replayEnabled) replay = 0;        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pipe)));
        using var mutex = new Mutex(true, "Workbench.SessionHost." + hash, out var owned);
        if (!owned) return 0;
        try
        {
            log.Write($"host starting pid={System.Environment.ProcessId} pipe={pipe} replay={replay}");
            var state = Option("--state", Wire.DefaultStatePath(pipe));
            new Server(pipe, replay, log, state).RunAsync().GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex) { log.Write(ex.ToString()); return 1; }
        finally { mutex.ReleaseMutex(); }
    }
}

internal sealed class HostLog(string path, bool enabled = true)
{
    private readonly object _gate = new();
    public void Write(string message)
    {
        if (!enabled) return;
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                // Bound diagnostics independently of session replay. Never log input, output or environment values.
                if (File.Exists(path) && new FileInfo(path).Length > 4 * 1024 * 1024) File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{System.Environment.NewLine}");
            }
        }
        catch (IOException) { }
    }
}

internal sealed class Server(string pipeName, int replayLimit, HostLog log, string statePath)
{
    private readonly ConcurrentDictionary<string, HostedSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SessionInfo> _history = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _management = new(1);
    private readonly object _stateGate = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<string, byte> _restarting = new(StringComparer.Ordinal);
    private long _revision;
    private long _savedRevision;
    private void MarkDirty() => Interlocked.Increment(ref _revision);

    private SessionInfo[] Snapshot() => _sessions.Values.Select(s => s.Info)
        .Concat(_history.Values.Where(s => !_sessions.ContainsKey(s.Id))).OrderBy(s => s.CreatedAt).ToArray();
    private void LoadState()
    {
        try
        {
            if (!File.Exists(statePath)) return;
            foreach (var info in System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(statePath), ProtocolJsonContext.TypeInfo<List<SessionInfo>>()) ?? [])
            {
                // Older builds persisted the full inherited environment. Drop entries that still match
                // this process so tokens/PATH from an old state file do not survive an upgrade.
                var processEnvironment = System.Environment.GetEnvironmentVariables();
                var kept = info.Launch.Environment
                    .Where(pair => !(processEnvironment[pair.Key] is string inherited && inherited == pair.Value))
                    .ToDictionary(pair => pair.Key, pair => pair.Value);
                _history[info.Id] = info with
                {
                    State = "exited", Pid = 0, ExitCode = info.ExitCode ?? -1, RestoredFromState = true,
                    Launch = info.Launch with { Environment = kept }
                };
            }
        }catch (Exception ex) { log.Write($"state load: {ex.Message}"); }
    }
    private void SaveState()
    {
        try
        {
            lock (_stateGate)
            {
                var revision = Interlocked.Read(ref _revision);
                if (revision == _savedRevision) return;
                var target = Path.GetFullPath(statePath);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target + ".tmp", System.Text.Json.JsonSerializer.Serialize(Snapshot().ToList(), ProtocolJsonContext.TypeInfo<List<SessionInfo>>()));
                File.Move(target + ".tmp", target, overwrite: true);
                _savedRevision = revision;
            }
        }
        catch (Exception ex) { log.Write($"state save: {ex.Message}"); }
    }

    public async Task RunAsync()
    {
        LoadState();
        var persistence = Task.Run(async () =>
        {
            try { while (true) { await Task.Delay(500, _stopping.Token); SaveState(); } }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { }
        });
        try
        {
            while (!_stopping.IsCancellationRequested)
            {
                var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try { await pipe.WaitForConnectionAsync(_stopping.Token); }
                catch { pipe.Dispose(); throw; }
                _ = ServeAsync(pipe);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { }
        finally { _stopping.Cancel(); await persistence; SaveState(); }
    }

    private HostedSession Get(string id) => _sessions.TryGetValue(id, out var session) ? session : throw new KeyNotFoundException($"Session '{id}' does not exist");

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
        using (var reader = Wire.Reader(pipe))
        using (var writer = Wire.Writer(pipe))
        using (var writeGate = new SemaphoreSlim(1))
        {
            async Task Send(Message message, CancellationToken ct = default)
            {
                await writeGate.WaitAsync(ct);
                try { await Wire.WriteAsync(writer, message, ct); }
                finally { writeGate.Release(); }
            }
            try
            {
                while (await Wire.ReadAsync(reader, default) is { } request)
                {
                    try
                    {
                        if (string.IsNullOrEmpty(request.Id)) throw new InvalidDataException("Requests require an id");
                        if (request.Action == "attach")
                        {
                            var attachId = request.Get<SessionId>().Id;
                            if (_restarting.ContainsKey(attachId)) throw new InvalidOperationException("Session is restarting; retry shortly");
                            var session = Get(attachId);
                            var (result, subscription) = session.Attach();
                            try
                            {
                                await Send(Message.Create(request.Id, "ok", result));
                                await ServeAttachedAsync(reader, Send, session, subscription);
                            }
                            finally { session.Detach(subscription); }
                            return;
                        }
                        var resultObject = await ControlAsync(request);
                        await Send(Message.Create(request.Id, "ok", resultObject));
                        if (request.Action == "shutdown") { _stopping.Cancel(); return; }
                    }
                    catch (Exception ex)
                    {
                        log.Write($"request action={request.Action}: {ex.GetType().Name}: {ex.Message}");
                        await Send(Message.Create(request.Id, "error", error: ex.Message));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
            catch (Exception ex) { log.Write($"connection: {ex}"); }
        }
    }

    private async Task ServeAttachedAsync(StreamReader reader, Func<Message, CancellationToken, Task> send, HostedSession session, Subscription subscription)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(subscription.Closed.Token);
        var ct = ended.Token;
        var output = Task.Run(async () =>
        {
            try { await foreach (var item in subscription.Reader.ReadAllAsync(ct)) await send(item, ct); }
            finally { ended.Cancel(); }
        });
        try
        {
            while (await Wire.ReadAsync(reader, ct) is { } request)
            {
                try
                {
                    if (string.IsNullOrEmpty(request.Id)) throw new InvalidDataException("Requests require an id");
                    switch (request.Action)
                    {
                        case "input": await session.InputAsync(request.Get<InputRequest>().Data, ct); break;
                        case "resize": var size = request.Get<ResizeRequest>(); session.Resize(size.Columns, size.Rows); break;
                        case "stop": await session.StopAsync(); break;
                        default: throw new InvalidOperationException($"Unknown attached action '{request.Action}'");
                    }
                    await send(Message.Create(request.Id, "ok"), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await send(Message.Create(request.Id, "error", error: ex.Message), ct);
                }
            }
        }
        finally
        {
            ended.Cancel();
            try { await output; } catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    private async Task<object?> ControlAsync(Message request)
    {
        if (request.Action == "ping") return new HostInfo(System.Environment.ProcessId, Wire.ProtocolVersion, System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly)?.InformationalVersion?.Split('+' )[0]);
        if (request.Action == "list") return Snapshot();
        await _management.WaitAsync();
        try
        {
            if (_stopping.IsCancellationRequested) throw new InvalidOperationException("Host is stopping");
            switch (request.Action)
            {
                case "shutdown":
                    SaveState();
                    foreach (var session in _sessions.Values) await session.ReleaseAsync();
                    MarkDirty();
                    SaveState();
                    return true;
                case "create":
                {
                    var spec = Validate(request.Get<LaunchSpec>());
                    if (_sessions.ContainsKey(spec.Id!) || _history.ContainsKey(spec.Id!)) throw new InvalidOperationException($"Session '{spec.Id}' already exists");
                    var session = await SpawnAsync(spec);
                    _sessions[spec.Id!] = session;
                    return session.Info;
                }
                case "stop":
                {
                    var id = request.Get<SessionId>().Id;
                    if (_sessions.TryGetValue(id, out var session)) { await session.StopAsync(); return session.Info; }
                    return _history.TryGetValue(id, out var historic) ? historic : throw new KeyNotFoundException($"Session '{id}' does not exist");
                }
                case "delete":
                {
                    var id = request.Get<SessionId>().Id;
                    if (_restarting.ContainsKey(id)) throw new InvalidOperationException("Session is restarting; retry shortly");
                    if (_sessions.TryGetValue(id, out var old))
                    {
                        if (old.Info.State == "running") throw new InvalidOperationException("A running session cannot be deleted.");
                        await old.ReleaseAsync();
                        _sessions.TryRemove(id, out _);
                    }
                    _history.TryRemove(id, out _);
                    return true;
                }
                case "rename":
                {
                    var rename = request.Get<RenameRequest>();
                    ArgumentException.ThrowIfNullOrWhiteSpace(rename.Name);
                    if (_sessions.TryGetValue(rename.Id, out var active)) return active.Rename(rename.Name);
                    if (!_history.TryGetValue(rename.Id, out var historic)) throw new KeyNotFoundException($"Session '{rename.Id}' does not exist");
                    return _history[rename.Id] = historic with { Name = rename.Name, Launch = historic.Launch with { Name = rename.Name } };
                }
                case "restart":
                {
                    var id = request.Get<SessionId>().Id;
                    _restarting[id] = 0;
                    try
                    {
                        _sessions.TryGetValue(id, out var old);
                        var spec = old?.Info.Launch ?? (_history.TryGetValue(id, out var historic) ? historic.Launch : throw new KeyNotFoundException($"Session '{id}' does not exist"));
                        if (old is not null) await old.StopAsync();
                        var replacement = await SpawnAsync(Validate(spec));
                        _sessions[id] = replacement;
                        _history.TryRemove(id, out _);
                        if (old is not null) await old.ReleaseAsync();
                        return replacement.Info;
                    }
                    finally { _restarting.TryRemove(id, out _); }
                }
                default: throw new InvalidOperationException($"Unknown action '{request.Action}'");
            }
        }
        finally { MarkDirty(); SaveState(); _management.Release(); }
    }

    private async Task<HostedSession> SpawnAsync(LaunchSpec spec)
    {
        // Unix fork succeeds before exec reports a missing program. Resolve and check before creating a PTY
        // so create/restart return an error rather than a misleading successful session.
        var executable = OperatingSystem.IsWindows() ? spec.Executable : ResolveUnixExecutable(spec);
        // Porta.Pty's spawn executes native setup synchronously. Keep it off the accept/read continuation.
        var pty = await Task.Run(() => PtyProvider.SpawnAsync(new PtyOptions
        {
            App = executable, CommandLine = spec.Arguments.ToArray(), Cwd = spec.WorkingDirectory,
            Environment = new Dictionary<string, string>(spec.Environment, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal),
            Cols = spec.Columns, Rows = spec.Rows, Name = "xterm-256color", UseAsyncIo = true, VerbatimCommandLine = false
        }, default));
        log.Write($"created {spec.Id} pid={pty.Pid} executable={spec.Executable}");
        return new HostedSession(spec, pty, replayLimit, log, MarkDirty);
    }

    private static string ResolveUnixExecutable(LaunchSpec spec)
    {
        if (OperatingSystem.IsWindows()) return spec.Executable;
        var cwd = Path.GetFullPath(spec.WorkingDirectory);
        var hasSeparator = spec.Executable.Contains('/');
        // An explicit empty PATH is meaningful: its empty entry searches the child's working directory.
        // Missing PATH inherits the host, as do the other unspecified environment variables in Porta.Pty.
        var path = spec.Environment.TryGetValue("PATH", out var suppliedPath)
            ? suppliedPath : System.Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin";
        var candidates = hasSeparator
            ? new[] { Path.GetFullPath(spec.Executable, cwd) }
            : path.Split(':').Select(entry => Path.GetFullPath(Path.Combine(entry, spec.Executable), cwd));
        string? denied = null;
        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate)) continue;
            var mode = File.GetUnixFileMode(candidate);
            if ((mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0)
                return candidate;
            denied ??= candidate;
        }
        if (denied is not null) throw new UnauthorizedAccessException($"Executable '{denied}' has no execute permission.");
        throw new FileNotFoundException($"Executable '{spec.Executable}' was not found in the launch working directory or PATH.", spec.Executable);
    }

    private static LaunchSpec Validate(LaunchSpec spec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Executable);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkingDirectory);
        if (!Directory.Exists(spec.WorkingDirectory)) throw new DirectoryNotFoundException($"Working directory '{spec.WorkingDirectory}' does not exist");
        HostedSession.ValidateSize(spec.Columns, spec.Rows);
        if (spec.Arguments is null || spec.Environment is null) throw new ArgumentException("Arguments and Environment must be supplied");
        if (spec.Arguments.Any(a => a is null || a.Contains('\0')) || spec.Executable.Contains('\0')) throw new ArgumentException("Arguments/executable contain null characters");
        if (spec.Environment.Any(e => string.IsNullOrEmpty(e.Key) || e.Key.Contains('=') || e.Key.Contains('\0') || e.Value is null || e.Value.Contains('\0')))
            throw new ArgumentException("Invalid environment entry");
        return spec with { Id = string.IsNullOrWhiteSpace(spec.Id) ? Guid.NewGuid().ToString("N") : spec.Id, WorkingDirectory = Path.GetFullPath(spec.WorkingDirectory) };
    }
}
