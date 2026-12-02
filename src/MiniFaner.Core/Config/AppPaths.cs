namespace MiniFaner.Core.Config;

public static class AppPaths
{
    public const string ProductName = "MiniFaner";
    public const string DataOverrideVariable = "MINIFANER_DATA";

    static readonly bool Shared;
    static readonly string Root;

    static AppPaths()
    {
        string? overridden = Environment.GetEnvironmentVariable(DataOverrideVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            Root = overridden;
            Shared = false;
            return;
        }

        string baseDirectory = AppContext.BaseDirectory;
        if (IsProtected(baseDirectory))
        {
            Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductName);
            Shared = true;
            return;
        }

        Root = baseDirectory;
        Shared = false;
    }

    public static bool IsDataRootOverridden => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataOverrideVariable));

    public static bool IsDataRootShared => Shared;

    public static string DataRoot => Root;

    public static string ConfigFile => Path.Combine(DataRoot, "config.json");

    public static string ProfilesDirectory => Path.Combine(DataRoot, "profiles");

    public static string ModelsDirectory => Path.Combine(DataRoot, "models");

    public static string LogsDirectory => Path.Combine(DataRoot, "logs");

    public static string LogFile => Path.Combine(LogsDirectory, "service.log");

    public static string AppLogFile => Path.Combine(LogsDirectory, "app.log");

    public static string DiagnosticsDirectory => Path.Combine(DataRoot, "diagnostics");

    public static string ModelVerifyFile => Path.Combine(DataRoot, "model-verify.json");

    public static string ApplicationDirectory => AppContext.BaseDirectory;

    public static string SharedDataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductName);

    public static bool IsProtectedPath(string path) => IsProtected(path);

    public static string PipeName => "minifaner";

    public static string PipePath => @"\\.\pipe\minifaner";

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    static bool IsProtected(string path)
    {
        return IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
            || IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86))
            || IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
