using MiniFaner.Core.Config;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class ConfigTests
{
    [Fact]
    public void MissingFileGivesDefaults()
    {
        string path = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"), "config.json");
        AppConfig config = ConfigStore.Load(path, out List<string> warnings, out string error);
        Assert.Equal(string.Empty, error);
        Assert.Empty(warnings);
        Assert.Equal("quiet", config.ActiveProfile);
        Assert.Equal("off", config.Service.LogLevel);
        Assert.True(config.Service.DelayedStart);
        Assert.True(config.Machine.AutoDetect);
    }

    [Fact]
    public void UnknownKeysAndLegacySectionsAreDropped()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "config.json");
            string json = "{\"version\":1,\"activeProfile\":\"\",\"safety\":{\"absoluteMinDuty\":40,\"absoluteMaxDuty\":300,\"hardReleaseTemp\":110},\"service\":{\"logLevel\":\"debug\",\"startOnBoot\":false,\"customService\":\"x\"},\"ui\":{\"hotkey\":\"\"},\"machine\":{},\"customTop\":true}";
            File.WriteAllText(path, json);

            AppConfig config = ConfigStore.Load(path, out List<string> warnings, out string error);
            Assert.Equal(string.Empty, error);
            Assert.NotEmpty(warnings);
            Assert.Equal("quiet", config.ActiveProfile);
            Assert.Equal("debug", config.Service.LogLevel);
            Assert.Equal("Ctrl+Alt+F", config.Ui.Hotkey);

            Assert.True(ConfigStore.Save(config, path, out string saveError));
            Assert.Equal(string.Empty, saveError);
            string saved = File.ReadAllText(path);
            Assert.Contains("\"activeProfile\": \"quiet\"", saved);
            Assert.DoesNotContain("\"version\"", saved);
            Assert.DoesNotContain("\"safety\"", saved);
            Assert.DoesNotContain("\"startOnBoot\"", saved);
            Assert.DoesNotContain("customService", saved);
            Assert.DoesNotContain("customTop", saved);

            AppConfig again = ConfigStore.Load(path, out _, out string reloadError);
            Assert.Equal(string.Empty, reloadError);
            Assert.Equal("debug", again.Service.LogLevel);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DefaultConfigKeepsTheLogOff()
    {
        AppConfig config = AppConfig.CreateDefault();
        Assert.Equal("off", config.Service.LogLevel);
        Assert.Equal(LogLevel.Off, config.LogLevel);
    }

    [Fact]
    public void LegacyVersionKeyIsIgnored()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"version\":1,\"service\":{\"logLevel\":\"debug\"}}");
            AppConfig config = ConfigStore.Load(path, out List<string> warnings, out string error);
            Assert.Equal(string.Empty, error);
            Assert.Empty(warnings);
            Assert.Equal("debug", config.Service.LogLevel);
            Assert.Equal(LogLevel.Debug, config.LogLevel);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void InvalidJsonReportsParseErrorAndReturnsDefaults()
    {
        string path = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ broken");
            AppConfig config = ConfigStore.Load(path, out _, out string error);
            Assert.StartsWith("config_parse_failed", error);
            Assert.Equal(LogLevel.Off, config.LogLevel);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SaveWritesAtomicallyAndKeepsLanguage()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            AppConfig config = new();
            config.Ui.Language = "en";
            config.Machine.OverrideModel = "am02";
            string path = Path.Combine(dir, "config.json");
            Assert.True(ConfigStore.Save(config, path, out string error), error);
            string text = File.ReadAllText(path);
            Assert.Contains("\"language\": \"en\"", text);
            Assert.Contains("\"overrideModel\": \"am02\"", text);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
