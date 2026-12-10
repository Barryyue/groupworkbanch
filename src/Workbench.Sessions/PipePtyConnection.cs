using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Porta.Pty;
using Workbench.Protocol;

namespace Workbench.Sessions;

/// <summary>Disposing detaches only. Kill/Stop are explicit management actions. One instance is one attachment.</summary>
public sealed class PipePtyConnection : IPtyConnection
{
    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeGate = new(1);
    private readonly CancellationTokenSource _closed = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<Message>> _pending = new();
    private readonly Channel<byte[]> _output = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(2048)
    { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly TaskCompletionSource<ExitFrame> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TimeSpan _requestTimeout;
    private long _expectedOffset;
    private int _disposed;
    private readonly Task _receive;
    public string SessionId { get; }
    public long ReplayStart { get; }
    public long ReplayEnd { get; }
    public Exception? ConnectionError { get; private set; }
    public int Pid { get; }
    public bool SupportsCancellableRead => true;
    public Stream ReaderStream { get; }
    public Stream WriterStream { get; }
    public bool HasExited => _exit.Task.IsCompletedSuccessfully;
    public int ExitCode => HasExited ? _exit.Task.Result.ExitCode : throw new InvalidOperationException("Session has not exited");
    public int ExitSignal => HasExited ? _exit.Task.Result.ExitSignal : 0;
    public event EventHandler<PtyExitedEventArgs>? ProcessExited;

    internal PipePtyConnection(NamedPipeClientStream pipe, StreamReader reader, StreamWriter writer, AttachResult attach, TimeSpan timeout)
    {
        _pipe = pipe; _reader = reader; _writer = writer; _requestTimeout = timeout;
        SessionId = attach.Session.Id; Pid = attach.Session.Pid;
        ReplayStart = attach.ReplayStart; ReplayEnd = attach.ReplayEnd; _expectedOffset = ReplayStart;
        ReaderStream = new ChannelReadStream(_output.Reader);
        WriterStream = new InputStream(this);
        _receive = Task.Run(ReceiveAsync);
    }

    // Porta.Pty 2.2.4 exposes the event type but its constructors are internal. UnsafeAccessor invokes
    // that exact constructor without reflection or uninitialized objects, and preserves exit signal too.
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern PtyExitedEventArgs CreateExitedArgs(int exitCode, int exitSignal);

    private async Task ReceiveAsync()
    {
        Exception? failure = null;
        try
        {
            while (await Wire.ReadAsync(_reader, _closed.Token).ConfigureAwait(false) is { } message)
            {
                if (message.Id is { } id)
                {
                    if (_pending.TryRemove(id, out var completion)) completion.TrySetResult(message);
                    continue;
                }
                switch (message.Action)
                {
                    case "output":
                        var frame = message.Get<OutputFrame>();
                        if (frame.Offset != _expectedOffset) throw new InvalidDataException($"Output discontinuity: expected {_expectedOffset}, got {frame.Offset}");
                        _expectedOffset += frame.Data.Length;
                        if (!_output.Writer.TryWrite(frame.Data)) throw new IOException("Terminal consumer is too slow; detach and reattach to recover bounded replay");
                        break;
                    case "exit":
                        var exit = message.Get<ExitFrame>();
                        _output.Writer.TryComplete();
                        if (_exit.TrySetResult(exit)) ProcessExited?.Invoke(this, CreateExitedArgs(exit.ExitCode, exit.ExitSignal));
                        break;
                    default: throw new InvalidDataException($"Unexpected event '{message.Action}'");
                }
            }
            if (!_closed.IsCancellationRequested) failure = new EndOfStreamException("Session host disconnected");
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception ex) { failure = ex; }
        finally
        {
            ConnectionError = failure;
            _output.Writer.TryComplete(failure);
            foreach (var (id, completion) in _pending)
                if (_pending.TryRemove(id, out _)) completion.TrySetException(failure ?? new ObjectDisposedException(nameof(PipePtyConnection)));
            // No synthetic exit on transport loss: the process is still owned by the host.
            _pipe.Dispose();
        }
    }

    private async Task RequestAsync(string action, object? payload, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
        timeout.CancelAfter(_requestTimeout);
        var id = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            await _writeGate.WaitAsync(timeout.Token).ConfigureAwait(false);
            try { await Wire.WriteAsync(_writer, Message.Create(id, action, payload), timeout.Token).ConfigureAwait(false); }
            finally { _writeGate.Release(); }
            var reply = await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            SessionClient.CheckReply(reply, id);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public bool WaitForExit(int milliseconds)
    {
        if (milliseconds < -1) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        return _exit.Task.Wait(milliseconds);
    }
    public void Resize(int cols, int rows)
    {
        // TerminalView can deliver one final layout pass after the shell exits. Resizing is
        // best-effort in that race; an ended PTY must not crash Avalonia's render loop.
        try { ResizeAsync(cols, rows).GetAwaiter().GetResult(); }
        catch (SessionException ex) when (ex.Message.Contains("Session has exited", StringComparison.OrdinalIgnoreCase)) { }
        catch (IOException) { if (!HasExited && ConnectionError is null && Volatile.Read(ref _disposed) == 0) throw; }
        catch (ObjectDisposedException) { }
        catch (OperationCanceledException) { }
    }
    public Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken = default) => RequestAsync("resize", new ResizeRequest(columns, rows), cancellationToken);
    public void Kill() => KillAsync().GetAwaiter().GetResult();
    public Task KillAsync(bool entireProcessTree = true, TimeSpan? grace = null) => RequestAsync("stop", null, default);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _closed.Cancel();
        _pipe.Dispose();
        _output.Writer.TryComplete();
        // Do not synchronously wait on a receive callback: a UI may dispose in ProcessExited.
    }

    private sealed class InputStream(PipePtyConnection connection) : Stream
    {
        private readonly SemaphoreSlim _gate = new(1);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                while (!buffer.IsEmpty)
                {
                    var count = Math.Min(buffer.Length, 64 * 1024);
                    await connection.RequestAsync("input", new InputRequest(buffer[..count].ToArray()), cancellationToken).ConfigureAwait(false);
                    buffer = buffer[count..];
                }
            }
            finally { _gate.Release(); }
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>Cancellation while awaiting bytes does not consume them; serializes readers during UI handover.</summary>
    private sealed class ChannelReadStream(ChannelReader<byte[]> channel) : Stream
    {
        private readonly SemaphoreSlim _gate = new(1);
        private byte[]? _current;
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty) return 0;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                while (_current is null || _position == _current.Length)
                {
                    if (!await channel.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return 0;
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!channel.TryRead(out _current)) continue;
                    _position = 0;
                }
                var count = Math.Min(buffer.Length, _current.Length - _position);
                _current.AsMemory(_position, count).CopyTo(buffer);
                _position += count;
                return count;
            }
            finally { _gate.Release(); }
        }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
