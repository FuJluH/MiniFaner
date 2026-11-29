using MiniFaner.Core.Setup;

namespace MiniFaner.Tests;

public sealed class LaunchSwitchesTests
{
    [Fact]
    public void DebugSwitchIsRecognized()
    {
        Assert.True(LaunchSwitches.HasDebug(new[] { "--debug" }));
        Assert.True(LaunchSwitches.HasDebug(new[] { "--DEBUG" }));
        Assert.True(LaunchSwitches.HasDebug(new[] { " --debug " }));
    }

    [Fact]
    public void DebugSwitchIsNotConfusedWithValues()
    {
        Assert.False(LaunchSwitches.HasDebug(new[] { "--debug=1" }));
        Assert.False(LaunchSwitches.HasDebug(new[] { "-debug" }));
        Assert.False(LaunchSwitches.HasDebug(new[] { "--debugx" }));
        Assert.False(LaunchSwitches.HasDebug(new[] { "debug" }));
    }

    [Fact]
    public void DebugSwitchIgnoresOtherArguments()
    {
        Assert.True(LaunchSwitches.HasDebug(new[] { "--minimized", "--debug", "--profile", "quiet" }));
        Assert.False(LaunchSwitches.HasDebug(Array.Empty<string>()));
    }

    [Fact]
    public void DebugSwitchKeepsElevation()
    {
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--debug" }));
        Assert.False(ElevationPlan.RequiresElevation(new[] { "--debug", "--selfcheck" }));
    }
}
