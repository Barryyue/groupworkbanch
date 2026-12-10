using System.Net;
using System.Text.RegularExpressions;

namespace Workbench.Data;

public sealed record ExecutableResolution(string Requested, bool Found, string? FullPath, string? Error);
public sealed record VersionCheck(bool Attempted, bool Succeeded, string? Version, int? ExitCode, bool TimedOut, string? Error);
public sealed record ConnectivityCheck(bool Attempted, bool Reachable, int? StatusCode, bool TimedOut, string? Error);
public sealed record StartupDiagnostics(ExecutableResolution Executable, bool WorkingDirectoryExists,
    VersionCheck Version, ConnectivityCheck Connectivity);

public sealed class DiagnosticsService
{
    public ExecutableResolution ResolveExecutable(string executable, string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        if (string.IsNullOrWhiteSpace(executable)) return new(executable ?? "", false, null, "Executable is empty.");
        try
        {
            var cwd = Path.GetFullPath(workingDirectory ?? System.Environment.CurrentDirectory);
            var hasPath = Path.IsPathRooted(executable) || executable.Contains(Path.DirectorySeparatorChar) || executable.Contains(Path.AltDirectorySeparatorChar);
            var extensions = OperatingSystem.IsWindows()
                ? (GetVariable("PATHEXT", environment) ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(e => e.StartsWith('.') && e.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                : new[] { "" };
            var names = OperatingSystem.IsWindows() && !Path.HasExtension(executable)
                ? extensions.Select(extension => executable + extension).ToArray() : new[] { executable };
            IEnumerable<string> directories = hasPath ? new[] { cwd } : new[] { cwd }.Concat(
                (GetVariable("PATH", environment) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            foreach (var directory in directories)
            {
                foreach (var name in names)
                {
                    var path = Path.GetFullPath(Path.Combine(directory.Trim('"'), name), cwd);
                    if (!File.Exists(path)) continue;
                    if (OperatingSystem.IsWindows() && !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
                    if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0) continue;
                    return new(executable, true, path, null);
                }
            }
            return new(executable, false, null, "Executable was not found in the working directory or PATH.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new(executable, false, null, "Executable path could not be resolved.");
        }
    }

    public async Task<StartupDiagnostics> CheckAsync(ToolProfile tool, string workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null, Uri? connectivityUrl = null,
        TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var timeLimit = timeout ?? TimeSpan.FromSeconds(5);
        if (timeLimit <= TimeSpan.Zero || timeLimit > TimeSpan.FromMinutes(2)) throw new ArgumentOutOfRangeException(nameof(timeout));
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = ResolveExecutable(tool.Executable, workingDirectory, environment);
        var cwdExists = System.IO.Directory.Exists(workingDirectory);
        VersionCheck version;
        if (!resolved.Found || !cwdExists)
            version = new(false, false, null, null, false, "Version check requires an executable and an existing working directory.");
        else
        {
            // Never execute configured startup arguments during diagnostics. Output is reduced to a version number.
            IReadOnlyList<string> versionArguments = string.Equals(Path.GetFileName(resolved.FullPath), "cmd.exe", StringComparison.OrdinalIgnoreCase)
                ? new[] { "/d", "/c", "ver" } : new[] { "--version" };
            var result = await ProcessRunner.RunAsync(resolved.FullPath!, versionArguments, workingDirectory, environment,
                timeLimit, cancellationToken, allowVersionScript: true);
            var match = Regex.Match(result.Output, @"(?<![\d.])\d+\.\d+(?:\.\d+){0,2}(?:[-+][0-9A-Za-z.-]+)?", RegexOptions.CultureInvariant);
            var succeeded = result.ExitCode == 0 && !result.TimedOut && match.Success;
            version = new(true, succeeded, succeeded ? match.Value : null, result.ExitCode, result.TimedOut,
                result.Error ?? (succeeded ? null : "Executable did not report a successful, recognizable version."));
        }
        var connectivity = connectivityUrl is null ? new ConnectivityCheck(false, false, null, false, null)
            : await CheckConnectivityAsync(connectivityUrl, timeLimit, cancellationToken);
        return new(resolved, cwdExists, version, connectivity);
    }

    public async Task<ConnectivityCheck> CheckConnectivityAsync(Uri url, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) || !string.IsNullOrEmpty(url.UserInfo))
            throw new ArgumentException("Use an absolute HTTP(S) URL without user information.", nameof(url));
        var timeLimit = timeout ?? TimeSpan.FromSeconds(5);
        if (timeLimit <= TimeSpan.Zero || timeLimit > TimeSpan.FromMinutes(2)) throw new ArgumentOutOfRangeException(nameof(timeout));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeLimit);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseDefaultCredentials = false, UseCookies = false };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            return new(true, true, (int)response.StatusCode, false, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(true, false, null, true, "Connectivity check timed out.");
        }
        catch (HttpRequestException) { return new(true, false, null, false, "HTTP connection failed."); }
    }

    private static string? GetVariable(string name, IReadOnlyDictionary<string, string>? environment)
    {
        if (environment is null) return System.Environment.GetEnvironmentVariable(name);
        foreach (var entry in environment)
            if (string.Equals(entry.Key, name, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return entry.Value;
        return null;
    }
}
