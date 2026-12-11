using System.Runtime.InteropServices;

namespace Workbench.Desktop;

/// <summary>
/// Owns the window backdrop material.
///
/// Avalonia's WinUI compositor can draw an acrylic brush itself, but that brush is built from the desktop
/// wallpaper: windows sitting in front of the wallpaper are never part of it, so a translucent TermFold
/// showed an unrecognisable blurred image instead of the window behind it. The material is therefore
/// requested from DWM here, the same way Windows Terminal does it:
///   * Windows 11 22H2+ (build 22621): DWMWA_SYSTEMBACKDROP_TYPE = acrylic/mica, i.e. the system backdrop
///     Windows Terminal uses through DesktopAcrylicController / MicaController.
///   * older Windows 10/11: the accent policy (SetWindowCompositionAttribute) with acrylic or blur, which
///     blurs whatever is behind the window, other windows included.
/// "transparent" requests no material at all, so the desktop and the windows behind stay perfectly sharp -
/// that is Windows Terminal with useAcrylic = false, its default.
/// </summary>
internal static class WindowsBackdrop
{
    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentBlurBehind = 3;
    private const int AccentAcrylicBlurBehind = 4;

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmSystemBackdropNone = 1;
    private const int DwmSystemBackdropMica = 2;
    private const int DwmSystemBackdropAcrylic = 3;

    /// <summary>The path used by the last <see cref="Apply"/> call ("dwm", "accent", "none", ...).</summary>
    internal static string LastPath { get; private set; } = "unset";

    /// <summary>DWMWA_SYSTEMBACKDROP_TYPE arrived with Windows 11 22H2; older builds only have the accent.</summary>
    private static bool SystemBackdropSupported =>
        OperatingSystem.IsWindows() && Environment.OSVersion.Version.Build >= 22621;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    private static extern int GetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Extended window style; WS_EX_NOREDIRECTIONBITMAP (0x200000) means DirectComposition is in use.</summary>
    public static long ExtendedStyle(IntPtr hwnd) => hwnd == IntPtr.Zero ? 0 : GetWindowLongPtr(hwnd, -20).ToInt64();

    /// <summary>Reads back the accent state actually stored on the window (4 acrylic, 3 blur, 0 disabled).</summary>
    public static int ReadAccentState(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return -1;
        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new AccentPolicy(), buffer, false);
            var data = new WindowCompositionAttributeData { Attribute = WcaAccentPolicy, Data = buffer, SizeOfData = size };
            if (GetWindowCompositionAttribute(hwnd, ref data) == 0) return -1;
            return Marshal.PtrToStructure<AccentPolicy>(data.Data).AccentState;
        }
        catch (Exception) { return -1; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>
    /// Applies one material and returns the path that served it, so the caller can log a single line and
    /// tests can assert that no second material stayed active. <paramref name="material"/> is one of
    /// "acrylic", "mica", "blur", "transparent" or "off".
    /// </summary>
    public static string Apply(IntPtr hwnd, string material, bool dark, byte tint, byte red, byte green, byte blue)
    {
        if (hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return LastPath = "unsupported";
        SetDarkMode(hwnd, dark);
        if (material is not ("acrylic" or "mica" or "blur"))
        {
            // "transparent" and "off" must not leave a material alive, otherwise the window keeps a haze
            // that the user cannot switch off from the settings page.
            SetSystemBackdrop(hwnd, DwmSystemBackdropNone);
            ApplyAccent(hwnd, AccentDisabled, 0, 0, 0, 0);
            return LastPath = "none";
        }
        // "blur" is the plain Win32 gaussian: DWM's acrylic adds its own saturation and noise on top, and a
        // user picking "模糊" asked for blur without the extra tint.
        if (SystemBackdropSupported && material is "acrylic" or "mica")
        {
            SetSystemBackdrop(hwnd, material == "mica" ? DwmSystemBackdropMica : DwmSystemBackdropAcrylic);
            ApplyAccent(hwnd, AccentDisabled, 0, 0, 0, 0);
            return LastPath = "dwm";
        }
        SetSystemBackdrop(hwnd, DwmSystemBackdropNone);
        var state = material == "blur" ? AccentBlurBehind : AccentAcrylicBlurBehind;
        return LastPath = ApplyAccent(hwnd, state, tint, red, green, blue) ? "accent" : "accent-failed";
    }

    private static void SetDarkMode(IntPtr hwnd, bool dark)
    {
        try
        {
            var value = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        }
        catch (Exception) { /* dwmapi is missing only on unsupported Windows versions */ }
    }

    private static void SetSystemBackdrop(IntPtr hwnd, int type)
    {
        if (!SystemBackdropSupported) return;
        try
        {
            DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref type, sizeof(int));
        }
        catch (Exception) { }
    }

    /// <summary>Returns true when the system accepted the accent policy.</summary>
    private static bool ApplyAccent(IntPtr hwnd, int state, byte alpha, byte red, byte green, byte blue)
    {
        // GradientColor is 0xAABBGGRR. The tint stays light because the surface brushes already carry the
        // palette colour at the requested opacity; the accent only has to supply the blur behind them.
        var gradient = (alpha << 24) | (blue << 16) | (green << 8) | red;
        var policy = new AccentPolicy { AccentState = state, AccentFlags = 2, GradientColor = gradient, AnimationId = 0 };
        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, buffer, false);
            var data = new WindowCompositionAttributeData { Attribute = WcaAccentPolicy, Data = buffer, SizeOfData = size };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        catch (Exception) { return false; }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
