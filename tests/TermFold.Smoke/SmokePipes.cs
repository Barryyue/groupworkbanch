/// <summary>
/// Unix named pipes are unix domain sockets under the temp directory, and that path must stay below
/// 104 characters. A full GUID plus a descriptive prefix overflowed on macOS runners, so the tests
/// use short unique names and check the resulting socket path.
/// </summary>
internal static class SmokePipes
{
    private const int SuffixLength = 10;

    public static string New(string kind)
    {
        var name = $"tf-{kind}-{Guid.NewGuid():N}"[..(3 + kind.Length + 1 + SuffixLength)];
        EnsureUsable(name);
        return name;
    }

    /// <summary>Checks the name still fits the platform socket path limit (macOS/Linux).</summary>
    public static void EnsureUsable(string name)
    {
        if (OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + name);
        if (path.Length > 104)
            throw new InvalidOperationException($"Pipe name '{name}' maps to a socket path that is too long ({path.Length}): {path}");
    }
}
