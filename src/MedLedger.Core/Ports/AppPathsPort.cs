namespace MedLedger.Core.Ports;

public interface IAppPaths
{
    string RootDirectory { get; }
    string DataDirectory { get; }
    string DatabasePath { get; }
    string ReportsDirectory { get; }
    string AssetsDirectory { get; }
    string LogsDirectory { get; }
    string ResolveRelative(string relativePath);
}

public static class AppPathExtensions
{
    public static string? ResolveExistingPath(this IAppPaths paths, string? pathOrRelative)
    {
        if (string.IsNullOrWhiteSpace(pathOrRelative)) return null;
        var abs = Path.IsPathRooted(pathOrRelative) ? pathOrRelative : paths.ResolveRelative(pathOrRelative);
        return File.Exists(abs) ? abs : null;
    }
}
