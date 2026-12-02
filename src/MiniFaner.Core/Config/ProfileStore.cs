using System.Text;
using System.Text.Json;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Config;

public sealed class ProfileStore
{
    static readonly char[] MojibakeMarks = { 'Ð', 'Ñ', 'Â', 'Ã' };

    internal const int MaxWarnings = 64;

    readonly string _directory;
    readonly List<EngineProfile> _profiles = new();
    readonly List<string> _warnings = new();

    public ProfileStore(string directory)
    {
        _directory = directory;
    }

    public IReadOnlyList<EngineProfile> Profiles => _profiles;

    public IReadOnlyList<string> Warnings => _warnings;

    public string Directory => _directory;

    void AddWarning(string warning)
    {
        if (_warnings.Count >= MaxWarnings)
        {
            return;
        }

        _warnings.Add(warning);
    }

    public void Load(int modelMaxDuty)
    {
        Load(modelMaxDuty, L.IsEnglish);
    }

    public void Load(int modelMaxDuty, bool english)
    {
        _profiles.Clear();
        _warnings.Clear();
        try
        {
            System.IO.Directory.CreateDirectory(_directory);
        }
        catch (Exception ex)
        {
            AddWarning(L.F("каталог профилей недоступен: {0}", "profile directory is not accessible: {0}", ex.Message));
        }

        string[] files;
        try
        {
            files = System.IO.Directory.GetFiles(_directory, "*.json");
        }
        catch (Exception ex)
        {
            AddWarning(L.F("чтение каталога профилей не удалось: {0}", "reading the profile directory failed: {0}", ex.Message));
            files = Array.Empty<string>();
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            EngineProfile? profile = ReadFile(file);
            if (profile == null)
            {
                continue;
            }

            profile.Normalize(modelMaxDuty);
            _profiles.Add(profile);
        }

        if (_profiles.Count == 0)
        {
            foreach (string id in new[] { "quiet", "balanced", "performance" })
            {
                EngineProfile profile = EngineProfile.CreateBuiltin(id, modelMaxDuty, english);
                profile.Normalize(modelMaxDuty);
                if (Save(profile, modelMaxDuty, out string error))
                {
                    AddWarning(L.F("создан профиль по умолчанию «{0}»", "default profile {0} created", profile.Name));
                }
                else
                {
                    AddWarning(L.F("не удалось создать профиль «{0}»: {1}", "failed to create profile {0}: {1}", profile.Name, error));
                    _profiles.Add(profile);
                }
            }
        }
    }

    EngineProfile? ReadFile(string file)
    {
        try
        {
            string json = File.ReadAllText(file);
            EngineProfile? profile = JsonSerializer.Deserialize<EngineProfile>(json, ConfigStore.JsonOptions);
            if (profile == null || string.IsNullOrWhiteSpace(profile.Name))
            {
                AddWarning(L.F("профиль {0} пуст или без имени", "profile {0} is empty or has no name", Path.GetFileName(file)));
                return null;
            }

            List<string> fanStopErrors = profile.ValidateFanStop();
            if (fanStopErrors.Count > 0)
            {
                AddWarning(L.F("профиль {0} отклонён: {1}", "profile {0} rejected: {1}", Path.GetFileName(file), string.Join("; ", fanStopErrors)));
                return null;
            }

            return profile;
        }
        catch (Exception ex)
        {
            AddWarning(L.F("профиль {0} не прочитан: {1}", "profile {0} could not be read: {1}", Path.GetFileName(file), ex.Message));
            return null;
        }
    }

    public bool TryGet(string name, out EngineProfile profile)
    {
        profile = Find(name) ?? new EngineProfile();
        return Find(name) != null;
    }

    public EngineProfile? Find(string name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        return _profiles.Find(p => string.Equals(p.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public EngineProfile? FindBuiltin(string id)
    {
        string wanted = EngineProfile.BuiltinId(id);
        if (wanted.Length == 0)
        {
            return null;
        }

        return _profiles.Find(profile => string.Equals(EngineProfile.BuiltinId(profile.Name), wanted, StringComparison.OrdinalIgnoreCase));
    }

    public EngineProfile? FindSlug(string value)
    {
        string wanted = Slug(value);
        if (wanted.Length == 0)
        {
            return null;
        }

        return _profiles.Find(profile => string.Equals(Slug(profile.Name), wanted, StringComparison.OrdinalIgnoreCase));
    }

    public EngineProfile? Resolve(string? value)
    {
        EngineProfile? found = ResolveOnce(value);
        if (found != null)
        {
            return found;
        }

        string text = (value ?? string.Empty).Trim();
        string repaired = RepairMojibake(text);
        return string.Equals(repaired, text, StringComparison.Ordinal) ? null : ResolveOnce(repaired);
    }

    public static string KeyOf(EngineProfile profile)
    {
        string id = EngineProfile.BuiltinId(profile.Name);
        return id.Length > 0 ? id : (profile.Name ?? string.Empty).Trim();
    }

    EngineProfile? ResolveOnce(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        return Find(text) ?? FindBuiltin(EngineProfile.BuiltinId(text)) ?? FindSlug(text);
    }

    static string RepairMojibake(string text)
    {
        if (text.IndexOfAny(MojibakeMarks) < 0)
        {
            return text;
        }

        string repaired = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(text));
        return repaired.IndexOf('\uFFFD') >= 0 ? text : repaired;
    }

    public EngineProfile GetOrEnsure(string name, int modelMaxDuty)
    {
        EngineProfile? found = Resolve(name);
        if (found != null)
        {
            found.Normalize(modelMaxDuty);
            return found;
        }

        EngineProfile fallback = FindBuiltin("quiet") ?? _profiles.FirstOrDefault() ?? EngineProfile.CreateBuiltin("quiet", modelMaxDuty);
        if (!string.IsNullOrWhiteSpace(name))
        {
            AddWarning(L.F("профиль «{0}» не найден, используется «{1}»", "profile {0} not found, using {1}", name, fallback.Name));
        }

        fallback.Normalize(modelMaxDuty);
        return fallback;
    }

    public bool Save(EngineProfile profile, int modelMaxDuty, out string error)
    {
        return Save(profile, modelMaxDuty, null, out error);
    }

    bool Save(EngineProfile profile, int modelMaxDuty, string? targetFile, out string error)
    {
        error = string.Empty;
        List<string> fanStopErrors = profile.ValidateFanStop();
        if (fanStopErrors.Count > 0)
        {
            error = string.Join("; ", fanStopErrors);
            return false;
        }

        List<string> warnings = profile.Normalize(modelMaxDuty);
        foreach (string warning in warnings)
        {
            AddWarning(warning);
        }
        try
        {
            System.IO.Directory.CreateDirectory(_directory);
            string path = targetFile ?? PathOf(profile.Name, out _);
            string json = JsonSerializer.Serialize(profile, ConfigStore.JsonOptions);
            ConfigStore.WriteAtomic(path, json);
            EngineProfile? existing = Find(profile.Name);
            if (existing != null)
            {
                _profiles.Remove(existing);
            }

            _profiles.Add(profile);
            _profiles.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool Delete(string name, out string error)
    {
        error = string.Empty;
        EngineProfile? existing = Resolve(name);
        if (existing == null)
        {
            error = L.T("профиль не найден", "profile not found");
            return false;
        }

        try
        {
            string path = PathOf(existing.Name, out _);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            _profiles.Remove(existing);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public string Export(EngineProfile profile)
    {
        return JsonSerializer.Serialize(profile, ConfigStore.JsonOptions);
    }

    public bool TryImport(string json, int modelMaxDuty, out EngineProfile? profile, out string error)
    {
        profile = null;
        error = string.Empty;
        try
        {
            EngineProfile? parsed = JsonSerializer.Deserialize<EngineProfile>(json, ConfigStore.JsonOptions);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.Name))
            {
                error = L.T("в профиле нет имени", "the profile has no name");
                return false;
            }

            List<string> fanStopErrors = parsed.ValidateFanStop();
            if (fanStopErrors.Count > 0)
            {
                error = string.Join("; ", fanStopErrors);
                return false;
            }

            parsed.Normalize(modelMaxDuty);
            if (!Save(parsed, modelMaxDuty, out error))
            {
                return false;
            }

            profile = parsed;
            return true;
        }
        catch (Exception ex)
        {
            error = "json: " + ex.Message;
            return false;
        }
    }

    string PathOf(string name, out string slug)
    {
        slug = Slug(name);
        string candidate = Path.Combine(_directory, slug + ".json");
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        EngineProfile? existing = ReadFile(candidate);
        if (existing != null && string.Equals(existing.Name, name, StringComparison.CurrentCultureIgnoreCase))
        {
            return candidate;
        }

        for (int index = 2; index < 1000; index++)
        {
            string variant = Path.Combine(_directory, slug + "-" + index + ".json");
            if (!File.Exists(variant))
            {
                slug = slug + "-" + index;
                return variant;
            }
        }

        return candidate;
    }

    public static string Slug(string name)
    {
        string transliterated = Transliterate((name ?? string.Empty).Trim().ToLowerInvariant());
        StringBuilder builder = new();
        bool lastDash = false;
        foreach (char symbol in transliterated)
        {
            if (symbol >= 'a' && symbol <= 'z' || symbol >= '0' && symbol <= '9')
            {
                builder.Append(symbol);
                lastDash = false;
            }
            else if (!lastDash && builder.Length > 0)
            {
                builder.Append('-');
                lastDash = true;
            }
        }

        string slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "profile" : slug;
    }

    static readonly (char From, string To)[] Map =
    {
        ('а', "a"), ('б', "b"), ('в', "v"), ('г', "g"), ('д', "d"), ('е', "e"), ('ё', "e"),
        ('ж', "zh"), ('з', "z"), ('и', "i"), ('й', "y"), ('к', "k"), ('л', "l"), ('м', "m"),
        ('н', "n"), ('о', "o"), ('п', "p"), ('р', "r"), ('с', "s"), ('т', "t"), ('у', "u"),
        ('ф', "f"), ('х', "h"), ('ц', "c"), ('ч', "ch"), ('ш', "sh"), ('щ', "sch"), ('ъ', ""),
        ('ы', "y"), ('ь', ""), ('э', "e"), ('ю', "yu"), ('я', "ya"),
    };

    static string Transliterate(string value)
    {
        StringBuilder builder = new(value.Length);
        foreach (char symbol in value)
        {
            bool mapped = false;
            foreach ((char from, string to) in Map)
            {
                if (symbol == from)
                {
                    builder.Append(to);
                    mapped = true;
                    break;
                }
            }

            if (!mapped)
            {
                builder.Append(symbol);
            }
        }

        return builder.ToString();
    }
}
