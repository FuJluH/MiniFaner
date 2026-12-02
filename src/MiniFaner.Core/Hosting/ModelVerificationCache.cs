using System.Text.Json;
using MiniFaner.Core.Config;

namespace MiniFaner.Core.Hosting;

public sealed class ModelVerificationCache
{
    readonly string _path;
    readonly List<ModelVerificationEntry> _entries;

    ModelVerificationCache(string path, List<ModelVerificationEntry> entries)
    {
        _path = path;
        _entries = entries;
    }

    public static ModelVerificationCache Load(string path)
    {
        List<ModelVerificationEntry> entries = new();
        try
        {
            if (File.Exists(path))
            {
                List<ModelVerificationEntry>? loaded = JsonSerializer.Deserialize<List<ModelVerificationEntry>>(File.ReadAllText(path), ConfigStore.JsonOptions);
                if (loaded != null)
                {
                    foreach (ModelVerificationEntry entry in loaded)
                    {
                        if (!string.IsNullOrWhiteSpace(entry.ModelId))
                        {
                            entries.Add(entry);
                        }
                    }
                }
            }
        }
        catch
        {
        }

        return new ModelVerificationCache(path, entries);
    }

    public bool IsVerified(string modelId, int chipId, string ecVersion)
    {
        foreach (ModelVerificationEntry entry in _entries)
        {
            if (Matches(entry, modelId, chipId, ecVersion))
            {
                return true;
            }
        }

        return false;
    }

    public void Remember(string modelId, int chipId, string ecVersion)
    {
        _entries.RemoveAll(entry => string.Equals(entry.ModelId, modelId, StringComparison.OrdinalIgnoreCase));
        _entries.Add(new ModelVerificationEntry
        {
            ModelId = modelId,
            ChipId = chipId,
            EcVersion = ecVersion,
            VerifiedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
        });
        try
        {
            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            ConfigStore.WriteAtomic(_path, JsonSerializer.Serialize(_entries, ConfigStore.JsonOptions));
        }
        catch
        {
        }
    }

    public static bool Clear(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool Matches(ModelVerificationEntry entry, string modelId, int chipId, string ecVersion)
    {
        return string.Equals(entry.ModelId, modelId, StringComparison.OrdinalIgnoreCase)
            && entry.ChipId == chipId
            && string.Equals(entry.EcVersion, ecVersion, StringComparison.Ordinal);
    }
}

public sealed class ModelVerificationEntry
{
    public string ModelId { get; init; } = string.Empty;

    public int ChipId { get; init; }

    public string EcVersion { get; init; } = string.Empty;

    public string VerifiedAt { get; init; } = string.Empty;
}
