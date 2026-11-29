using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class FanCurvesTests
{
    [Fact]
    public void QuietCurveMatchesSpecification()
    {
        List<CurvePoint> curve = FanCurves.Quiet();
        Assert.Equal(5, curve.Count);
        Assert.Equal(0, curve[0].TemperatureC);
        Assert.Equal(0.12, curve[0].DutyFraction, 3);
        Assert.Equal(62, curve[1].TemperatureC);
        Assert.Equal(0.17, curve[1].DutyFraction, 3);
        Assert.Equal(84, curve[4].TemperatureC);
        Assert.Equal(0.78, curve[4].DutyFraction, 3);
    }

    [Fact]
    public void PerformanceCurveIsFlatMaximum()
    {
        List<CurvePoint> curve = FanCurves.Performance();
        Assert.All(curve, point => Assert.Equal(1.0, point.DutyFraction, 3));
    }

    [Fact]
    public void EvaluateInterpolatesBetweenNeighbouringPoints()
    {
        List<CurvePoint> curve = FanCurves.Quiet();
        Assert.Equal(0.12, FanCurves.Evaluate(curve, 0), 3);
        Assert.Equal(0.17, FanCurves.Evaluate(curve, 62), 3);
        Assert.Equal(0.21, FanCurves.Evaluate(curve, 66), 3);
        Assert.Equal(0.375, FanCurves.Evaluate(curve, 74), 3);
        Assert.Equal(0.78, FanCurves.Evaluate(curve, 84), 3);
    }

    [Fact]
    public void EvaluateKeepsEdgeFractionsOutsideCurve()
    {
        List<CurvePoint> curve = FanCurves.Quiet();
        Assert.Equal(0.12, FanCurves.Evaluate(curve, -20), 3);
        Assert.Equal(0.78, FanCurves.Evaluate(curve, 110), 3);

        List<CurvePoint> single = new() { new(70, 0.5) };
        Assert.Equal(0.5, FanCurves.Evaluate(single, 10), 3);
        Assert.Equal(0.5, FanCurves.Evaluate(single, 90), 3);
        Assert.Equal(0.0, FanCurves.Evaluate(new List<CurvePoint>(), 50), 3);
    }

    [Fact]
    public void ValidateRejectsBadCurves()
    {
        Assert.False(FanCurves.Validate(new List<CurvePoint>(), out string empty));
        Assert.Equal("пустая кривая", empty);

        List<CurvePoint> duplicate = new() { new(50, 0.2), new(50, 0.3) };
        Assert.False(FanCurves.Validate(duplicate, out string rising));
        Assert.Equal("пороги температуры должны возрастать", rising);

        List<CurvePoint> wide = new() { new(0, 0.5), new(120, 0.6) };
        Assert.False(FanCurves.Validate(wide, out _));

        Assert.True(FanCurves.Validate(FanCurves.Quiet(), out string valid));
        Assert.Equal(string.Empty, valid);
    }

    [Fact]
    public void ByIdFallsBackToQuiet()
    {
        Assert.Equal(5, FanCurves.ById("unknown").Count);
        Assert.Equal(0.25, FanCurves.ById("balanced")[0].DutyFraction, 3);
        Assert.Equal(1.0, FanCurves.ById("Максимальный")[0].DutyFraction, 3);
    }
}
