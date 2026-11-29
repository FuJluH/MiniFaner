using System.Security.Cryptography;
using MiniFaner.Core.Config;

namespace MiniFaner.Core.Hardware;

public static class ModuleLocator
{
    public const string ModuleFileName = "LpcIO.bin";
    public const int MinimumModuleBytes = 1024;
    public const int MaximumModuleBytes = 1048576;
    public const string ExpectedSha256 = "b3896a1cab0d808fca31fe2ebcae045d59dac690da87b17c858bb8da357eb45e";
    public const string OverrideVariable = "MINIFANER_MODULE";

    public static string LastError { get; private set; } = string.Empty;

    public static string? Find()
    {
        LastError = string.Empty;
        List<string> rejections = new();

        string? overridden = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            if (Verify(overridden, out string overrideError))
            {
                return overridden;
            }

            if (!string.IsNullOrEmpty(overrideError))
            {
                rejections.Add(overrideError);
            }
        }

        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "modules", ModuleFileName),
            Path.Combine(AppContext.BaseDirectory, ModuleFileName),
            Path.Combine(AppPaths.ApplicationDirectory, "modules", ModuleFileName),
        };

        foreach (string candidate in candidates)
        {
            if (Verify(candidate, out string error))
            {
                return candidate;
            }

            if (!string.IsNullOrEmpty(error))
            {
                rejections.Add(error);
            }
        }

        LastError = rejections.Count == 0
            ? "модуль " + ModuleFileName + " не найден, ожидаемая SHA-256 " + ExpectedSha256 + ", размер " + MinimumModuleBytes + ".." + MaximumModuleBytes + " байт"
            : string.Join("; ", rejections);
        return null;
    }

    public static bool Verify(string? path, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < MinimumModuleBytes || stream.Length > MaximumModuleBytes)
            {
                error = Rejection(path) + ", размер " + stream.Length + " байт вне диапазона " + MinimumModuleBytes + ".." + MaximumModuleBytes;
                return false;
            }

            string actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                error = Rejection(path) + ", SHA-256 " + actual + " не совпадает с ожидаемой " + ExpectedSha256;
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = Rejection(path) + ", " + ex.Message;
            return false;
        }
    }

    static string Rejection(string path)
    {
        return "модуль " + path + " отклонён, ожидается SHA-256 " + ExpectedSha256;
    }
}
