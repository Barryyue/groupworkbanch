using System.Text;
using System.Text.Json;
using TermFold.Protocol;
using TermFold.Sessions;

namespace TermFold.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        var pipeName = Environment.GetEnvironmentVariable("TERMFOLD_PIPE") ?? Wire.DefaultPipeName;
        var hostPath = FindHostExecutable();
        using var client = new SessionClient(new SessionClientOptions
        {
            PipeName = pipeName,
            HostExecutablePath = hostPath
        });

        try
        {
            return args[0] switch
            {
                "list" => await ListAsync(client, args[1..]),
                "new" => await NewAsync(client, args[1..]),
                "send" => await SendAsync(client, args[1..]),
                "wait" => await WaitAsync(client, args[1..]),
                "events" => await EventsAsync(client),
                "state" => await SetStateAsync(client, args[1..]),
                "hook-snippet" => PrintHookSnippet(args[1..]),
                _ => Unknown(args[0])
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command '{cmd}'.");
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            termfold - TermFold CLI control plane

            Usage:
              termfold list [--json]
              termfold new [--name <name>] [--cwd <dir>] [--project <id>] [--] <executable> [args...]
              termfold send <session-id> <text> [--enter]
              termfold wait <session-id> [--timeout <seconds>] [--state <idle|blocked|exited>]
              termfold events
              termfold state <session-id> <unknown|idle|working|blocked> [--attention]
              termfold hook-snippet [pwsh|bash|claude]
            """);
    }

    private static async Task<int> ListAsync(SessionClient client, string[] args)
    {
        var json = args.Contains("--json");
        if (!await client.ProbeAsync())
        {
            if (json) { Console.WriteLine("[]"); }
            else { Console.WriteLine("No running TermFold session host."); }
            return 0;
        }
        var sessions = await client.ListAsync();
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(sessions.ToList(), ProtocolJsonContext.Instance.ListSessionInfo));
            return 0;
        }
        foreach (var s in sessions)
        {
            var title = s.TitleSource == "manual" || string.IsNullOrWhiteSpace(s.OscTitle) ? s.Name : s.OscTitle;
            Console.WriteLine($"{s.Id}\t{s.State}\t{s.AgentState}\t{title}\t{s.WorkingDirectory}");
        }
        return 0;
    }

    private static async Task<int> NewAsync(SessionClient client, string[] args)
    {
        string? name = null;
        string? cwd = null;
        string? projectId = null;
        var cmdStart = -1;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--") { cmdStart = i + 1; break; }
            if (args[i] == "--name" && i + 1 < args.Length) { name = args[++i]; }
            else if (args[i] == "--cwd" && i + 1 < args.Length) { cwd = args[++i]; }
            else if (args[i] == "--project" && i + 1 < args.Length) { projectId = args[++i]; }
            else { cmdStart = i; break; }
        }
        if (cmdStart < 0 || cmdStart >= args.Length)
        {
            Console.Error.WriteLine("Missing executable.");
            return 2;
        }
        await client.EnsureHostAsync();
        var exe = args[cmdStart];
        var exeArgs = args[(cmdStart + 1)..];
        var session = await client.CreateAsync(new LaunchSpec
        {
            Name = name ?? Path.GetFileNameWithoutExtension(exe),
            ProjectId = projectId,
            Executable = exe,
            Arguments = exeArgs,
            WorkingDirectory = cwd ?? Environment.CurrentDirectory
        });
        Console.WriteLine(session.Id);
        return 0;
    }

    private static async Task<int> SendAsync(SessionClient client, string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: termfold send <session-id> <text> [--enter]");
            return 2;
        }
        var id = args[0];
        var enter = args.Skip(2).Contains("--enter");
        var text = args[1] + (enter ? "\r" : "");
        using var conn = await client.AttachAsync(id);
        var bytes = Encoding.UTF8.GetBytes(text);
        await conn.WriterStream.WriteAsync(bytes);
        await conn.WriterStream.FlushAsync();
        return 0;
    }

    private static async Task<int> WaitAsync(SessionClient client, string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: termfold wait <session-id> [--timeout <seconds>] [--state <idle|blocked|exited>]");
            return 2;
        }
        var id = args[0];
        var timeoutSeconds = 0;
        var targetState = "exited";
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--timeout" && i + 1 < args.Length && int.TryParse(args[++i], out var sec)) { timeoutSeconds = sec; }
            else if (args[i] == "--state" && i + 1 < args.Length) { targetState = args[++i]; }
        }

        using var cts = timeoutSeconds > 0 ? new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)) : new CancellationTokenSource();
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        bool Matches(SessionInfo s) => targetState == "exited"
            ? s.State == "exited"
            : s.State == "exited" || string.Equals(s.AgentState, targetState, StringComparison.OrdinalIgnoreCase);

        try
        {
            await client.SubscribeEventsAsync(ev =>
            {
                if (ev.Kind == "snapshot" && ev.Sessions is not null)
                {
                    var found = ev.Sessions.FirstOrDefault(s => s.Id == id);
                    if (found is null) { done.TrySetResult(1); cts.Cancel(); }
                    else if (Matches(found)) { done.TrySetResult(0); cts.Cancel(); }
                }
                else if (ev.Kind == "upsert" && ev.Session is { } s && s.Id == id && Matches(s))
                {
                    done.TrySetResult(0);
                    cts.Cancel();
                }
                else if (ev.Kind == "removed" && ev.SessionId == id)
                {
                    done.TrySetResult(targetState == "exited" ? 0 : 1);
                    cts.Cancel();
                }
                return Task.CompletedTask;
            }, cts.Token);
        }
        catch (OperationCanceledException) when (done.Task.IsCompleted) { }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Timed out waiting for session.");
            return 124;
        }
        return await done.Task;
    }

    private static async Task<int> EventsAsync(SessionClient client)
    {
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        try
        {
            await client.SubscribeEventsAsync(ev =>
            {
                Console.WriteLine(JsonSerializer.Serialize(ev, ProtocolJsonContext.Instance.SessionEvent));
                return Task.CompletedTask;
            }, cts.Token);
        }
        catch (OperationCanceledException) { }
        return 0;
    }

    private static async Task<int> SetStateAsync(SessionClient client, string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: termfold state <session-id> <unknown|idle|working|blocked> [--attention]");
            return 2;
        }
        var attention = args.Skip(2).Contains("--attention") ? DateTimeOffset.UtcNow : (DateTimeOffset?)null;
        var updated = await client.SetStateAsync(args[0], args[1], "hook", attention);
        Console.WriteLine($"{updated.Id}\t{updated.AgentState}");
        return 0;
    }

    private static int PrintHookSnippet(string[] args)
    {
        var kind = args.FirstOrDefault()?.ToLowerInvariant() ?? "pwsh";
        switch (kind)
        {
            case "pwsh":
                Console.WriteLine("""
                    # Add to PowerShell $PROFILE for OSC 133 command boundaries:
                    function prompt {
                        $loc = $executionContext.SessionState.Path.CurrentLocation
                        $code = if ($?) { 0 } else { 1 }
                        $esc = [char]27
                        "${esc}]133;D;${code}${esc}\${esc}]133;A${esc}\PS $loc> ${esc}]133;B${esc}\"
                    }
                    """);
                return 0;
            case "bash":
                Console.WriteLine("""
                    # Add to ~/.bashrc for OSC 133 command boundaries:
                    __termfold_precmd() { local ec=$?; printf '\e]133;D;%s\a\e]133;A\a' "$ec"; }
                    PROMPT_COMMAND="__termfold_precmd${PROMPT_COMMAND:+;$PROMPT_COMMAND}"
                    PS0='\[\e]133;C\a\]'
                    """);
                return 0;
            case "claude":
                Console.WriteLine("""
                    {
                      "hooks": {
                        "Notification": [{ "hooks": [{ "type": "command", "command": "termfold state \"$TERMFOLD_SESSION_ID\" blocked --attention" }] }],
                        "Stop": [{ "hooks": [{ "type": "command", "command": "termfold state \"$TERMFOLD_SESSION_ID\" idle" }] }]
                      }
                    }
                    """);
                return 0;
            default:
                Console.Error.WriteLine("Supported snippets: pwsh, bash, claude");
                return 2;
        }
    }

    private static string? FindHostExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "TermFold.SessionHost.exe" : "TermFold.SessionHost";
        var sibling = Path.Combine(AppContext.BaseDirectory, "host", name);
        if (File.Exists(sibling)) return sibling;
        var sameDir = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(sameDir) ? sameDir : null;
    }
}
