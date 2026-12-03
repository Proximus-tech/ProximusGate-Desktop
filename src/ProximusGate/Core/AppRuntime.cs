namespace ProximusGate.Core;

public static class AppRuntime
{
    public static bool IsPortable { get; }
    public static string ExecutableDirectory { get; }
    public static string DataDirectory { get; }

    static AppRuntime()
    {
        var exePath = Environment.ProcessPath;
        var exeDir = !string.IsNullOrWhiteSpace(exePath)
            ? Path.GetDirectoryName(exePath)
            : AppContext.BaseDirectory;
        ExecutableDirectory = string.IsNullOrWhiteSpace(exeDir) ? AppContext.BaseDirectory : exeDir;

        var exeName = !string.IsNullOrWhiteSpace(exePath) ? Path.GetFileName(exePath) : string.Empty;
        bool portableByFlag = File.Exists(Path.Combine(ExecutableDirectory, "portable.flag"));
        bool portableByName = exeName.Contains("portable", StringComparison.OrdinalIgnoreCase);

#if PORTABLE
        IsPortable = true;
#else
        IsPortable = portableByFlag || portableByName;
#endif

        DataDirectory = IsPortable
            ? Path.Combine(ExecutableDirectory, "ProximusGate_Data")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ProximusGate"
            );
    }
}
