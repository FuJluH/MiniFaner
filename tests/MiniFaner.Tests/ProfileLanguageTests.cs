using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class ProfileLanguageTests
{
    [Fact]
    public void CreateBuiltinUsesEnglishNames()
    {
        Assert.Equal("Quiet", EngineProfile.CreateBuiltin("quiet", 180, true).Name);
        Assert.Equal("Balanced", EngineProfile.CreateBuiltin("balanced", 180, true).Name);
        Assert.Equal("Maximum", EngineProfile.CreateBuiltin("performance", 180, true).Name);
        Assert.Equal("Тихий", EngineProfile.CreateBuiltin("quiet", 180, false).Name);
    }

    [Fact]
    public void BuiltinNamesAndIdsAcceptBothLanguages()
    {
        Assert.Equal("performance", EngineProfile.BuiltinId("Maximum"));
        Assert.Equal("performance", EngineProfile.BuiltinId("maximum"));
        Assert.Equal("performance", EngineProfile.BuiltinId("Максимальный"));
        Assert.Equal("Maximum", EngineProfile.BuiltinName("maximum", true));
        Assert.Equal("Максимальный", EngineProfile.BuiltinName("performance", false));
        Assert.Equal("quiet", EngineProfile.BuiltinId("Quiet"));
        Assert.Equal(string.Empty, EngineProfile.BuiltinId("Игровой"));
    }

    [Fact]
    public void GetOrEnsureResolvesBuiltinByNameLanguage()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore store = new(dir);
            store.Load(180, true);
            Assert.Equal("Quiet", store.GetOrEnsure("Тихий", 180).Name);
            Assert.Equal("Maximum", store.GetOrEnsure("Максимальный", 180).Name);
            Assert.Equal("Quiet", store.FindBuiltin("quiet")?.Name);
            Assert.Null(store.FindBuiltin("unknown"));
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
