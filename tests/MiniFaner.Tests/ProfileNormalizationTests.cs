using System.Text.Json;
using MiniFaner.App.Controls;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class ProfileNormalizationTests
{
    [Fact]
    public void StoredOffGridPollsAreSnappedToTheStepGrid()
    {
        EngineProfile profile = new() { TempPollMs = 837, RpmPollMs = 837, SlewLimitPerSec = 17 };

        List<string> warnings = profile.Normalize(180);

        Assert.Equal(850, profile.TempPollMs);
        Assert.Equal(750, profile.RpmPollMs);
        Assert.Equal(15, profile.SlewLimitPerSec);
        Assert.True(warnings.Count >= 3, string.Join("; ", warnings));
    }

    [Fact]
    public void ReportedSevenHundredThirtyTwoBecomesTheSliderValue()
    {
        EngineProfile profile = new() { TempPollMs = 732 };

        profile.Normalize(180);

        Assert.Equal(750, profile.TempPollMs);
        Assert.Equal(750d, LabeledSlider.SnapValue(732d, EngineProfile.TempPollMin, EngineProfile.TempPollStep));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(250)]
    [InlineData(500)]
    [InlineData(732)]
    [InlineData(837)]
    [InlineData(1234)]
    [InlineData(4999)]
    [InlineData(5000)]
    public void TempPollSnappingMatchesTheSlider(int stored)
    {
        EngineProfile profile = new() { TempPollMs = stored };

        profile.Normalize(180);

        Assert.Equal((int)LabeledSlider.SnapValue(stored, EngineProfile.TempPollMin, EngineProfile.TempPollStep), profile.TempPollMs);
    }

    [Theory]
    [InlineData(250)]
    [InlineData(500)]
    [InlineData(837)]
    [InlineData(1100)]
    [InlineData(9999)]
    [InlineData(10000)]
    public void RpmPollSnappingMatchesTheSlider(int stored)
    {
        EngineProfile profile = new() { RpmPollMs = stored };

        profile.Normalize(180);

        Assert.Equal((int)LabeledSlider.SnapValue(stored, EngineProfile.RpmPollMin, EngineProfile.RpmPollStep), profile.RpmPollMs);
    }

    [Fact]
    public void StoreLoadSnapsTheOffGridValueFromDisk()
    {
        string directory = NewDirectory();
        try
        {
            Directory.CreateDirectory(directory);
            EngineProfile stored = new() { Name = "Тихий", TempPollMs = 837 };
            File.WriteAllText(Path.Combine(directory, "stored.json"), JsonSerializer.Serialize(stored, ConfigStore.JsonOptions));

            ProfileStore store = new(directory);
            store.Load(180);
            EngineProfile? loaded = store.Find("Тихий");

            Assert.NotNull(loaded);
            Assert.Equal(850, loaded!.TempPollMs);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void StoreSaveWritesTheSnappedValue()
    {
        string directory = NewDirectory();
        try
        {
            ProfileStore store = new(directory);
            Assert.True(store.Save(new EngineProfile { Name = "Тихий", TempPollMs = 837 }, 180, out string error), error);

            string json = File.ReadAllText(Path.Combine(directory, ProfileStore.Slug("Тихий") + ".json"));

            Assert.Contains("850", json, StringComparison.Ordinal);
            Assert.DoesNotContain("837", json, StringComparison.Ordinal);
        }
        finally
        {
            Delete(directory);
        }
    }

    static string NewDirectory()
    {
        return Path.Combine(Path.GetTempPath(), "minifaner-normalize-" + Guid.NewGuid().ToString("N"));
    }

    static void Delete(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }
}
