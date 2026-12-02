using System.Text.Json;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class ProfileRoundTripTests
{
    [Fact]
    public void EveryFieldSurvivesSaveAndLoad()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-roundtrip-" + Guid.NewGuid().ToString("N"));
        try
        {
            EngineProfile source = Distinctive();
            ProfileStore store = new(directory);
            Assert.True(store.Save(source, 180, out string saveError), saveError);
            string expected = JsonSerializer.Serialize(source, ConfigStore.JsonOptions);

            ProfileStore reopened = new(directory);
            reopened.Load(180);
            EngineProfile? loaded = reopened.Find(source.Name);

            Assert.NotNull(loaded);
            Assert.Equal(expected, JsonSerializer.Serialize(loaded, ConfigStore.JsonOptions));
            Assert.Equal(750, loaded!.TempPollMs);
            Assert.Equal(1250, loaded.RpmPollMs);
            Assert.Equal(137, loaded.RewriteIntervalMs);
            Assert.Equal(4, loaded.HysteresisC);
            Assert.Equal(15, loaded.SlewLimitPerSec);
            Assert.Equal(5, loaded.TempSmoothingSamples);
            Assert.Equal(5, loaded.FanStop.HystC);
            Assert.Equal(27, loaded.FanStop.StartDuty);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void NormalizeKeepsLegalValues()
    {
        EngineProfile profile = Distinctive();
        string before = JsonSerializer.Serialize(profile, ConfigStore.JsonOptions);

        List<string> warnings = profile.Normalize(180);

        Assert.Empty(warnings);
        Assert.Equal(before, JsonSerializer.Serialize(profile, ConfigStore.JsonOptions));
    }

    static EngineProfile Distinctive()
    {
        return new EngineProfile
        {
            Name = "Круговой профиль",
            Mode = "manual",
            Curve = new List<CurvePoint>
            {
                new(0, 0.11),
                new(55, 0.27),
                new(72, 0.53),
                new(88, 0.91),
            },
            MinDuty = 24,
            MaxDuty = 160,
            ManualDuty = 141,
            RewriteIntervalMs = 137,
            TempPollMs = 750,
            RpmPollMs = 1250,
            GuardTemp = 88,
            GuardDuty = 150,
            HysteresisC = 4,
            SlewLimitPerSec = 15,
            TempSmoothingSamples = 5,
            OnGuard = "fixed",
            OnClientExit = "auto",
            ThreadPriority = "abovenormal",
            FanStop = new EngineProfile.FanStopSettings
            {
                Enabled = true,
                TempC = 61,
                HystC = 5,
                StartDuty = 27,
            },
        };
    }
}
