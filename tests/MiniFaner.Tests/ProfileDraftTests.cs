using System.Text.Json;
using MiniFaner.App.Controls;
using MiniFaner.App.ViewModels;
using MiniFaner.Core;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class ProfileDraftTests
{
    [Fact]
    public void DefaultsMatchTheEngineProfileDefaults()
    {
        EngineProfile model = new();
        EngineProfile draft = new ProfileDraft().ToProfile();

        Assert.Equal(model.TempPollMs, draft.TempPollMs);
        Assert.Equal(model.RpmPollMs, draft.RpmPollMs);
        Assert.Equal(model.HysteresisC, draft.HysteresisC);
        Assert.Equal(model.SlewLimitPerSec, draft.SlewLimitPerSec);
        Assert.Equal(model.TempSmoothingSamples, draft.TempSmoothingSamples);
        Assert.Equal(model.RewriteIntervalMs, draft.RewriteIntervalMs);
        Assert.Equal(model.GuardTemp, draft.GuardTemp);
        Assert.Equal(model.GuardDuty, draft.GuardDuty);
        Assert.Equal(model.MinDuty, draft.MinDuty);
        Assert.Equal(model.ManualDuty, draft.ManualDuty);
        Assert.Equal(model.MaxDuty, draft.MaxDuty);
        Assert.Equal(model.FanStop.TempC, draft.FanStop.TempC);
        Assert.Equal(model.FanStop.HystC, draft.FanStop.HystC);
        Assert.Equal(model.FanStop.StartDuty, draft.FanStop.StartDuty);
    }

    [Theory]
    [InlineData(160)]
    [InlineData(180)]
    [InlineData(183)]
    public void LoadThenToProfileKeepsEveryPollAndSmoothingValue(int modelMaxDuty)
    {
        EngineProfile source = Distinctive();
        ProfileDraft draft = new();
        draft.Load(source, modelMaxDuty);
        EngineProfile result = draft.ToProfile();

        Assert.Equal(source.Name, result.Name);
        Assert.Equal(source.Mode, result.Mode);
        Assert.Equal(source.OnGuard, result.OnGuard);
        Assert.Equal(source.OnClientExit, result.OnClientExit);
        Assert.Equal(source.MinDuty, result.MinDuty);
        Assert.Equal(750, result.TempPollMs);
        Assert.Equal(1250, result.RpmPollMs);
        Assert.Equal(137, result.RewriteIntervalMs);
        Assert.Equal(4, result.HysteresisC);
        Assert.Equal(15, result.SlewLimitPerSec);
        Assert.Equal(5, result.TempSmoothingSamples);
        Assert.Equal(88, result.GuardTemp);
        Assert.Equal(5, result.FanStop.HystC);
        Assert.Equal(27, result.FanStop.StartDuty);
        Assert.Equal(source.Curve.Count, result.Curve.Count);
    }

    [Fact]
    public void SliderSnappingKeepsMillisecondsOnTheStepGrid()
    {
        Assert.Equal(750d, LabeledSlider.SnapValue(750d, 100d, 50d));
        Assert.Equal(750d, LabeledSlider.SnapValue(733.4d, 100d, 50d));
        Assert.Equal(500d, LabeledSlider.SnapValue(512d, 100d, 50d));

        for (double value = 100d; value <= 5000d; value += 7.3d)
        {
            double snapped = LabeledSlider.SnapValue(value, 100d, 50d);
            Assert.Equal(snapped, Math.Round((snapped - 100d) / 50d) * 50d + 100d, 6);
        }
    }

    [Fact]
    public void OffGridStoredValueReachesTheWindowAlreadySnapped()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-draft-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            EngineProfile stored = Distinctive();
            stored.TempPollMs = 837;
            File.WriteAllText(Path.Combine(directory, "stored.json"), JsonSerializer.Serialize(stored, ConfigStore.JsonOptions));
            ProfileStore store = new(directory);
            store.Load(180);
            EngineProfile? loaded = store.Find("Круговой профиль");
            Assert.NotNull(loaded);

            ProfileDraft draft = new();
            draft.Load(loaded!, 180);

            Assert.Equal(850, draft.TempPoll);
            Assert.Equal(850, draft.ToProfile().TempPollMs);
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
    public void UntouchedPercentWriteBackKeepsEveryDutyValue()
    {
        EngineProfile source = Distinctive();
        ProfileDraft draft = new();
        draft.Load(source, 180);

        draft.ManualDutyPercent = draft.ManualDutyPercent;
        draft.GuardDutyPercent = draft.GuardDutyPercent;
        draft.MinDutyPercent = draft.MinDutyPercent;
        draft.MaxDutyPercent = draft.MaxDutyPercent;
        draft.FanStopStartDutyPercent = draft.FanStopStartDutyPercent;

        EngineProfile result = draft.ToProfile();

        Assert.Equal(source.ManualDuty, result.ManualDuty);
        Assert.Equal(source.GuardDuty, result.GuardDuty);
        Assert.Equal(source.MinDuty, result.MinDuty);
        Assert.Equal(source.MaxDuty, result.MaxDuty);
        Assert.Equal(source.FanStop.StartDuty, result.FanStop.StartDuty);
        Assert.Equal(141, result.ManualDuty);
        Assert.Equal(150, result.GuardDuty);
    }

    [Fact]
    public void UnchangedPercentKeepsTheReportedHundredTwentyDuty()
    {
        EngineProfile source = Distinctive();
        source.ManualDuty = 120;
        ProfileDraft draft = new();
        draft.Load(source, 180);
        int shown = draft.ManualDutyPercent;

        Assert.Equal(67, shown);
        Assert.Equal(121, DutyPercent.ToDuty(shown, 180));

        draft.ManualDutyPercent = shown;

        Assert.Equal(120, draft.ToProfile().ManualDuty);
    }

    [Fact]
    public void ARealPercentChangeStillChangesTheDuty()
    {
        EngineProfile source = Distinctive();
        ProfileDraft draft = new();
        draft.Load(source, 180);

        Assert.Equal(78, draft.ManualDutyPercent);

        draft.ManualDutyPercent = 50;

        Assert.Equal(90, draft.ManualDuty);
        Assert.Equal(90, draft.ToProfile().ManualDuty);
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
