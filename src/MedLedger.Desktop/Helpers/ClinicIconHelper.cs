using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MedLedger.Core.Ports;

namespace MedLedger.Desktop.Helpers;

public static class ClinicIconHelper
{
    private const string DefaultIconUri = "avares://MedLedger.Desktop/Assets/medledger.ico";
    private const string IconFileName = "clinic-logo.ico";
    private static readonly int[] IcoSizes = [16, 32, 48, 256];

    public static string GetCustomIconPath(IAppPaths paths)
        => Path.Combine(paths.AssetsDirectory, IconFileName);

    public static Task<string?> PickLogoFileAsync(IFileDialogService dialogs)
        => dialogs.PickOpenFileAsync("Select Clinic Logo", "Image Files", "*.png", "*.jpg", "*.jpeg", "*.webp");

    public static WindowIcon? LoadDefaultWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(DefaultIconUri));
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }

    public static WindowIcon? CreateWindowIcon(Bitmap source)
    {
        try
        {
            var (_, png) = EncodeScaledPng(source, 256);
            using var ms = new MemoryStream(png);
            return new WindowIcon(ms);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Copies the selected logo into the clinic assets folder, removes stale clinic-logo.* files,
    /// generates a multi-size clinic-logo.ico, and syncs Windows shortcuts to it.
    /// Returns the relative path to store in SettingsKeys.ClinicLogoPath.
    /// </summary>
    public static string SaveClinicLogo(string sourceFilePath, IAppPaths paths)
    {
        var ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = ".png";

        Directory.CreateDirectory(paths.AssetsDirectory);

        var fileName = $"clinic-logo{ext}";
        var destAbs = Path.Combine(paths.AssetsDirectory, fileName);

        // Remove older logo variants with different extensions (and old .ico before regenerating).
        foreach (var existing in Directory.GetFiles(paths.AssetsDirectory, "clinic-logo.*"))
        {
            if (!string.Equals(Path.GetFullPath(existing), Path.GetFullPath(destAbs), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(existing); } catch { }
            }
        }

        if (!string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(destAbs), StringComparison.OrdinalIgnoreCase))
            File.Copy(sourceFilePath, destAbs, overwrite: true);

        var icoPath = GetCustomIconPath(paths);
        TryGenerateIconFile(destAbs, icoPath);

        return $"assets/{fileName}";
    }

    public static void RemoveClinicLogo(IAppPaths paths)
    {
        if (Directory.Exists(paths.AssetsDirectory))
        {
            foreach (var existing in Directory.GetFiles(paths.AssetsDirectory, "clinic-logo.*"))
            {
                try { File.Delete(existing); } catch { }
            }
        }
    }

    private static void TryGenerateIconFile(string imagePath, string outputIcoPath)
    {
        try
        {
            if (!File.Exists(imagePath)) return;
            using var fs = File.OpenRead(imagePath);
            using var bmp = new Bitmap(fs);
            WriteMultiSizeIco(bmp, outputIcoPath);
        }
        catch { }
    }

    public static void WriteMultiSizeIco(Bitmap source, string outputIcoPath)
    {
        var entries = IcoSizes.Select(sz =>
        {
            var (actualSize, bytes) = EncodeScaledPng(source, sz);
            return (actualSize.Width, actualSize.Height, Bytes: bytes);
        }).ToArray();
        WriteIcoBytes(entries, outputIcoPath);
    }

    internal static void WriteIcoBytes((int Width, int Height, byte[] Bytes)[] entries, string outputIcoPath)
    {
        var dir = Path.GetDirectoryName(outputIcoPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var fs = File.Create(outputIcoPath);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0); // reserved
        bw.Write((ushort)1); // type: 1 = ICO
        bw.Write((ushort)entries.Length);

        var offset = 6 + (16 * entries.Length);
        foreach (var (width, height, bytes) in entries)
        {
            bw.Write(width >= 256 ? (byte)0 : (byte)width);
            bw.Write(height >= 256 ? (byte)0 : (byte)height);
            bw.Write((byte)0);           // color palette
            bw.Write((byte)0);           // reserved
            bw.Write((ushort)1);         // color planes
            bw.Write((ushort)32);        // bits per pixel
            bw.Write((uint)bytes.Length);
            bw.Write((uint)offset);
            offset += bytes.Length;
        }

        foreach (var (_, _, bytes) in entries)
            bw.Write(bytes);
    }

    private static (PixelSize Size, byte[] Bytes) EncodeScaledPng(Bitmap source, int maxEdge)
    {
        var srcSize = source.PixelSize;
        var scale = Math.Min((double)maxEdge / Math.Max(1, srcSize.Width), (double)maxEdge / Math.Max(1, srcSize.Height));
        var targetSize = new PixelSize(
            Math.Max(1, (int)Math.Round(srcSize.Width * scale)),
            Math.Max(1, (int)Math.Round(srcSize.Height * scale)));

        using var scaled = source.CreateScaledBitmap(targetSize, BitmapInterpolationMode.HighQuality);
        using var ms = new MemoryStream();
        scaled.Save(ms);
        return (targetSize, ms.ToArray());
    }

    /// <summary>
    /// Updates MedLedger Start Menu & Desktop shortcuts on Windows to point to the clinic's .ico
    /// (or resets them back to the executable's embedded icon when customIcoPath is null).
    /// Safe no-op on non-Windows OSes or when shortcuts don't exist.
    /// </summary>
    public static void SyncWindowsShortcutIcons(string? customIcoPath)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var useCustom = !string.IsNullOrWhiteSpace(customIcoPath) && File.Exists(customIcoPath);
            var changed = UpdateShortcutsCore(useCustom ? customIcoPath : null);
            if (changed)
                SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Never disrupt startup or Settings if Explorer shortcuts are unavailable/locked.
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool UpdateShortcutsCore(string? customIcoPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return false;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null) return false;

        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MedLedger.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MedLedger.lnk")
        };

        var anyChanged = false;
        foreach (var lnkPath in candidates)
        {
            if (!File.Exists(lnkPath)) continue;

            dynamic shortcut = shell.CreateShortcut(lnkPath);
            string targetPath = shortcut.TargetPath ?? string.Empty;
            if (!targetPath.EndsWith("MedLedger.Desktop.exe", StringComparison.OrdinalIgnoreCase))
                continue;

            var desiredIcon = customIcoPath is not null
                ? $"{customIcoPath},0"
                : $"{targetPath},0";

            string currentIcon = shortcut.IconLocation ?? string.Empty;
            if (string.Equals(currentIcon, desiredIcon, StringComparison.OrdinalIgnoreCase))
                continue;

            shortcut.IconLocation = desiredIcon;
            shortcut.Save();
            anyChanged = true;
        }

        return anyChanged;
    }

    private const int ShcneAssocChanged = 0x08000000;
    private const int ShcnfIdList = 0x0000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
