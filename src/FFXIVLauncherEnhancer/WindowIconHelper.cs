using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FFXIVLauncherEnhancer;

/// <summary>
/// Applies the icon embedded in the executable without using a WPF pack URI.
/// All failures are intentionally non-fatal so icon loading can never prevent startup.
/// </summary>
internal static class WindowIconHelper
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconEx(
        string lpszFile,
        int nIconIndex,
        [Out] nint[]? phiconLarge,
        [Out] nint[]? phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    public static void TryApply(Window window)
    {
        nint[] largeIcons = new[] { nint.Zero };
        nint[] smallIcons = new[] { nint.Zero };

        try
        {
            var executablePath = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executablePath))
                return;

            var extracted = ExtractIconEx(executablePath, 0, largeIcons, smallIcons, 1);
            if (extracted == 0)
                return;

            var iconHandle = smallIcons[0] != nint.Zero ? smallIcons[0] : largeIcons[0];
            if (iconHandle == nint.Zero)
                return;

            var iconSource = Imaging.CreateBitmapSourceFromHIcon(
                iconHandle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());

            iconSource.Freeze();
            window.Icon = iconSource;
        }
        catch
        {
            // Icon rendering is cosmetic. Never allow it to block application startup.
        }
        finally
        {
            if (largeIcons[0] != nint.Zero)
                _ = DestroyIcon(largeIcons[0]);

            if (smallIcons[0] != nint.Zero)
                _ = DestroyIcon(smallIcons[0]);
        }
    }
}
