using System.Text;
using TermFold.Protocol;
using TermFold.SessionHost;
using TermFold.Sessions;

internal static class OscVerification
{
    public static async Task RunAsync(Action<bool, string> check, SessionClient client, string cwd)
    {
        ParserChecks(check, cwd);
        await LiveChecksAsync(check, client, cwd);
    }

    private static void ParserChecks(Action<bool, string> check, string cwd)
    {
        var uri = new Uri(cwd).AbsoluteUri;
        var bytes = Encoding.UTF8.GetBytes("\u001b]7;" + uri + "\u0007");

        var tracker = new OscDirectoryTracker();
        var first = tracker.Feed(bytes.AsSpan(0, 5)).Directory;
        var second = tracker.Feed(bytes.AsSpan(5)).Directory;
        check(first is null && second is not null && PathsEqual(second, cwd), "OSC 7 split across reads still yields the directory");

        var st = Encoding.UTF8.GetBytes("\u001b]7;" + uri + "\u001b\\");
        check(PathsEqual(new OscDirectoryTracker().Feed(st).Directory, cwd), "OSC 7 accepts the ST terminator");

        var title = Encoding.UTF8.GetBytes("\u001b]0;some title\u0007" + "\u001b]7;" + uri + "\u0007");
        check(PathsEqual(new OscDirectoryTracker().Feed(title).Directory, cwd), "unrelated OSC sequences do not block directory tracking");

        var remote = Encoding.UTF8.GetBytes("\u001b]7;file://remote-host.invalid" + new Uri(cwd).AbsolutePath + "\u0007");
        check(new OscDirectoryTracker().Feed(remote).Directory is null, "OSC 7 from another host is ignored");

        var missing = Encoding.UTF8.GetBytes("\u001b]7;" + new Uri(Path.Combine(cwd, "does-not-exist-" + Guid.NewGuid().ToString("N"))).AbsoluteUri + "\u0007");
        check(new OscDirectoryTracker().Feed(missing).Directory is null, "OSC 7 for a missing directory is ignored");

        var overflow = new List<byte>(Encoding.ASCII.GetBytes("\u001b]7;file:///"));
        overflow.AddRange(new byte[9000]);
        overflow.Add(0x07);
        overflow.AddRange(Encoding.ASCII.GetBytes("\u001b]7;" + uri + "\u0007"));
        check(PathsEqual(new OscDirectoryTracker().Feed(overflow.ToArray()).Directory, cwd), "oversized OSC payload is bounded and the next sequence is still parsed");

        var titleBel = Encoding.UTF8.GetBytes("\u001b]2;构建中 · 75%\u0007");
        var titleSt = Encoding.UTF8.GetBytes("\u001b]0;窗口标题\u001b\\");
        var titleSplit = Encoding.UTF8.GetBytes("\u001b]2;分片标题\u0007");
        check(new OscDirectoryTracker().Feed(titleBel).Title == "构建中 · 75%", "OSC 2 title is parsed from a BEL terminated sequence");
        check(new OscDirectoryTracker().Feed(titleSt).Title == "窗口标题", "OSC 0 title accepts the ST terminator");
        var splitTracker = new OscDirectoryTracker();
        _ = splitTracker.Feed(titleSplit.AsSpan(0, 6));
        check(splitTracker.Feed(titleSplit.AsSpan(6)).Title == "分片标题", "OSC title split across reads is still parsed");
        check(new OscDirectoryTracker().Feed(Encoding.UTF8.GetBytes("\u001b]2;\u0007")).Title is null, "an empty OSC title is ignored");
        var passthrough = Encoding.UTF8.GetBytes("before\u001b]7;" + uri + "\u0007after");
        var copy = passthrough.ToArray();
        _ = new OscDirectoryTracker().Feed(passthrough);
        check(passthrough.AsSpan().SequenceEqual(copy), "tracking never rewrites terminal bytes");

        var statusTracker = new OscDirectoryTracker();
        check(statusTracker.FeedAll(Encoding.ASCII.GetBytes("\u001b]133;A\u0007")).AgentState == "idle", "OSC 133;A sets idle");
        check(statusTracker.FeedAll(Encoding.ASCII.GetBytes("\u001b]133;C\u0007")).AgentState == "working", "OSC 133;C sets working");
        var exitObs = statusTracker.FeedAll(Encoding.ASCII.GetBytes("\u001b]133;D;2\u0007"));
        check(exitObs.AgentState == "idle" && exitObs.CommandExitCode == 2, "OSC 133;D;2 sets idle with exit code 2");
        check(statusTracker.FeedAll(Encoding.ASCII.GetBytes("\u001b]633;C\u0007")).AgentState == "working", "OSC 633;C sets working");
        check(statusTracker.FeedAll(Encoding.ASCII.GetBytes("\u001b]9;4;1;50\u0007")).Attention == false, "OSC 9;4 progress does not trigger attention");
        check(statusTracker.FeedAll(Encoding.ASCII.GetBytes("\u001b]9;Need input\u0007")).Attention, "OSC 9 notification triggers attention");
    }

    private static async Task LiveChecksAsync(Action<bool, string> check, SessionClient client, string cwd)
    {
        await client.EnsureHostAsync();
        var target = Path.Combine(cwd, "reported-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(target);
        var spec = new LaunchSpec
        {
            Id = "osc-" + Guid.NewGuid().ToString("N")[..8], Name = "OSC", ProjectId = "smoke-project",
            Executable = System.Environment.ProcessPath!, Arguments = ["--child"], WorkingDirectory = cwd, Columns = 100, Rows = 30
        };
        var created = await client.CreateAsync(spec);
        try
        {
            using var connection = await client.AttachAsync(created.Id);
            var recording = new Recorder(connection.ReaderStream);
            try
            {
                await recording.WaitContains("BOOT_READY");
                await SendInput(connection, "osc " + Convert.ToBase64String(Encoding.UTF8.GetBytes(target)));
                await recording.WaitContains("OSC_DONE");
                SessionInfo? reported = null;
                for (var i = 0; i < 200 && reported is null; i++)
                {
                    var info = (await client.ListAsync()).Single(s => s.Id == created.Id);
                    if (PathsEqual(info.WorkingDirectory, target)) reported = info;
                    else await Task.Delay(50);
                }
                check(reported is not null, "host publishes the OSC 7 directory for the session");
                check(reported is not null && PathsEqual(reported.Launch.WorkingDirectory, target), "reported directory becomes the restart launch directory");

                await SendInput(connection, "osc " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.Combine(cwd, "missing-" + Guid.NewGuid().ToString("N")))));
                await recording.WaitContains("OSC_DONE", 2);
                var afterInvalid = (await client.ListAsync()).Single(s => s.Id == created.Id);
                check(PathsEqual(afterInvalid.WorkingDirectory, target), "invalid OSC 7 leaves the last known directory intact");

                await SendInput(connection, "osc-title " + Convert.ToBase64String(Encoding.UTF8.GetBytes("构建日志 · 42%")));
                await recording.WaitContains("OSC_TITLE_DONE");
                SessionInfo? titled = null;
                for (var attempt = 0; attempt < 100 && titled is null; attempt++)
                {
                    var info = (await client.ListAsync()).Single(s => s.Id == created.Id);
                    if (info.OscTitle == "构建日志 · 42%") titled = info;
                    else await Task.Delay(50);
                }
                check(titled is not null, "host publishes the OSC title reported by the shell");

                var restarted = await client.RestartAsync(created.Id);
                check(PathsEqual(restarted.WorkingDirectory, target), "restart uses the directory reported by the terminal");
                using var child = System.Diagnostics.Process.GetProcessById(restarted.Pid);
                await client.StopAsync(restarted.Id);
            }
            finally { await recording.StopAsync(); }
        }
        finally
        {
            await client.StopAsync(created.Id);
            await client.DeleteAsync(created.Id);
        }
    }

    private static bool PathsEqual(string? left, string? right) =>
        left is not null && right is not null
        && string.Equals(Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static async Task SendInput(Porta.Pty.IPtyConnection connection, string line) =>
        await connection.WriterStream.WriteAsync(Encoding.UTF8.GetBytes(line + "\r"));
}
