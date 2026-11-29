using System.Text.Json;
using MiniFaner.Core.Engine;

namespace MiniFaner.Core.Config;

public static class ConfigStore
{
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };

    public static AppConfig Load(string path, out List<string> warnings, out string error)
    {
        warnings = new List<string>();
        error = string.Empty;
        if (!File.Exists(path))
        {
            return AppConfig.CreateDefault();
        }

        try
        {
            string json = File.ReadAllText(path);
            AppConfig? config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (config == null)
            {
                error = "config_empty";
                return AppConfig.CreateDefault();
            }

            warnings.AddRange(config.Normalize());
            return config;
        }
        catch (Exception ex)
        {
            error = "config_parse_failed: " + ex.Message;
            return AppConfig.CreateDefault();
        }
    }

    public static bool Save(AppConfig config, string path, out string error)
    {
        error = string.Empty;
        try
        {
            config.Normalize();
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(config, JsonOptions);
            WriteAtomic(path, json);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void WriteAtomic(string path, string content)
    {
        string temp = path + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, content);
        try
        {
            File.Move(temp, path, true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    public static string SerializeProfile(EngineProfile profile)
    {
        return JsonSerializer.Serialize(profile, JsonOptions);
    }
}
