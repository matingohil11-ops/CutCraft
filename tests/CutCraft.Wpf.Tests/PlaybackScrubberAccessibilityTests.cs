using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Data;
using CutCraft.Core.Models;
using CutCraft.Wpf.Controls;
using CutCraft.Wpf.ViewModels;
using Xunit;

namespace CutCraft.Wpf.Tests;

public class PlaybackScrubberAccessibilityTests
{
    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    private static Project CreateProjectWithDuration(TimeSpan duration)
    {
        var project = Project.CreateDefault("Playback A11y Test");
        var videoTrack = project.Tracks.First(t => t.Type == TrackType.Video);
        videoTrack.Clips.Add(new Clip
        {
            Name = "sample.mp4",
            Type = AssetType.Video,
            InPoint = TimeSpan.Zero,
            OutPoint = duration,
            TimelineStart = TimeSpan.Zero,
            Speed = 1.0
        });
        return project;
    }

    [Fact]
    public void Scrubber_WhileSuppressed_DoesNotRaiseValueAccessibilityEvents_AndUpdatesRoutedValue()
    {
        RunOnStaThread(() =>
        {
            var slider = new TimelineScrubberSlider { Minimum = 0, Maximum = 10, Value = 0 };
            var peer = Assert.IsType<TimelineScrubberAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(slider));
            var rangeValue = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue));

            var a11yEvents = new List<(double OldValue, double NewValue)>();
            peer.ValuePropertyChangedEventRaised += (oldVal, newVal) => a11yEvents.Add((oldVal, newVal));

            var routedValues = new List<double>();
            slider.ValueChanged += (_, e) => routedValues.Add(e.NewValue);

            slider.SuppressValueAccessibilityEvents = true;

            for (int i = 1; i <= 50; i++)
            {
                slider.Value = i * 0.02;
            }

            Assert.Empty(a11yEvents);
            Assert.Equal(50, routedValues.Count);
            Assert.Equal(1.0, slider.Value, precision: 6);

            slider.SuppressValueAccessibilityEvents = false;

            var finalEvent = Assert.Single(a11yEvents);
            Assert.Equal(0.0, finalEvent.OldValue, precision: 6);
            Assert.Equal(1.0, finalEvent.NewValue, precision: 6);
            Assert.Equal(1.0, rangeValue.Value, precision: 6);
        });
    }

    [Fact]
    public void Scrubber_WhenNotSuppressed_RaisesValueAccessibilityEventsOnEveryChange()
    {
        RunOnStaThread(() =>
        {
            var slider = new TimelineScrubberSlider { Minimum = 0, Maximum = 10, Value = 0 };
            var peer = Assert.IsType<TimelineScrubberAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(slider));
            var rangeValue = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue));

            var a11yEvents = new List<(double OldValue, double NewValue)>();
            peer.ValuePropertyChangedEventRaised += (oldVal, newVal) => a11yEvents.Add((oldVal, newVal));

            slider.Value = 1.5;
            slider.Value = 2.0;

            Assert.Equal(2, a11yEvents.Count);
            Assert.Equal((0.0, 1.5), a11yEvents[0]);
            Assert.Equal((1.5, 2.0), a11yEvents[1]);
            Assert.Equal(2.0, rangeValue.Value, precision: 6);
        });
    }

    [Fact]
    public void MainViewModel_PlaybackTicks_SuppressScrubberEvents_AndReportFinalValueOnPause()
    {
        RunOnStaThread(() =>
        {
            var vm = new MainViewModel
            {
                CurrentProject = CreateProjectWithDuration(TimeSpan.FromSeconds(10))
            };

            var slider = new TimelineScrubberSlider { Minimum = 0 };
            slider.DataContext = vm;
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new Binding("CurrentProject.Duration.TotalSeconds"));
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding("PlayheadSeconds"));
            slider.SetBinding(TimelineScrubberSlider.SuppressValueAccessibilityEventsProperty, new Binding("IsPlaying"));

            var peer = Assert.IsType<TimelineScrubberAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(slider));
            var rangeValue = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue));

            var a11yEvents = new List<(double OldValue, double NewValue)>();
            peer.ValuePropertyChangedEventRaised += (oldVal, newVal) => a11yEvents.Add((oldVal, newVal));

            vm.StartPlayback();
            Assert.True(slider.SuppressValueAccessibilityEvents);

            for (int i = 0; i < 6; i++)
            {
                Thread.Sleep(25);
                vm.PlaybackTimer_Tick(null, EventArgs.Empty);
            }

            Assert.Empty(a11yEvents);
            Assert.True(vm.PlayheadPosition > TimeSpan.Zero);
            Assert.Equal(vm.PlayheadSeconds, slider.Value, precision: 3);
            Assert.NotEqual("00:00:00;00", vm.CurrentTimecode);

            vm.PausePlayback();

            Assert.False(slider.SuppressValueAccessibilityEvents);
            var finalEvent = Assert.Single(a11yEvents);
            Assert.Equal(0.0, finalEvent.OldValue, precision: 6);
            Assert.Equal(vm.PlayheadSeconds, finalEvent.NewValue, precision: 6);
            Assert.Equal(vm.PlayheadSeconds, rangeValue.Value, precision: 6);
        });
    }

    [Fact]
    public void MainViewModel_PlaybackReachingEnd_ReportsExactDurationAfterAutoPause()
    {
        RunOnStaThread(() =>
        {
            var duration = TimeSpan.FromMilliseconds(120);
            var vm = new MainViewModel
            {
                CurrentProject = CreateProjectWithDuration(duration)
            };

            var slider = new TimelineScrubberSlider { Minimum = 0 };
            slider.DataContext = vm;
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new Binding("CurrentProject.Duration.TotalSeconds"));
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding("PlayheadSeconds"));
            slider.SetBinding(TimelineScrubberSlider.SuppressValueAccessibilityEventsProperty, new Binding("IsPlaying"));

            var peer = Assert.IsType<TimelineScrubberAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(slider));
            var rangeValue = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue));

            var a11yEvents = new List<(double OldValue, double NewValue)>();
            peer.ValuePropertyChangedEventRaised += (oldVal, newVal) => a11yEvents.Add((oldVal, newVal));

            string? lastSpoken = null;
            vm.Notifier.SpokenMessageGenerated += (_, msg) => lastSpoken = msg;

            vm.StartPlayback();
            Thread.Sleep(30);
            vm.PlaybackTimer_Tick(null, EventArgs.Empty);
            Assert.Empty(a11yEvents);

            Thread.Sleep(160);
            vm.PlaybackTimer_Tick(null, EventArgs.Empty);

            Assert.False(vm.IsPlaying);
            Assert.False(slider.SuppressValueAccessibilityEvents);
            var finalEvent = Assert.Single(a11yEvents);
            Assert.Equal(0.0, finalEvent.OldValue, precision: 6);
            Assert.Equal(duration.TotalSeconds, finalEvent.NewValue, precision: 6);
            Assert.Equal(duration.TotalSeconds, rangeValue.Value, precision: 6);
            Assert.Equal("Reached end of timeline.", lastSpoken);
        });
    }

    [Fact]
    public void MainViewModel_AnnounceCurrentPosition_SpeaksFormattedTimecodeAndUpdatesStatus()
    {
        RunOnStaThread(() =>
        {
            var vm = new MainViewModel
            {
                CurrentProject = CreateProjectWithDuration(TimeSpan.FromSeconds(30))
            };

            string? spoken = null;
            vm.Notifier.SpokenMessageGenerated += (_, msg) => spoken = msg;

            vm.SeekTo(TimeSpan.FromSeconds(5.5), allowSnap: false);
            vm.AnnounceCurrentPosition();

            Assert.Equal("Position 00:00:05;15.", spoken);
            Assert.Equal("Position 00:00:05;15.", vm.AccessibilityStatus);
        });
    }
}
