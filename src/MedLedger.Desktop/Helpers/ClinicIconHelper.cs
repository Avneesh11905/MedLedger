using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MedLedger.Core.Ports;
using SkiaSharp;

namespace MedLedger.Desktop.Helpers;

public static class ClinicIconHelper
{
    private const string DefaultIconUri = "avares://MedLedger.Desktop/Assets/medledger.ico";
    private const string IconFilePrefix = "clinic-logo-";
    private const string IconMetaFileName = "clinic-logo.icon-meta";
    private const int MaxStoredLogoDimension = 512;
    private static readonly int[] IcoSizes = [16, 32, 48, 256];

    public static readonly string[] BadgeOptions = ["TRANSPARENT", "NAVY", "WHITE"];

    public static string NormalizeBadge(string? badge)
        => badge?.Trim().ToUpperInvariant() switch
        {
            "NAVY" => "NAVY",
            "WHITE" => "WHITE",
            _ => "TRANSPARENT"
        };

    public static string BadgeBackgroundHex(string? badge) => NormalizeBadge(badge) switch
    {
        "NAVY" => "#0F172A",
        "WHITE" => "#FFFFFF",
        _ => "#F8FAFC"
    };

    /// <summary>
    /// Returns a content+badge-hashed icon path (e.g. clinic-logo-a1b2c3d4.ico) so Windows Explorer
    /// never serves a stale cached taskbar/shortcut icon when a clinic changes its logo or badge style.
    /// </summary>
    public static string GetCustomIconPath(IAppPaths paths, string imagePath, string? badge = null)
    {
        var normalized = NormalizeBadge(badge);
        var imgBytes = File.ReadAllBytes(imagePath);
        var badgeBytes = Encoding.UTF8.GetBytes($"|{normalized}");
        var combined = new byte[imgBytes.Length + badgeBytes.Length];
        Buffer.BlockCopy(imgBytes, 0, combined, 0, imgBytes.Length);
        Buffer.BlockCopy(badgeBytes, 0, combined, imgBytes.Length, badgeBytes.Length);
        var hash = Convert.ToHexString(SHA256.HashData(combined))[..8].ToLowerInvariant();
        return Path.Combine(paths.AssetsDirectory, $"{IconFilePrefix}{hash}.ico");
    }

    private static void DeleteOldIconFiles(IAppPaths paths, string? keepFullPath = null)
    {
        if (!Directory.Exists(paths.AssetsDirectory)) return;
        foreach (var old in Directory.GetFiles(paths.AssetsDirectory, "clinic-logo*.ico"))
        {
            if (keepFullPath is not null && string.Equals(Path.GetFullPath(old), Path.GetFullPath(keepFullPath), StringComparison.OrdinalIgnoreCase))
                continue;
            try { File.Delete(old); } catch { }
        }
    }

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

    public static WindowIcon? LoadWindowIconFromIco(string icoPath)
    {
        try
        {
            if (!File.Exists(icoPath)) return null;
            using var stream = File.OpenRead(icoPath);
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }

    public static WindowIcon? CreateWindowIcon(string imagePath, string? badge = null)
    {
        try
        {
            var png = RenderBadgePngBytes(imagePath, 256, badge);
            using var ms = new MemoryStream(png);
            return new WindowIcon(ms);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Copies (and resizes down to max 512px) the selected logo into the clinic assets folder,
    /// removes stale clinic-logo* files, and generates a multi-size hashed clinic-logo-{hash}.ico.
    /// </summary>
    public static string SaveClinicLogo(string sourceFilePath, IAppPaths paths, string? badge = null)
    {
        var ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = ".png";

        Directory.CreateDirectory(paths.AssetsDirectory);

        var resizedBytes = TryResizeLogoToPng(sourceFilePath, MaxStoredLogoDimension);
        var fileName = resizedBytes is not null ? "clinic-logo.png" : $"clinic-logo{ext}";
        var destAbs = Path.Combine(paths.AssetsDirectory, fileName);

        foreach (var existing in Directory.GetFiles(paths.AssetsDirectory, "clinic-logo*"))
        {
            if (!string.Equals(Path.GetFullPath(existing), Path.GetFullPath(destAbs), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(existing); } catch { }
            }
        }

        if (resizedBytes is not null)
        {
            File.WriteAllBytes(destAbs, resizedBytes);
        }
        else if (!string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(destAbs), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceFilePath, destAbs, overwrite: true);
        }

        var icoPath = GetCustomIconPath(paths, destAbs, badge);
        TryGenerateIconFile(destAbs, icoPath, badge);
        WriteIconMeta(paths, destAbs, badge, icoPath);

        return $"assets/{fileName}";
    }

    private static byte[]? TryResizeLogoToPng(string sourceFilePath, int maxDim)
    {
        try
        {
            using var decoded = SKBitmap.Decode(sourceFilePath);
            if (decoded is null || (decoded.Width <= maxDim && decoded.Height <= maxDim))
                return null;

            var scale = Math.Min((float)maxDim / decoded.Width, (float)maxDim / decoded.Height);
            var targetW = Math.Max(1, (int)Math.Round(decoded.Width * scale));
            var targetH = Math.Max(1, (int)Math.Round(decoded.Height * scale));
            var info = new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var resized = decoded.Resize(info, SKFilterQuality.High);
            if (resized is null) return null;

            using var img = SKImage.FromBitmap(resized);
            using var data = img.Encode(SKEncodedImageFormat.Png, 92);
            return data.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public static void RemoveClinicLogo(IAppPaths paths)
    {
        if (Directory.Exists(paths.AssetsDirectory))
        {
            foreach (var existing in Directory.GetFiles(paths.AssetsDirectory, "clinic-logo*"))
            {
                try { File.Delete(existing); } catch { }
            }
        }
    }

    /// <summary>
    /// Returns the cached .ico path using file size/timestamp/badge metadata (avoiding SHA-256 reads
    /// and PNG pixel scans on normal launches). Regenerates only when inputs change or .ico is missing.
    /// </summary>
    public static (string IcoPath, bool Regenerated) EnsureVersionedIcon(IAppPaths paths, string imagePath, string? badge = null)
    {
        var normalized = NormalizeBadge(badge);
        var info = new FileInfo(imagePath);
        if (!info.Exists)
            return ("", false);

        var metaPath = Path.Combine(paths.AssetsDirectory, IconMetaFileName);
        var keyPrefix = $"{info.Length}|{info.LastWriteTimeUtc.Ticks}|{normalized}|";

        if (File.Exists(metaPath))
        {
            try
            {
                var content = File.ReadAllText(metaPath).Trim();
                if (content.StartsWith(keyPrefix, StringComparison.Ordinal))
                {
                    var icoName = content[keyPrefix.Length..];
                    var cachedIco = Path.Combine(paths.AssetsDirectory, icoName);
                    if (!string.IsNullOrWhiteSpace(icoName) && File.Exists(cachedIco))
                        return (cachedIco, false);
                }
            }
            catch { }
        }

        var icoPath = GetCustomIconPath(paths, imagePath, normalized);
        var regenerated = false;
        if (!File.Exists(icoPath))
        {
            DeleteOldIconFiles(paths, icoPath);
            TryGenerateIconFile(imagePath, icoPath, normalized);
            regenerated = true;
        }

        WriteIconMeta(paths, imagePath, normalized, icoPath);
        return (icoPath, regenerated);
    }

    private static void WriteIconMeta(IAppPaths paths, string imagePath, string? badge, string icoPath)
    {
        try
        {
            var info = new FileInfo(imagePath);
            if (!info.Exists || !File.Exists(icoPath)) return;
            var metaPath = Path.Combine(paths.AssetsDirectory, IconMetaFileName);
            File.WriteAllText(metaPath, $"{info.Length}|{info.LastWriteTimeUtc.Ticks}|{NormalizeBadge(badge)}|{Path.GetFileName(icoPath)}");
        }
        catch { }
    }

    private static void TryGenerateIconFile(string imagePath, string outputIcoPath, string? badge)
    {
        try
        {
            if (!File.Exists(imagePath)) return;
            var entries = IcoSizes.Select(sz => (sz, sz, RenderBadgePngBytes(imagePath, sz, badge))).ToArray();
            WriteIcoBytes(entries, outputIcoPath);
        }
        catch { }
    }

    internal static byte[] RenderBadgePngBytes(string imagePath, int size, string? badge)
    {
        var mode = NormalizeBadge(badge);
        using var decoded = SKBitmap.Decode(imagePath);
        if (decoded is null)
        {
            using var fs = File.OpenRead(imagePath);
            using var fallbackBmp = new Bitmap(fs);
            var scale = Math.Min((double)size / Math.Max(1, fallbackBmp.PixelSize.Width), (double)size / Math.Max(1, fallbackBmp.PixelSize.Height));
            var target = new PixelSize(
                Math.Max(1, (int)Math.Round(fallbackBmp.PixelSize.Width * scale)),
                Math.Max(1, (int)Math.Round(fallbackBmp.PixelSize.Height * scale)));
            using var scaled = fallbackBmp.CreateScaledBitmap(target, BitmapInterpolationMode.HighQuality);
            using var ms = new MemoryStream();
            scaled.Save(ms);
            return ms.ToArray();
        }

        // Tight alpha bounding box crop (so logos with large empty margins fill the icon nicely).
        var crop = FindContentBounds(decoded);

        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var s = (float)size;
        var logoScale = 0.92f;
        var innerW = s;
        var pad = 0f;

        if (mode is "NAVY" or "WHITE")
        {
            pad = s * 0.04f;
            innerW = s - (pad * 2f);
            var radius = innerW * 0.22f;
            var rect = new SKRect(pad, pad, pad + innerW, pad + innerW);

            using var bgPaint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = mode == "NAVY" ? new SKColor(15, 23, 42) : SKColors.White
            };
            canvas.DrawRoundRect(rect, radius, radius, bgPaint);

            if (mode == "WHITE")
            {
                using var borderPaint = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = Math.Max(1f, s * 0.014f),
                    Color = new SKColor(203, 213, 225)
                };
                canvas.DrawRoundRect(rect, radius, radius, borderPaint);
            }

            logoScale = 0.80f;
        }

        var maxDraw = innerW * logoScale;
        var fitScale = Math.Min(maxDraw / Math.Max(1f, crop.Width), maxDraw / Math.Max(1f, crop.Height));
        var dw = crop.Width * fitScale;
        var dh = crop.Height * fitScale;
        var dest = new SKRect((s - dw) / 2f, (s - dh) / 2f, (s + dw) / 2f, (s + dh) / 2f);

        using var img = SKImage.FromBitmap(decoded);
        using var imgPaint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
        canvas.DrawImage(img, crop, dest, imgPaint);

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKRect FindContentBounds(SKBitmap bmp)
    {
        var step = Math.Max(1, Math.Max(bmp.Width, bmp.Height) / 256);
        var minX = bmp.Width;
        var minY = bmp.Height;
        var maxX = -1;
        var maxY = -1;

        for (var y = 0; y < bmp.Height; y += step)
        {
            for (var x = 0; x < bmp.Width; x += step)
            {
                if (bmp.GetPixel(x, y).Alpha > 20)
                {
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY)
            return new SKRect(0, 0, bmp.Width, bmp.Height);

        return new SKRect(minX, minY, Math.Min(bmp.Width, maxX + step), Math.Min(bmp.Height, maxY + step));
    }

    internal static void WriteIcoBytes((int Width, int Height, byte[] Bytes)[] entries, string outputIcoPath)
    {
        var dir = Path.GetDirectoryName(outputIcoPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var fs = File.Create(outputIcoPath);
        using var bw = new BinaryWriter(fs);

        bw.Write((ushort)0); // reserved
        bw.Write((ushort)1); // type: 1 = ICO
        bw.Write((ushort)entries.Length);

        var offset = 6 + (16 * entries.Length);
        foreach (var (width, height, bytes) in entries)
        {
            bw.Write(width >= 256 ? (byte)0 : (byte)width);
            bw.Write(height >= 256 ? (byte)0 : (byte)height);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((ushort)1);
            bw.Write((ushort)32);
            bw.Write((uint)bytes.Length);
            bw.Write((uint)offset);
            offset += bytes.Length;
        }

        foreach (var (_, _, bytes) in entries)
            bw.Write(bytes);
    }

    public static void SyncFromCachedMetaIfAvailable()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var assetsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MedLedger", "assets");
            var metaPath = Path.Combine(assetsDir, IconMetaFileName);
            if (File.Exists(metaPath))
            {
                var parts = File.ReadAllText(metaPath).Trim().Split('|');
                if (parts.Length == 4 && !string.IsNullOrWhiteSpace(parts[3]))
                {
                    var icoPath = Path.Combine(assetsDir, parts[3]);
                    if (File.Exists(icoPath))
                    {
                        SyncWindowsShortcutIcons(icoPath);
                        return;
                    }
                }
            }

            // Fallback: pick any existing hashed clinic-logo-*.ico in prod assets
            if (Directory.Exists(assetsDir))
            {
                var fallback = Directory.GetFiles(assetsDir, "clinic-logo-*.ico")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (fallback is not null)
                    SyncWindowsShortcutIcons(fallback);
            }
        }
        catch { }
    }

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
        catch { }
    }

    [SupportedOSPlatform("windows")]
    private static bool UpdateShortcutsCore(string? customIcoPath)
    {
#if DEBUG
        // Never rewrite installed production shortcuts from a debug build.
        return false;
#else
        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe)) return false;

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return false;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null) return false;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MedLedger.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MedLedger.lnk")
        };

        // Also cover pinned Taskbar shortcuts (Windows stores them separately from Start Menu).
        var taskbarDir = Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
        if (Directory.Exists(taskbarDir))
        {
            try
            {
                candidates.AddRange(Directory.GetFiles(taskbarDir, "MedLedger*.lnk"));
            }
            catch { }
        }

        var anyChanged = false;
        foreach (var lnkPath in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(lnkPath)) continue;

            dynamic shortcut = shell.CreateShortcut(lnkPath);
            string targetPath = shortcut.TargetPath ?? string.Empty;
            if (string.IsNullOrWhiteSpace(targetPath))
                continue;

            // Only update shortcuts that point to this exact running executable.
            try
            {
                if (!string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            catch
            {
                continue;
            }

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
#endif
    }

    private const int ShcneAssocChanged = 0x08000000;
    private const int ShcnfIdList = 0x0000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
