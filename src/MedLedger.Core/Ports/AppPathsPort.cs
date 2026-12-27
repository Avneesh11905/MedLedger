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
