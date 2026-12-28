using MedLedger.Core.Ports;

namespace MedLedger.Infrastructure.Storage;

public sealed class AppPaths : IAppPaths
{
    public string RootDirectory { get; }
    public string DataDirectory => Path.Combine(RootDirectory, "data");
    public string DatabasePath => Path.Combine(DataDirectory, "medledger.db");
    public string ReportsDirectory => Path.Combine(RootDirectory, "reports");
    public string AssetsDirectory => Path.Combine(RootDirectory, "assets");
    public string LogsDirectory => Path.Combine(RootDirectory, "logs");

    public AppPaths(bool isDevelopment = false)
    {
        var folderName = isDevelopment ? "MedLedger-Dev" : "MedLedger";
        RootDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            folderName);
        EnsureDirectories();
    }

    public AppPaths(string customRootDirectory)
    {
        RootDirectory = customRootDirectory;
        EnsureDirectories();
    }

    private void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ReportsDirectory);
        Directory.CreateDirectory(AssetsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    public string ResolveRelative(string relativePath)
        => Path.GetFullPath(Path.Combine(RootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
}
