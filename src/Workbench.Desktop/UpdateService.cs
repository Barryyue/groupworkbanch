using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Workbench.Desktop;

internal static class AppVersion
{
    public static string Current => typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
    public static int Compare(string left, string right)
    {
        var a = Parse(left); var b = Parse(right);
        var core = a.Core.CompareTo(b.Core);
        if (core != 0) return core;
        if (a.Pre.Length == 0) return b.Pre.Length == 0 ? 0 : 1;
        if (b.Pre.Length == 0) return -1;
        for (var i = 0; i < Math.Min(a.Pre.Length, b.Pre.Length); i++)
        {
            var an = a.Pre[i].All(char.IsAsciiDigit); var bn = b.Pre[i].All(char.IsAsciiDigit);
            var av = a.Pre[i].TrimStart('0'); var bv = b.Pre[i].TrimStart('0');
            var c = an && bn ? (av.Length != bv.Length ? av.Length.CompareTo(bv.Length) : string.CompareOrdinal(av, bv)) : an != bn ? (an ? -1 : 1) : string.CompareOrdinal(a.Pre[i], b.Pre[i]);
            if (c != 0) return c;
        }
        return a.Pre.Length.CompareTo(b.Pre.Length);
    }
    private static (Version Core, string[] Pre) Parse(string value)
    {
        var parts = value.TrimStart('v').Split('+')[0].Split('-', 2);
        if (!Version.TryParse(parts[0], out var core) || core.Build < 0) throw new InvalidDataException("版本号格式错误。");
        return (core, parts.Length > 1 ? parts[1].Split('.') : []);
    }
}

internal sealed class ChannelManifest
{
    public int SchemaVersion { get; set; }
    public string Channel { get; set; } = "";
    public string Version { get; set; } = "";
    public string ReleaseUrl { get; set; } = "";
    public List<UpdateAsset> Assets { get; set; } = [];
}
internal sealed class UpdateAsset
{
    public string Runtime { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
}
internal sealed record AvailableUpdate(ChannelManifest Manifest, UpdateAsset Asset);

internal sealed class UpdateService
{
    public const string Repository = "Barryyue/groupworkbanch";
    private static readonly HttpClient SharedClient = CreateClient();
    private readonly HttpClient Client;
    internal UpdateService(HttpClient? client = null) => Client = client ?? SharedClient;
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10), MaxResponseContentBufferSize = 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TermFold/" + AppVersion.Current);
        return client;
    }
    public async Task<AvailableUpdate?> CheckAsync(string channel, CancellationToken cancellationToken = default)
    {
        if (channel is not ("stable" or "preview")) throw new ArgumentException("未知更新通道。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        cancellationToken = timeout.Token;
        var uri = $"https://github.com/{Repository}/releases/download/channel-{channel}/{channel}.json";
        using var response = await Client.GetAsync(uri, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var manifest = JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(cancellationToken), UpdateJsonContext.Default.ChannelManifest) ?? throw new InvalidDataException("更新清单为空。");
        if (manifest.SchemaVersion != 1 || manifest.Channel != channel || (channel == "stable" && manifest.Version.Contains('-'))) throw new InvalidDataException("更新清单通道或版本错误。");
        if (AppVersion.Compare(manifest.Version, AppVersion.Current) <= 0) return null;
        var runtime = (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsLinux() ? "linux" : "unsupported") + "-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var asset = manifest.Assets.FirstOrDefault(a => a.Runtime == runtime && (OperatingSystem.IsWindows() ? a.FileName.EndsWith(".exe", StringComparison.Ordinal) : a.FileName.EndsWith(".deb", StringComparison.Ordinal)));
        if (asset is null) return null;
        ValidateAsset(asset, manifest.Version);
        return new(manifest, asset);
    }
    private static void ValidateAsset(UpdateAsset asset, string version)
    {
        var expected = $"/{Repository}/releases/download/v{version}/{asset.FileName}";
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var boundUri) || boundUri.AbsolutePath != expected || !asset.FileName.StartsWith($"TermFold-{version}-{asset.Runtime}", StringComparison.Ordinal)) throw new InvalidDataException("更新包与版本不匹配。");
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com" || !uri.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) throw new InvalidDataException("更新包来源错误。");
        if (asset.FileName != Path.GetFileName(asset.FileName) || asset.FileName.IndexOfAny(['/', '\\', ':']) >= 0 || string.IsNullOrWhiteSpace(asset.FileName) || asset.Size <= 0 || asset.Size > 2L * 1024 * 1024 * 1024 || asset.Sha256.Length != 64 || !asset.Sha256.All(Uri.IsHexDigit)) throw new InvalidDataException("更新包元数据错误。");
    }
    public async Task<string> DownloadAsync(AvailableUpdate update, CancellationToken cancellationToken = default)
    {
        var asset = update.Asset; ValidateAsset(asset, update.Manifest.Version);
        var directory = Path.Combine(Program.DataDirectory, "Updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, asset.FileName);
        try
        {
            using var response = await Client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long size && size != asset.Size) throw new InvalidDataException("更新包长度不符。");
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920]; long total = 0; int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read; if (total > asset.Size) throw new InvalidDataException("更新包超出声明长度。");
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
                if (total != asset.Size) throw new InvalidDataException("更新包下载不完整。");
            }
            await using var file = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
            if (!hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新包 SHA256 校验失败。");
            return path;
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
    }
    // Call only from an explicit user action after DownloadAsync succeeds.
    public static void OpenInstaller(string verifiedPath) => Process.Start(new ProcessStartInfo(verifiedPath) { UseShellExecute = true });
}
