using System.Windows;
using System.Windows.Threading;
using MiniFaner.App.Controls;
using MiniFaner.Core.Engine;

namespace MiniFaner.Tests;

public sealed class LabeledSliderTests
{
    [Fact]
    public void IntegerFromXStaticIsRejectedByTheDoubleBounds()
    {
        Exception? failure = UiThread.Run<Exception?>(() =>
        {
            LabeledSlider slider = new();
            try
            {
                slider.SetValue(LabeledSlider.MinimumProperty, EngineProfile.TempPollMin);
            }
            catch (Exception ex)
            {
                return ex;
            }

            return null;
        });

        Assert.NotNull(failure);
        Assert.IsType<ArgumentException>(failure);
    }

    [Fact]
    public void DoubleBoundsAcceptTheModelValues()
    {
        double minimum = UiThread.Run(() =>
        {
            LabeledSlider slider = new();
            slider.SetValue(LabeledSlider.MinimumProperty, (double)EngineProfile.RpmPollMin);
            slider.SetValue(LabeledSlider.MaximumProperty, (double)EngineProfile.RpmPollMax);
            return slider.Minimum;
        });

        Assert.Equal(250d, minimum);
    }

    [Fact]
    public void SharedMetricsExposeTheModelBoundsAsDoubles()
    {
        Assert.IsType<double>(SliderMetrics.TempPollMin);
        Assert.Equal((double)EngineProfile.TempPollMin, SliderMetrics.TempPollMin);
        Assert.Equal((double)EngineProfile.TempPollMax, SliderMetrics.TempPollMax);
        Assert.Equal((double)EngineProfile.TempPollStep, SliderMetrics.TempPollStep);
        Assert.Equal((double)EngineProfile.RpmPollMin, SliderMetrics.RpmPollMin);
        Assert.Equal((double)EngineProfile.RpmPollMax, SliderMetrics.RpmPollMax);
        Assert.Equal((double)EngineProfile.RpmPollStep, SliderMetrics.RpmPollStep);
    }

    [Fact]
    public void BoundsStayOrderedWhenTheMinimumArrivesFirst()
    {
        (double minimum, double maximum) = UiThread.Run(() =>
        {
            LabeledSlider slider = new();
            slider.Minimum = 5000d;
            slider.Maximum = 10000d;
            return (slider.Minimum, slider.Maximum);
        });

        Assert.Equal(5000d, minimum);
        Assert.Equal(10000d, maximum);
    }

    [Fact]
    public void BoundsStayOrderedWhenTheMaximumArrivesFirst()
    {
        (double minimum, double maximum) = UiThread.Run(() =>
        {
            LabeledSlider slider = new();
            slider.Maximum = 10d;
            slider.Minimum = 20d;
            return (slider.Minimum, slider.Maximum);
        });

        Assert.Equal(10d, minimum);
        Assert.Equal(10d, maximum);
    }

    [Fact]
    public void ValueIsNotCorruptedWhenItArrivesBeforeTheBounds()
    {
        double value = UiThread.Run(() =>
        {
            LabeledSlider slider = new();
            slider.Value = 750d;
            slider.Maximum = 5000d;
            slider.Minimum = 100d;
            return slider.Value;
        });

        Assert.Equal(750d, value);
    }

    [Fact]
    public void SnapKeepsTheValueInsideTheBounds()
    {
        double value = UiThread.Run(() =>
        {
            LabeledSlider slider = new();
            slider.Maximum = 200d;
            slider.Minimum = 100d;
            slider.Step = 50d;
            slider.Value = 199d;
            return slider.Value;
        });

        Assert.Equal(200d, value);
    }
}

static class UiThread
{
    static readonly Lazy<Dispatcher> Host = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Run(Action action)
    {
        Host.Value.Invoke(action);
    }

    public static T Run<T>(Func<T> function)
    {
        return Host.Value.Invoke(function);
    }

    static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using ManualResetEventSlim ready = new(false);
        Thread thread = new(() =>
        {
            Application application = new();
            application.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/MiniFaner;component/Theme.xaml", UriKind.Absolute),
            });
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "minifaner-test-ui",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }
}
