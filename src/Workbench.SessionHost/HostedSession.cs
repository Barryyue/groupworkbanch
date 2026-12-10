using System.Threading.Channels;
using Porta.Pty;
using Workbench.Protocol;

namespace Workbench.SessionHost;

/// <summary>Exactly one PTY reader. Replay, live enqueue and subscribe share _gate, establishing one byte order.</summary>
internal sealed class HostedSession
{
    private readonly object _gate = new();
    private readonly IPtyConnection _pty;
    private readonly int _replayLimit;
    private readonly int _pid;
    private readonly LinkedList<OutputFrame> _replay = new();
    private readonly SemaphoreSlim _inputGate = new(1);
    private readonly HostLog _log;
    private readonly Action _changed;
    private Subscription? _subscriber;
    private int _replayBytes;
    private long _offset;
    private int? _exitCode;
    private int _exitSignal;
    private string _name;
    private int _columns;
    private int _rows;
    private string? _oscTitle;
    private readonly Task _pump;
    private readonly OscDirectoryTracker _directories = new();
    private readonly DateTimeOffset _createdAt = DateTimeOffset.UtcNow;
    public LaunchSpec Launch { get; private set; }

    public HostedSession(LaunchSpec launch, IPtyConnection pty, int replayLimit, HostLog log, Action changed)
    {
        Launch = launch;
        _name = launch.Name;
        _columns = launch.Columns;
        _rows = launch.Rows;
        _pty = pty;
        _pid = pty.Pid;
        _replayLimit = replayLimit;
        _log = log;
        _changed = changed;
        _pump = Task.Run(PumpAsync);
    }

    public SessionInfo Info { get { lock (_gate) return InfoLocked(); } }
    private SessionInfo InfoLocked() => new()
    {
        Id = Launch.Id!, Name = _name, ProjectId = Launch.ProjectId, Executable = Launch.Executable,
        Arguments = Launch.Arguments, WorkingDirectory = Launch.WorkingDirectory, Pid = _pid,
        State = _exitCode.HasValue ? "exited" : "running", ExitCode = _exitCode, ExitSignal = _exitSignal,
        Columns = _columns, Rows = _rows, CreatedAt = _createdAt, OscTitle = _oscTitle, Launch = Launch with { Name = _name, Columns = _columns, Rows = _rows }
    };

    public SessionInfo Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate) { _name = name; return InfoLocked(); }
    }

    public (AttachResult Result, Subscription Subscription) Attach()
    {
        lock (_gate)
        {
            if (_subscriber is not null) throw new InvalidOperationException("Session already has an attached client");
            var sub = new Subscription();
            // Coalesce the snapshot so many tiny PTY reads cannot exhaust the subscriber queue during attach.
            if (_replayBytes > 0)
            {
                var snapshot = new byte[_replayBytes];
                var position = 0;
                foreach (var frame in _replay) { frame.Data.CopyTo(snapshot, position); position += frame.Data.Length; }
                sub.Enqueue(Message.Create(null, "output", new OutputFrame(_offset - _replayBytes, snapshot)));
            }
            if (_exitCode.HasValue) sub.Enqueue(Message.Create(null, "exit", new ExitFrame(_exitCode.Value, _exitSignal)));
            _subscriber = sub;
            return (new AttachResult(InfoLocked(), _offset - _replayBytes, _offset), sub);
        }
    }

    public void Detach(Subscription subscription)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_subscriber, subscription)) _subscriber = null;
            subscription.Complete();
        }
    }

    public async Task InputAsync(byte[] data, CancellationToken cancellationToken)
    {
        if (data.Length > 256 * 1024) throw new ArgumentException("Input exceeds 256 KiB");
        await _inputGate.WaitAsync(cancellationToken);
        try
        {
            lock (_gate) if (_exitCode.HasValue) throw new InvalidOperationException("Session has exited");
            await _pty.WriterStream.WriteAsync(data, cancellationToken);
            await _pty.WriterStream.FlushAsync(cancellationToken);
        }
        finally { _inputGate.Release(); }
    }

    public void Resize(int columns, int rows)
    {
        ValidateSize(columns, rows);
        lock (_gate)
        {
            if (_exitCode.HasValue) throw new InvalidOperationException("Session has exited");
            _pty.Resize(columns, rows);
            _columns = columns;
            _rows = rows;
            _changed();
        }
    }
    public static void ValidateSize(int columns, int rows)
    {
        if (columns is < 1 or > 32767 || rows is < 1 or > 32767) throw new ArgumentOutOfRangeException(nameof(columns), "Terminal size must be between 1 and 32767");
    }

    public async Task StopAsync()
    {
        lock (_gate) if (_exitCode.HasValue) return;
        await _pty.KillAsync();
        // The drain remains active during kill, so ConPTY teardown cannot deadlock on a full output pipe.
        await _pump.WaitAsync(TimeSpan.FromSeconds(10));
    }

    public async Task ReleaseAsync()
    {
        await StopAsync();
        lock (_gate) { _subscriber?.Complete(); _subscriber = null; }
        _pty.Dispose();
    }

    private async Task PumpAsync()
    {
        try
        {
            var buffer = new byte[8192];
            while (true)
            {
                var read = await _pty.ReaderStream.ReadAsync(buffer);
                if (read == 0) break;
                // OSC 7 is observed before publishing so restart and restore use the latest directory.
                var reported = _directories.Feed(buffer.AsSpan(0, read));
                lock (_gate)
                {
                    var frame = new OutputFrame(_offset, buffer.AsSpan(0, read).ToArray());
                    _offset += read;
                    _replay.AddLast(frame);
                    _replayBytes += read;
                    while (_replayBytes > _replayLimit && _replay.Count > 0)
                    {
                        var first = _replay.First!.Value;
                        var excess = _replayBytes - _replayLimit;
                        if (first.Data.Length <= excess)
                        {
                            _replay.RemoveFirst();
                            _replayBytes -= first.Data.Length;
                        }
                        else
                        {
                            // Preserve the exact bounded suffix, even when the boundary splits UTF-8/escape bytes.
                            // LinkedList keeps this O(1) instead of rebuilding the whole queue per frame.
                            _replay.RemoveFirst();
                            _replay.AddFirst(new OutputFrame(first.Offset + excess, first.Data[excess..]));
                            _replayBytes -= excess;
                        }
                    }                    if (reported.Directory is not null) Launch = Launch with { WorkingDirectory = reported.Directory };
                    if (reported.Title is not null) _oscTitle = reported.Title;
                    if (reported.Directory is not null || reported.Title is not null) _changed();
                    if (_subscriber is not null) PublishLocked(Message.Create(null, "output", frame));
                }
            }
        }
        catch (Exception ex) { _log.Write($"PTY reader {Launch.Id}: {ex}"); }
        finally
        {
            // EOF is not itself exit. Reap with a deadline: a detached grandchild may keep the PTY
            // slave open forever, and the session must still become "exited" instead of staying running.
            try
            {
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (!_pty.WaitForExit(0) && deadline.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(20);
                var reaped = _pty.WaitForExit(0);
                lock (_gate)
                {
                    _exitCode = reaped ? _pty.ExitCode : -1;
                    _exitSignal = reaped ? _pty.ExitSignal : 0;
                    if (_subscriber is not null) PublishLocked(Message.Create(null, "exit", new ExitFrame(_exitCode.Value, _exitSignal)));
                }
                _changed();
                _log.Write($"exited {Launch.Id} code={_exitCode} signal={_exitSignal} reaped={reaped}");
            }
            catch (Exception ex) { _log.Write($"exited {Launch.Id} reap failed: {ex.Message}"); }
            finally { try { _pty.Dispose(); } catch (Exception ex) { _log.Write($"pty dispose {Launch.Id}: {ex.Message}"); } }
        }
    }
    private void PublishLocked(Message message)
    {
        if (_subscriber is not null && !_subscriber.Enqueue(message))
        {
            _log.Write($"slow subscriber disconnected {Launch.Id}; replay retained");
            _subscriber = null;
        }
    }
}

internal sealed class Subscription
{
    // 2048 * 8KiB maximum live queue; never block the PTY drain for a disconnected/slow UI.
    private readonly Channel<Message> _channel = Channel.CreateBounded<Message>(new BoundedChannelOptions(2048)
    { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
    public ChannelReader<Message> Reader => _channel.Reader;
    public CancellationTokenSource Closed { get; } = new();
    public bool Enqueue(Message message)
    {
        if (_channel.Writer.TryWrite(message)) return true;
        Complete();
        return false;
    }
    public void Complete() { _channel.Writer.TryComplete(); Closed.Cancel(); }
}
