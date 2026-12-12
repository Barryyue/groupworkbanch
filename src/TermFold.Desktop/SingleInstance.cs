using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace TermFold.Desktop;

/// <summary>
/// One UI process per data directory. Before this guard every launch produced another window, another
/// tray icon, another writer on the same database and its own polling of the shared session host; a
/// second launch now asks the running instance to surface itself and exits.
/// </summary>
/// <remarks>
/// The identity is derived from <see cref="Program.DataDirectory"/>, so the verification runs (which
/// point TERMFOLD_DATA at an evidence folder) never collide with a real desktop or with each other.
/// </remarks>
internal static class SingleInstance
{
    private static Mutex? _mutex;
    private static string _identity = "";

    /// <summary>Set by the main window: brought to front when another launch asks for it.</summary>
    internal static Action? ShowRequested { get; set; }

    private static string PipeName => _identity + ".show";

    internal static bool TryAcquire()
    {
        _identity = BuildIdentity();
        var name = OperatingSystem.IsWindows() ? @"Local\" + _identity : _identity;
        Mutex mutex;
        bool owned;
        try
        {
            mutex = new Mutex(initiallyOwned: true, name, out owned);
        }
        catch (UnauthorizedAccessException)
        {
            // Another user already owns this name; their window is not ours to surface.
            return false;
        }
        if (!owned)
        {
            mutex.Dispose();
            // Surface the owner if it is listening. If nothing listens, the previous owner is most likely
            // still exiting (the updater relaunches immediately), so keep trying instead of silently
            // dropping the relaunch on the floor.
            if (SignalRunningInstance()) return false;
            for (var attempt = 0; attempt < 20 && !owned; attempt++)
            {
                Thread.Sleep(150);
                mutex = new Mutex(initiallyOwned: true, name, out owned);
                if (!owned) mutex.Dispose();
            }
            if (!owned) return false;
        }
        _mutex = mutex;
        _ = Task.Run(ListenAsync);
        return true;
    }

    /// <summary>Drops the ownership claim as the process exits so the next launch can take it.</summary>
    internal static void Release()
    {
        _mutex?.Dispose();
        _mutex = null;
    }

    private static string BuildIdentity()
    {
        var canonical = Path.GetFullPath(Program.DataDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (OperatingSystem.IsWindows()) canonical = canonical.ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..20];
        return "termfold-ui-" + hash;
    }

    /// <summary>Pipes "show" into the owning instance so it surfaces instead of looking like a failed start.</summary>
    private static bool SignalRunningInstance()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                client.Connect(700);
                using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
                writer.WriteLine("show");
                return true;
            }
            catch (Exception)
            {
                // The owner may still be starting its listener; retry briefly before giving up.
                Thread.Sleep(200);
            }
        }
        return false;
    }

    private static async Task ListenAsync()
    {
        while (true)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync().ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync().ConfigureAwait(false);
                if (string.Equals(line, "show", StringComparison.Ordinal))
                {
                    var show = ShowRequested;
                    if (show is not null) Avalonia.Threading.Dispatcher.UIThread.Post(show);
                }
            }
            catch (Exception)
            {
                // A failed handshake must never take the desktop down; wait a moment and keep listening.
                await Task.Delay(250).ConfigureAwait(false);
            }
        }
    }
}
