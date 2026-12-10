namespace Workbench.SessionHost;

/// <summary>
/// Observes OSC 7 (working directory) and OSC 0/2 (window title) in the raw PTY byte stream
/// without altering output. Sequences may span reads, and an unterminated sequence is bounded so a
/// hostile program cannot grow host memory.
/// </summary>
internal sealed class OscDirectoryTracker
{
    private const int MaxPayload = 4096;
    private enum State { Normal, Escape, Osc, OscEscape, Discard, DiscardEscape }
    private State _state;
    private readonly char[] _payload = new char[MaxPayload];
    private int _length;
    private readonly System.Text.Decoder _decoder = System.Text.Encoding.UTF8.GetDecoder();

    /// <summary>Feeds raw output and returns the last accepted directory/title update in this chunk.</summary>
    public (string? Directory, string? Title) Feed(ReadOnlySpan<byte> data)
    {
        (string? Directory, string? Title) accepted = default;
        foreach (var b in data)
        {
            switch (_state)
            {
                case State.Normal:
                    if (b == 0x1B) _state = State.Escape;
                    break;
                case State.Escape:
                    _state = b switch { (byte)']' => BeginOsc(), 0x1B => State.Escape, _ => State.Normal };
                    break;
                case State.Osc:
                    if (b == 0x07) { if (Complete() is { } bel) accepted = bel; }
                    else if (b == 0x1B) _state = State.OscEscape;
                    else if (!Append(b)) _state = State.Discard;
                    break;
                case State.OscEscape:
                    if (b == (byte)'\\') { if (Complete() is { } st) accepted = st; }
                    else if (b == 0x1B) _state = State.OscEscape;
                    else { _state = State.Osc; if (!Append(b)) _state = State.Discard; }
                    break;
                case State.Discard:
                    if (b == 0x07) { _state = State.Normal; _length = 0; }
                    else if (b == 0x1B) _state = State.DiscardEscape;
                    break;
                case State.DiscardEscape:
                    if (b == (byte)'\\') { _state = State.Normal; _length = 0; }
                    else if (b != 0x1B) _state = State.Discard;
                    break;
            }
        }
        return accepted;
    }

    private State BeginOsc()
    {
        _length = 0;
        _decoder.Reset();
        return State.Osc;
    }

    private bool Append(byte value)
    {
        Span<char> chars = stackalloc char[2];
        Span<byte> single = stackalloc byte[1];
        single[0] = value;
        var produced = _decoder.GetChars(single, chars, false);
        if (_length + produced > MaxPayload) return false;
        for (var i = 0; i < produced; i++) _payload[_length++] = chars[i];
        return true;
    }

    private (string? Directory, string? Title)? Complete()
    {
        var text = new string(_payload, 0, _length);
        _state = State.Normal;
        _length = 0;
        if (text.StartsWith("7;", StringComparison.Ordinal))
        {
            // OSC 7 carries the working directory: file://host/path.
            return TryParseLocalDirectory(text[2..], out var directory) ? (directory, null) : null;
        }
        if (text.StartsWith("0;", StringComparison.Ordinal) || text.StartsWith("2;", StringComparison.Ordinal))
        {
            // OSC 0/2 carry the window title. Keep it short and free of control characters.
            var title = text[2..].Trim();
            if (title.Length is 0 or > 512 || title.Any(char.IsControl)) return null;
            return (null, title);
        }
        return null;
    }

    /// <summary>Accepts file URIs for this machine whose target is an existing directory.</summary>
    public static bool TryParseLocalDirectory(string uri, out string directory)
    {
        directory = "";
        if (uri.Length is 0 or > MaxPayload) return false;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return false;
        if (!parsed.IsFile || parsed.IsUnc) return false;
        var host = parsed.Host;
        // Empty host, "localhost" and the local machine name are the accepted local forms; WSL shells
        // under a different host name therefore cannot silently redirect a Windows restart.
        if (host.Length != 0
            && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            && !host.Equals(System.Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return false;
        string path;
        try { path = parsed.LocalPath; }
        catch (Exception) { return false; }
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0')) return false;
        try
        {
            var full = Path.GetFullPath(path);
            if (!Directory.Exists(full)) return false;
            directory = full;
            return true;
        }
        catch (Exception) { return false; }
    }
}
