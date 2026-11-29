using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hosting;

namespace MiniFaner.Tests;

public sealed class ActiveProfileTests
{
    [Fact]
    public void StoredKeyMapsBuiltinsToStableIds()
    {
        Assert.Equal("quiet", FanHost.StoredProfileKey(new EngineProfile { Name = "Тихий" }));
        Assert.Equal("quiet", FanHost.StoredProfileKey(new EngineProfile { Name = "Quiet" }));
        Assert.Equal("balanced", FanHost.StoredProfileKey(new EngineProfile { Name = "Сбалансированный" }));
        Assert.Equal("performance", FanHost.StoredProfileKey(new EngineProfile { Name = "Максимальный" }));
        Assert.Equal("performance", FanHost.StoredProfileKey(new EngineProfile { Name = "Maximum" }));
        Assert.Equal("quiet", FanHost.StoredProfileKey(new EngineProfile { Name = "quiet" }));
    }

    [Fact]
    public void CustomProfileNameIsStoredAsIs()
    {
        Assert.Equal("Игровой", FanHost.StoredProfileKey(new EngineProfile { Name = "Игровой" }));
        Assert.Equal("Game Mode", FanHost.StoredProfileKey(new EngineProfile { Name = "  Game Mode  " }));
    }

    [Fact]
    public void SavedConfigCarriesTheStableId()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            AppConfig config = AppConfig.CreateDefault();
            config.ActiveProfile = FanHost.StoredProfileKey(new EngineProfile { Name = "Максимальный" });
            string path = Path.Combine(dir, "config.json");
            Assert.True(ConfigStore.Save(config, path, out string error), error);
            string saved = File.ReadAllText(path);
            Assert.Contains("\"activeProfile\": \"performance\"", saved);
            Assert.DoesNotContain("Максимальный", saved);
            AppConfig reloaded = ConfigStore.Load(path, out List<string> warnings, out string loadError);
            Assert.Equal(string.Empty, loadError);
            Assert.Empty(warnings);
            Assert.Equal("performance", reloaded.ActiveProfile);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void LocalizedNamesAndIdsResolveToTheSameProfile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore russian = new(dir);
            russian.Load(180, false);
            Assert.Equal("Тихий", russian.GetOrEnsure("quiet", 180).Name);
            Assert.Equal("Тихий", russian.GetOrEnsure("Тихий", 180).Name);
            Assert.Equal("Максимальный", russian.GetOrEnsure("performance", 180).Name);
            Assert.Equal("Максимальный", russian.GetOrEnsure("Максимальный", 180).Name);

            string englishDir = Path.Combine(dir, "en");
            Directory.CreateDirectory(englishDir);
            ProfileStore english = new(englishDir);
            english.Load(180, true);
            Assert.Equal("Quiet", english.GetOrEnsure("quiet", 180).Name);
            Assert.Equal("Quiet", english.GetOrEnsure("Тихий", 180).Name);
            Assert.Equal("Maximum", english.GetOrEnsure("performance", 180).Name);
            Assert.Equal("Maximum", english.GetOrEnsure("Maximum", 180).Name);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void CustomProfileResolvesByItsOwnName()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore store = new(dir);
            store.Load(180, false);
            EngineProfile custom = EngineProfile.CreateBuiltin("quiet", 180, false);
            custom.Name = "Игровой";
            Assert.True(store.Save(custom, 180, out string error), error);
            Assert.Equal("Игровой", store.GetOrEnsure("Игровой", 180).Name);
            Assert.Equal("Игровой", FanHost.StoredProfileKey(store.GetOrEnsure("Игровой", 180)));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void ReferencesProfileMatchesIdsAndNames()
    {
        Assert.True(FanHost.ReferencesProfile("quiet", "Тихий"));
        Assert.True(FanHost.ReferencesProfile("Тихий", "Тихий"));
        Assert.True(FanHost.ReferencesProfile("Тихий", "quiet"));
        Assert.True(FanHost.ReferencesProfile("performance", "Максимальный"));
        Assert.True(FanHost.ReferencesProfile("Quiet", "quiet"));
        Assert.True(FanHost.ReferencesProfile("Игровой", "Игровой"));
        Assert.False(FanHost.ReferencesProfile("quiet", "Максимальный"));
        Assert.False(FanHost.ReferencesProfile("quiet", "Игровой"));
        Assert.False(FanHost.ReferencesProfile(string.Empty, "Тихий"));
    }
}
