using System.Text;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hosting;

namespace MiniFaner.Tests;

public sealed class ProfileIdentityTests
{
    [Fact]
    public void CanonicalKeyIsTheBuiltinIdOrTheTrimmedName()
    {
        Assert.Equal("quiet", ProfileStore.KeyOf(EngineProfile.CreateBuiltin("quiet", 180, false)));
        Assert.Equal("performance", ProfileStore.KeyOf(EngineProfile.CreateBuiltin("performance", 180, false)));
        Assert.Equal("Круговой профиль", ProfileStore.KeyOf(new EngineProfile { Name = "  Круговой профиль  " }));
    }

    [Fact]
    public void ResolvesBuiltinByKeyByCyrillicNameAndBySlug()
    {
        string directory = Seed();
        try
        {
            ProfileStore store = new(directory);
            store.Load(180);

            EngineProfile? byKey = store.Resolve("quiet");
            EngineProfile? byName = store.Resolve("Тихий");
            EngineProfile? bySlug = store.Resolve("tihiy");
            EngineProfile? performance = store.Resolve("performance");

            Assert.NotNull(byKey);
            Assert.NotNull(byName);
            Assert.NotNull(bySlug);
            Assert.NotNull(performance);
            Assert.Equal("Тихий", byKey!.Name);
            Assert.Equal("Тихий", byName!.Name);
            Assert.Equal("Тихий", bySlug!.Name);
            Assert.Equal("Максимальный", performance!.Name);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void ResolvesMojibakeProfileKey()
    {
        string directory = Seed();
        try
        {
            ProfileStore store = new(directory);
            store.Load(180);
            string broken = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("Максимальный"));

            EngineProfile? found = store.Resolve(broken);

            Assert.NotNull(found);
            Assert.Equal("Максимальный", found!.Name);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void UnknownKeyFallsBackOnlyWithAWarning()
    {
        string directory = Seed();
        try
        {
            ProfileStore store = new(directory);
            store.Load(180);

            EngineProfile fallback = store.GetOrEnsure("нет такого профиля", 180);

            Assert.NotNull(fallback);
            Assert.Contains(store.Warnings, warning => warning.IndexOf("не найден", StringComparison.Ordinal) >= 0 || warning.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void StoredSlugAndCyrillicNameResolveToTheSameProfile()
    {
        string directory = Seed();
        try
        {
            ProfileStore store = new(directory);
            store.Load(180);
            EngineProfile quiet = store.GetOrEnsure("quiet", 180);
            EngineProfile cyrillic = store.GetOrEnsure("Тихий", 180);

            Assert.Equal(quiet.Name, cyrillic.Name);
            Assert.Equal(ProfileStore.KeyOf(quiet), ProfileStore.KeyOf(cyrillic));
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void ReferencesProfileMatchesKeyNameAndSlug()
    {
        Assert.True(FanHost.ReferencesProfile("quiet", "Тихий"));
        Assert.True(FanHost.ReferencesProfile("Тихий", "quiet"));
        Assert.True(FanHost.ReferencesProfile("tihiy", "Тихий"));
        Assert.True(FanHost.ReferencesProfile("quiet", "quiet"));
        Assert.False(FanHost.ReferencesProfile("quiet", "Громкий"));
        Assert.False(FanHost.ReferencesProfile("", "Тихий"));
    }

    [Fact]
    public void DeleteResolvesSlugAndCyrillicName()
    {
        string directory = Seed();
        try
        {
            ProfileStore store = new(directory);
            store.Load(180);

            Assert.True(store.Delete("tihiy", out string error), error);
            Assert.Null(store.Resolve("quiet"));
            Assert.Null(store.Find("Тихий"));

            Assert.True(store.Delete("Сбалансированный", out error), error);
            Assert.Null(store.Resolve("balanced"));

            Assert.False(store.Delete("нет такого профиля", out string missing));
            Assert.True(missing.Contains("не найден", StringComparison.Ordinal) || missing.Contains("not found", StringComparison.OrdinalIgnoreCase), missing);
        }
        finally
        {
            Delete(directory);
        }
    }

    static string Seed()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-identity-" + Guid.NewGuid().ToString("N"));
        ProfileStore store = new(directory);
        foreach (string id in new[] { "quiet", "balanced", "performance" })
        {
            Assert.True(store.Save(EngineProfile.CreateBuiltin(id, 180, false), 180, out string error), error);
        }

        return directory;
    }

    static void Delete(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }
}
