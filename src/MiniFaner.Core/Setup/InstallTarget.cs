using MiniFaner.Core.Config;

namespace MiniFaner.Core.Setup;

public static class InstallTarget
{
    public const string ProductFolderName = AppPaths.ProductName;
    public const string ServiceExecutableName = "MiniFanerSvc.exe";
    public const string AppExecutableName = "MiniFaner.exe";
    public const string SetupExecutableName = "MiniFanerSetup.exe";
    public const string ModuleFolderName = "modules";
    public const string ModuleFileName = "LpcIO.bin";
    public const string DocsFolderName = "docs";
    public const string ReadmeFileName = "README.md";

    public const string FailureEmpty = "empty";
    public const string FailureNotRooted = "not_rooted";
    public const string FailureNetwork = "network";
    public const string FailureDriveRoot = "drive_root";
    public const string FailureForbidden = "forbidden";
    public const string FailureInvalid = "invalid";

    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), ProductFolderName);

    public static string SharedDataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductFolderName);

    public static string EffectiveDataRoot(bool portable, bool installed, string localRoot)
    {
        return portable || !installed ? localRoot : SharedDataRoot;
    }

    public static bool TryNormalize(string? candidate, out string path, out string code, out string detail)
    {
        path = string.Empty;
        code = FailureEmpty;
        detail = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim();
        if (trimmed.Contains('"') || trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            code = FailureInvalid;
            detail = trimmed;
            return false;
        }

        if (!Path.IsPathRooted(trimmed))
        {
            code = FailureNotRooted;
            detail = trimmed;
            return false;
        }

        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            code = FailureNetwork;
            detail = trimmed;
            return false;
        }

        string trimmedRoot = Path.GetPathRoot(trimmed) ?? string.Empty;
        if (trimmedRoot.Length == 2 && trimmed.Length > 2)
        {
            code = FailureNotRooted;
            detail = trimmed;
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(trimmed);
        }
        catch (Exception ex)
        {
            code = FailureInvalid;
            detail = ex.Message;
            return false;
        }

        string root = Path.GetPathRoot(full) ?? string.Empty;
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            code = FailureNetwork;
            detail = full;
            return false;
        }

        if (full.Length > root.Length)
        {
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        if (full.Length == root.Length || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            code = FailureDriveRoot;
            detail = full;
            return false;
        }

        foreach (string forbidden in ForbiddenRoots())
        {
            if (IsUnder(full, forbidden))
            {
                code = FailureForbidden;
                detail = forbidden;
                return false;
            }
        }

        path = full;
        code = string.Empty;
        return true;
    }

    static IEnumerable<string> ForbiddenRoots()
    {
        List<string> roots = new();
        Add(roots, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        Add(roots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Add(roots, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Add(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments));
        Add(roots, Path.GetTempPath());
        return roots;
    }

    static void Add(List<string> roots, string root)
    {
        if (!string.IsNullOrWhiteSpace(root))
        {
            roots.Add(root);
        }
    }

    public static bool IsUnderPath(string path, string root) => IsUnder(path, root);

    static bool IsUnder(string path, string root)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
