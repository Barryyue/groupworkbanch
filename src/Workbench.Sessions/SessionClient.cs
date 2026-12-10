using System.Diagnostics;
using System.IO.Pipes;
using Porta.Pty;
using Workbench.Protocol;

namespace Workbench.Sessions;

public sealed record SessionClientOptions
{
    public string PipeName { get; init; } = Wire.DefaultPipeName;
    public string? HostExecutablePath { get; init; }
    public string LogPath { get; init; } = Wire.DefaultLogPath;
    public string? StatePath { get; init; }
    public bool ReplayEnabled { get; init; } = true;
    public bool LogEnabled { get; init; } = true;
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(20);
}

public sealed class SessionException(string message) : IOException(message);

/// <summary>Management calls use independent short pipes; AttachAsync creates an independently owned streaming connection.</summary>
public sealed class SessionClient : IDisposable
{
    private readonly SessionClientOptions _options;
    private readonly SemaphoreSlim _startup = new(1);
    private bool _disposed;
    public int? HostProcessId { get; private set; }
    public SessionClient(SessionClientOptions? options = null) => _options = options ?? new();

    public async Task EnsureHostAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _startup.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await ProbeAsync(cancellationToken).ConfigureAwait(false)) return;
            var executable = _options.HostExecutablePath ?? Path.Combine(AppContext.BaseDirectory, "host",
                OperatingSystem.IsWindows() ? "Workbench.SessionHost.exe" : "Workbench.SessionHost");
            executable = Path.GetFullPath(executable);
            if (!File.Exists(executable)) throw new FileNotFoundException("Session host executable was not found. Copy the complete host build into the app's host directory, or set HostExecutablePath.", executable);
            var start = new ProcessStartInfo
            {
                FileName = executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "dotnet" : executable,
                WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false, CreateNoWindow = true
            };
            if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add(executable);
            start.ArgumentList.Add("--pipe"); start.ArgumentList.Add(_options.PipeName);
            start.ArgumentList.Add("--log"); start.ArgumentList.Add(_options.LogPath);
            start.ArgumentList.Add("--state"); start.ArgumentList.Add(_options.StatePath ?? Wire.DefaultStatePath(_options.PipeName));
            start.ArgumentList.Add("--replay-enabled"); start.ArgumentList.Add(_options.ReplayEnabled.ToString());
            start.ArgumentList.Add("--log-enabled"); start.ArgumentList.Add(_options.LogEnabled.ToString());
            using var process = Process.Start(start) ?? throw new IOException("Host process did not start");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.StartupTimeout);
            try
            {
                while (!await ProbeAsync(timeout.Token).ConfigureAwait(false))
                    await Task.Delay(75, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Session host did not become ready. See log: {_options.LogPath}");
            }
        }
        finally { _startup.Release(); }
    }

    private async Task<bool> ProbeAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(250));
            var info = await RequestAsync<HostInfo>("ping", null, timeout.Token).ConfigureAwait(false);
            if (info.ProtocolVersion != Wire.ProtocolVersion) throw new SessionException($"Unsupported host protocol {info.ProtocolVersion}");
            HostProcessId = info.ProcessId;
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
        catch (TimeoutException) { return false; }
        catch (IOException ex) when (ex is not SessionException && !cancellationToken.IsCancellationRequested) { return false; }
    }

    public Task<HostInfo> GetHostInfoAsync(CancellationToken cancellationToken = default) => RequestAsync<HostInfo>("ping", null, cancellationToken);

    /// <summary>Does not start a host. Saves history, stops PTYs and waits for the existing process to exit.</summary>
    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        if (!await ProbeAsync(cancellationToken).ConfigureAwait(false)) return;
        var info = await GetHostInfoAsync(cancellationToken).ConfigureAwait(false);
        using var process = Process.GetProcessById(info.ProcessId);
        await RequestAsync<bool>("shutdown", null, cancellationToken).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.RequestTimeout);
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        HostProcessId = null;
    }

    public async Task<IReadOnlyList<SessionInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        await RequestAsync<SessionInfo[]>("list", null, cancellationToken).ConfigureAwait(false);
    public Task<SessionInfo> CreateAsync(LaunchSpec spec, CancellationToken cancellationToken = default) => RequestAsync<SessionInfo>("create", spec, cancellationToken);
    public Task<SessionInfo> StopAsync(string id, CancellationToken cancellationToken = default) => RequestAsync<SessionInfo>("stop", new SessionId(id), cancellationToken);
    public Task<SessionInfo> RestartAsync(string id, CancellationToken cancellationToken = default) => RequestAsync<SessionInfo>("restart", new SessionId(id), cancellationToken);
    public Task<SessionInfo> RenameAsync(string id, string name, CancellationToken cancellationToken = default) => RequestAsync<SessionInfo>("rename", new RenameRequest(id, name), cancellationToken);
    public Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default) => RequestAsync<bool>("delete", new SessionId(id), cancellationToken);

    public async Task<IPtyConnection> AttachAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        // Closing a previous pipe and the server observing EOF are concurrent. Absorb that small detach race.
        for (var attempt = 0; ; attempt++)
        {
            try { return await AttachCoreAsync(sessionId, cancellationToken).ConfigureAwait(false); }
            catch (SessionException ex) when (attempt < 20 && ex.Message == "Session already has an attached client")
            { await Task.Delay(25, cancellationToken).ConfigureAwait(false); }
        }
    }

    private async Task<IPtyConnection> AttachCoreAsync(string sessionId, CancellationToken cancellationToken)
    {
        var transport = await OpenAttachmentAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return new PipePtyConnection(transport, _options.RequestTimeout, token => OpenAttachmentAsync(sessionId, token));
    }

    private async Task<AttachmentTransport> OpenAttachmentAsync(string sessionId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var pipe = NewPipe();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.RequestTimeout);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            var reader = Wire.Reader(pipe);
            var writer = Wire.Writer(pipe);
            var id = Guid.NewGuid().ToString("N");
            await Wire.WriteAsync(writer, Message.Create(id, "attach", new SessionId(sessionId)), timeout.Token).ConfigureAwait(false);
            var reply = await Wire.ReadAsync(reader, timeout.Token).ConfigureAwait(false) ?? throw new EndOfStreamException("Host disconnected during attach");
            CheckReply(reply, id);
            return new AttachmentTransport(pipe, reader, writer, reply.Get<AttachResult>());
        }
        catch { pipe.Dispose(); throw; }
    }

    private NamedPipeClientStream NewPipe() => new(".", _options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    private async Task<T> RequestAsync<T>(string action, object? payload, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.RequestTimeout);
        using var pipe = NewPipe();
        await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
        using var reader = Wire.Reader(pipe);
        using var writer = Wire.Writer(pipe);
        var id = Guid.NewGuid().ToString("N");
        await Wire.WriteAsync(writer, Message.Create(id, action, payload), timeout.Token).ConfigureAwait(false);
        var reply = await Wire.ReadAsync(reader, timeout.Token).ConfigureAwait(false) ?? throw new EndOfStreamException("Host disconnected before responding");
        CheckReply(reply, id);
        return reply.Get<T>();
    }

    internal static void CheckReply(Message reply, string id)
    {
        if (reply.Id != id) throw new InvalidDataException("Response id does not match request");
        if (reply.Action == "error") throw new SessionException(reply.Error ?? "Host request failed");
        if (reply.Action != "ok") throw new InvalidDataException($"Unexpected response '{reply.Action}'");
    }

    // Attachments own their own lifetime; disposing this management object never kills sessions or attachments.
    public void Dispose() => _disposed = true;
}
