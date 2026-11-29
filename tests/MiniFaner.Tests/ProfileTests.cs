using System.Text.Json;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class ProfileTests
{
    [Fact]
    public void CreateBuiltinClampsMaxDutyToModel()
    {
        EngineProfile performance = EngineProfile.CreateBuiltin("performance", 300);
        Assert.Equal("Максимальный", performance.Name);
        Assert.Equal(180, performance.MaxDuty);
        Assert.Equal(180, performance.GuardDuty);

        EngineProfile balanced = EngineProfile.CreateBuiltin("balanced", 180);
        Assert.Equal("Сбалансированный", balanced.Name);
        Assert.Equal(180, balanced.MaxDuty);

        Assert.Equal("quiet", EngineProfile.BuiltinId("Тихий"));
        Assert.Equal("performance", EngineProfile.BuiltinId("Максимальный"));
        Assert.Equal(string.Empty, EngineProfile.BuiltinId("Неизвестный"));
    }

    [Fact]
    public void DefaultControlLawMatchesSpecification()
    {
        EngineProfile profile = new();
        Assert.Equal(3, profile.HysteresisC);
        Assert.Equal(20, profile.SlewLimitPerSec);
        Assert.Equal(6, profile.TempSmoothingSamples);
        Assert.Equal(100, profile.RewriteIntervalMs);
    }

    [Fact]
    public void NormalizeFixesInvalidValuesAndReportsWarnings()
    {
        EngineProfile profile = new()
        {
            Name = "  ",
            Mode = "x",
            Curve = new List<CurvePoint>(),
            MinDuty = 5,
            MaxDuty = 300,
            RewriteIntervalMs = 10,
            TempPollMs = 10,
            RpmPollMs = 10,
            GuardTemp = 100,
            HysteresisC = 20,
            SlewLimitPerSec = 300,
            TempSmoothingSamples = 20,
            OnGuard = "x",
            OnClientExit = "y",
            ThreadPriority = "z",
        };

        List<string> warnings = profile.Normalize(180);

        Assert.True(warnings.Count >= 8);
        Assert.Equal("Профиль", profile.Name);
        Assert.Equal("curve", profile.Mode);
        Assert.Equal(180, profile.MaxDuty);
        Assert.Equal(18, profile.MinDuty);
        Assert.Equal(100, profile.RewriteIntervalMs);
        Assert.Equal(EngineProfile.TempPollDefault, profile.TempPollMs);
        Assert.Equal(1000, profile.RpmPollMs);
        Assert.Equal(86, profile.GuardTemp);
        Assert.Equal(3, profile.HysteresisC);
        Assert.Equal(20, profile.SlewLimitPerSec);
        Assert.Equal(6, profile.TempSmoothingSamples);
        Assert.Equal("auto", profile.OnGuard);
        Assert.Equal("continue", profile.OnClientExit);
        Assert.Equal("normal", profile.ThreadPriority);
        Assert.Equal(FanCurves.Quiet().Count, profile.Curve.Count);
    }

    [Fact]
    public void PollIntervalsFallBackOutOfRangeValues()
    {
        Assert.Equal(100, EngineProfile.TempPollMin);
        Assert.Equal(5000, EngineProfile.TempPollMax);
        Assert.Equal(250, EngineProfile.RpmPollMin);
        Assert.Equal(10000, EngineProfile.RpmPollMax);

        EngineProfile high = new() { TempPollMs = 6000, RpmPollMs = 12000 };
        List<string> highWarnings = high.Normalize(180);
        Assert.Equal(EngineProfile.TempPollDefault, high.TempPollMs);
        Assert.Equal(1000, high.RpmPollMs);
        Assert.Contains(highWarnings, warning => warning.Contains("tempPollMs=6000") && warning.Contains("подставлено " + EngineProfile.TempPollDefault));
        Assert.Contains(highWarnings, warning => warning.Contains("rpmPollMs=12000") && warning.Contains("подставлено 1000"));

        EngineProfile low = new() { TempPollMs = 100, RpmPollMs = 100 };
        List<string> lowWarnings = low.Normalize(180);
        Assert.Equal(100, low.TempPollMs);
        Assert.Equal(1000, low.RpmPollMs);
        Assert.DoesNotContain(lowWarnings, warning => warning.Contains("tempPollMs"));
        Assert.Contains(lowWarnings, warning => warning.Contains("rpmPollMs=100") && warning.Contains("подставлено 1000"));
    }

    [Fact]
    public void CloneDoesNotShareCurveList()
    {
        EngineProfile original = EngineProfile.CreateBuiltin("quiet", 180);
        EngineProfile clone = original.Clone();
        clone.Curve.Add(new CurvePoint(100, 1.0));
        clone.Name = "Другой";
        Assert.NotEqual(original.Curve.Count, clone.Curve.Count);
        Assert.Equal("Тихий", original.Name);
    }

    [Fact]
    public void CloneCopiesManualDuty()
    {
        EngineProfile original = EngineProfile.CreateBuiltin("quiet", 180);
        original.ManualDuty = 150;
        EngineProfile clone = original.Clone();
        Assert.Equal(150, clone.ManualDuty);
        clone.ManualDuty = 90;
        Assert.Equal(150, original.ManualDuty);
        Assert.Equal(120, EngineProfile.CreateBuiltin("quiet", 180).ManualDuty);
    }

    [Fact]
    public void NormalizeClampsGuardDuty()
    {
        EngineProfile high = EngineProfile.CreateBuiltin("quiet", 180);
        high.GuardDuty = 300;
        List<string> highWarnings = high.Normalize(180);
        Assert.Equal(180, high.GuardDuty);
        Assert.Contains(highWarnings, warning => warning.Contains("guardDuty=300") && warning.Contains("подставлено 180"));

        EngineProfile low = EngineProfile.CreateBuiltin("quiet", 180);
        low.GuardDuty = 10;
        List<string> lowWarnings = low.Normalize(180);
        Assert.Equal(18, low.GuardDuty);
        Assert.Contains(lowWarnings, warning => warning.Contains("guardDuty=10") && warning.Contains("подставлено 18"));
    }

    [Fact]
    public void CloneCopiesGuardDuty()
    {
        EngineProfile original = EngineProfile.CreateBuiltin("quiet", 180);
        original.GuardDuty = 140;
        EngineProfile clone = original.Clone();
        Assert.Equal(140, clone.GuardDuty);
        clone.GuardDuty = 90;
        Assert.Equal(140, original.GuardDuty);
        Assert.Equal(180, EngineProfile.CreateBuiltin("quiet", 180).GuardDuty);
    }

    [Fact]
    public void LegacyProfileJsonWithoutManualDutyDefaultsTo120AndClampsToMaxDuty()
    {
        EngineProfile legacy = JsonSerializer.Deserialize<EngineProfile>("{\"name\":\"Старый\",\"maxDuty\":180}", ConfigStore.JsonOptions)!;
        List<string> legacyWarnings = legacy.Normalize(180);
        Assert.Equal(120, legacy.ManualDuty);
        Assert.Equal("кривая", legacy.ModeText);
        Assert.DoesNotContain(legacyWarnings, warning => warning.Contains("manualDuty"));

        EngineProfile clamped = JsonSerializer.Deserialize<EngineProfile>("{\"name\":\"Старый\",\"maxDuty\":250,\"manualDuty\":250}", ConfigStore.JsonOptions)!;
        List<string> clampedWarnings = clamped.Normalize(180);
        Assert.Equal(180, clamped.MaxDuty);
        Assert.Equal(180, clamped.ManualDuty);
        Assert.Contains(clampedWarnings, warning => warning.Contains("manualDuty=250") && warning.Contains("подставлено 180"));

        clamped.Mode = "manual";
        Assert.Equal("ручной", clamped.ModeText);

        string json = JsonSerializer.Serialize(clamped, ConfigStore.JsonOptions);
        Assert.Contains("\"manualDuty\"", json);
        Assert.DoesNotContain("modeText", json);
        EngineProfile parsed = JsonSerializer.Deserialize<EngineProfile>(json, ConfigStore.JsonOptions)!;
        Assert.Equal(180, parsed.ManualDuty);
        Assert.Equal("ручной", parsed.ModeText);
    }

    [Fact]
    public void ProfileStoreCreatesBuiltinsAndPersistsProfiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore store = new(dir);
            store.Load(180);
            Assert.Equal(3, store.Profiles.Count);
            Assert.NotNull(store.Find("Тихий"));
            Assert.NotNull(store.Find("Сбалансированный"));
            Assert.NotNull(store.Find("Максимальный"));

            EngineProfile custom = EngineProfile.CreateBuiltin("quiet", 180);
            custom.Name = "Игровой";
            custom.MaxDuty = 255;
            Assert.True(store.Save(custom, 180, out string saveError));
            Assert.Equal(string.Empty, saveError);
            Assert.Equal(180, custom.MaxDuty);
            Assert.True(File.Exists(Path.Combine(dir, "igrovoy.json")));

            ProfileStore reloaded = new(dir);
            reloaded.Load(180);
            EngineProfile? loaded = reloaded.Find("Игровой");
            Assert.NotNull(loaded);
            Assert.Equal(180, loaded!.MaxDuty);
            Assert.Equal(120, loaded.ManualDuty);
            Assert.Equal(4, reloaded.Profiles.Count);

            string exported = store.Export(custom);
            Assert.Contains("\"manualDuty\"", exported);
            Assert.DoesNotContain("modeText", exported);

            Assert.True(reloaded.Delete("Игровой", out string deleteError));
            Assert.Equal(string.Empty, deleteError);
            Assert.Null(reloaded.Find("Игровой"));
            Assert.False(reloaded.Delete("Игровой", out _));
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
    public void TryImportNormalizesAndSaves()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore store = new(dir);
            string json = "{\"name\":\"Импорт\",\"maxDuty\":250,\"minDuty\":40,\"curve\":[[0,0.3]]}";
            Assert.True(store.TryImport(json, 180, out EngineProfile? profile, out string error), error);
            Assert.NotNull(profile);
            Assert.Equal("Импорт", profile!.Name);
            Assert.Equal(180, profile.MaxDuty);
            Assert.NotNull(store.Find("Импорт"));

            Assert.False(store.TryImport("{ не json", 180, out _, out string badError));
            Assert.NotEqual(string.Empty, badError);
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
    public void BuiltinsShipFiveHundredMillisecondPollAndQuietStop()
    {
        EngineProfile quiet = EngineProfile.CreateBuiltin("quiet", 180);
        Assert.Equal(500, quiet.TempPollMs);
        Assert.True(quiet.FanStop.Enabled);
        Assert.Equal(65, quiet.FanStop.TempC);
        Assert.Equal(3, quiet.FanStop.HystC);
        Assert.Equal(30, quiet.FanStop.StartDuty);

        EngineProfile balanced = EngineProfile.CreateBuiltin("balanced", 180);
        Assert.Equal(500, balanced.TempPollMs);
        Assert.False(balanced.FanStop.Enabled);

        EngineProfile performance = EngineProfile.CreateBuiltin("performance", 180);
        Assert.Equal(500, performance.TempPollMs);
        Assert.False(performance.FanStop.Enabled);
    }
}
