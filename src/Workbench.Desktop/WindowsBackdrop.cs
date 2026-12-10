using System.Runtime.InteropServices;

namespace Workbench.Desktop;

/// <summary>
/// Win32 accent fallback for Windows 10, where Avalonia's AcrylicBlur hint can resolve to None.
/// Applies the undocumented SetWindowCompositionAttribute accent policy (blur/acrylic) to the
/// window so the translucent terminal area shows the blurred desktop, Windows Terminal style.
/// </summary>
internal static class WindowsBackdrop
{
    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentBlurBehind = 3;
    private const int AccentAcrylicBlurBehind = 4;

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
            var policy = new AccentPolicy();
            Marshal.StructureToPtr(policy, buffer, false);
            var data = new WindowCompositionAttributeData { Attribute = WcaAccentPolicy, Data = buffer, SizeOfData = size };
            if (GetWindowCompositionAttribute(hwnd, ref data) == 0) return -1;
            var result = Marshal.PtrToStructure<AccentPolicy>(data.Data);
            return result.AccentState;
        }
        catch (Exception) { return -1; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Returns true when the system accepted the accent policy.</summary>
    public static bool Apply(IntPtr hwnd, string material, byte alpha, byte red, byte green, byte blue)
    {
        if (hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return false;
        var state = material switch
        {
            "acrylic" or "mica" => AccentAcrylicBlurBehind,
            "blur" => AccentBlurBehind,
            _ => AccentDisabled
        };
        // GradientColor is 0xAABBGGRR; keep the tint subtle so terminal text stays readable.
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
