using System.IO.Pipes;
using System.Text;
using Workbench.Protocol;
using Workbench.Sessions;

internal static class ReconnectVerification
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await ScenarioAsync(check, false, false);
        await ScenarioAsync(check, true, false);
        await ScenarioAsync(check, false, true);
    }

    private static async Task ScenarioAsync(Action<bool, string> check, bool gap, bool replacement)
    {
        var name = "termfold-reconnect-test-" + Guid.NewGuid().ToString("N");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        var launch = new LaunchSpec { Id = "fixture" };
        var session = new SessionInfo { Id = "fixture", Name = "Fixture", Executable = launch.Executable,
            Arguments = [], WorkingDirectory = launch.WorkingDirectory, Launch = launch, Pid = 12345, CreatedAt = DateTimeOffset.UtcNow };
        using var firstServer = Server(name);
        var server = Task.Run(async () =>
        {
            await firstServer.WaitForConnectionAsync(token);
            using (var reader = Wire.Reader(firstServer))
            using (var writer = Wire.Writer(firstServer))
            {
                var request = await Wire.ReadAsync(reader, token) ?? throw new IOException("No attach");
                await Wire.WriteAsync(writer, Message.Create(request.Id, "ok", new AttachResult(session, 0, 3)), token);
                await Wire.WriteAsync(writer, Message.Create(null, "output", new OutputFrame(0, "abc"u8.ToArray())), token);
            }
            firstServer.Dispose();
            using var next = Server(name);
            await next.WaitForConnectionAsync(token);
            using var nextReader = Wire.Reader(next); using var nextWriter = Wire.Writer(next);
            var resume = await Wire.ReadAsync(nextReader, token) ?? throw new IOException("No reattach");
            var info = replacement ? session with { Pid = 54321 } : session;
            await Wire.WriteAsync(nextWriter, Message.Create(resume.Id, "ok", new AttachResult(info, gap ? 4 : 0, 6)), token);
            if (gap || replacement) return;
            await Wire.WriteAsync(nextWriter, Message.Create(null, "output", new OutputFrame(0, "abcdef"u8.ToArray())), token);
            await Wire.WriteAsync(nextWriter, Message.Create(null, "output", new OutputFrame(6, "ghi"u8.ToArray())), token);
            await Wire.WriteAsync(nextWriter, Message.Create(null, "exit", new ExitFrame(0, 0)), token);
            // Keep transport alive until the client closes after the exit marker.
            try { await Wire.ReadAsync(nextReader, token); } catch (IOException) { }
        }, token);
        using var client = new SessionClient(new SessionClientOptions { PipeName = name, RequestTimeout = TimeSpan.FromSeconds(5) });
        using (var connection = await client.AttachAsync("fixture", token))
        {
            using var received = new MemoryStream();
            Exception? error = null;
            try { await connection.ReaderStream.CopyToAsync(received, token); }
            catch (Exception ex) when (ex is not OperationCanceledException) { error = ex; }
            var pipe = (PipePtyConnection)connection;
            if (gap || replacement)
            {
                check(error is not null && !connection.HasExited && pipe.ConnectionError is InvalidDataException,
                    gap ? "reconnect reports replay eviction without synthetic process exit" : "reconnect rejects replacement process without merging output");
            }
            else
            {
                Console.WriteLine($"Reconnect evidence: bytes={Encoding.UTF8.GetString(received.ToArray())}, count={pipe.ReconnectCount}, error={error}, connectionError={pipe.ConnectionError}");
                check(Encoding.UTF8.GetString(received.ToArray()) == "abcdefghi" && pipe.ReconnectCount == 1,
                    "transport reconnect trims overlapping replay and delivers every byte once");
                check(connection.WaitForExit(1000) && connection.ExitCode == 0, "reconnected stream preserves true process exit");
            }
        }
        await server.WaitAsync(token);
    }

    private static NamedPipeServerStream Server(string name) => new(name, PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
