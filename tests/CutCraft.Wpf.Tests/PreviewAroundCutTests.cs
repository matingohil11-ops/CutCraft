using System.Windows.Automation.Peers;
using System.Windows.Data;
using CutCraft.Core.Models;
using CutCraft.Wpf.Controls;
using CutCraft.Wpf.ViewModels;
using Xunit;

namespace CutCraft.Wpf.Tests;

public class PreviewAroundCutTests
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

    private static Project CreateTwoClipProject(TimeSpan firstDuration, TimeSpan secondDuration)
    {
        var project = Project.CreateDefault("Cut Preview Test");
        var videoTrack = project.Tracks.First(t => t.Type == TrackType.Video);
        videoTrack.Clips.Add(new Clip
        {
            Name = "clip-a.mp4",
            Type = AssetType.Video,
            InPoint = TimeSpan.Zero,
            OutPoint = firstDuration,
            TimelineStart = TimeSpan.Zero,
            Speed = 1.0
        });
        videoTrack.Clips.Add(new Clip
        {
            Name = "clip-b.mp4",
            Type = AssetType.Video,
            InPoint = TimeSpan.Zero,
            OutPoint = secondDuration,
            TimelineStart = firstDuration,
            Speed = 1.0
        });
        project.IsDirty = false;
        return project;
    }

    [Fact]
    public void TogglePreviewAroundCut_PlaysWindowAcrossCut_AutoStops_AndNeverMovesPlayheadOrEdits()
    {
        RunOnStaThread(() =>
        {
            var project = CreateTwoClipProject(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
            var vm = new MainViewModel { CurrentProject = project };
            var videoTrack = project.Tracks.First(t => t.Type == TrackType.Video);
            var originalFirstEnd = videoTrack.Clips[0].TimelineEnd;
            var originalSecondStart = videoTrack.Clips[1].TimelineStart;

            var announcements = new List<string>();
            vm.Notifier.SpokenMessageGenerated += (_, msg) => announcements.Add(msg);

            vm.SeekTo(TimeSpan.FromSeconds(10), allowSnap: false);
            announcements.Clear();
            project.IsDirty = false;
            var anchorTimecode = vm.CurrentTimecode;

            var slider = new TimelineScrubberSlider { Minimum = 0 };
            slider.DataContext = vm;
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new Binding("CurrentProject.Duration.TotalSeconds"));
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding("PlayheadSeconds"));
            slider.SetBinding(TimelineScrubberSlider.SuppressValueAccessibilityEventsProperty, new Binding("IsPlaying"));
            var peer = Assert.IsType<TimelineScrubberAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(slider));
            var a11yEvents = new List<(double OldValue, double NewValue)>();
            peer.ValuePropertyChangedEventRaised += (oldVal, newVal) => a11yEvents.Add((oldVal, newVal));

            // Start preview (P)
            vm.TogglePreviewAroundCut();

            Assert.True(vm.IsPlaying);
            Assert.True(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(8), vm.EffectivePreviewPosition);
            Assert.Equal(TimeSpan.FromSeconds(10), vm.PlayheadPosition);
            Assert.Equal(10.0, vm.PlayheadSeconds, precision: 6);
            Assert.Equal(anchorTimecode, vm.CurrentTimecode);
            Assert.Equal("Playing preview from 00:00:08;00 to 00:00:12;00.", announcements.Last());

            // Advance past the cut to 11.5s
            vm.TickPlaybackAt(TimeSpan.FromSeconds(3.5));

            Assert.True(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(11.5), vm.EffectivePreviewPosition);
            Assert.Equal(TimeSpan.FromSeconds(10), vm.PlayheadPosition);
            Assert.Equal(10.0, vm.PlayheadSeconds, precision: 6);
            Assert.Equal(anchorTimecode, vm.CurrentTimecode);

            // Advance to end of window (4.0s elapsed -> 12.0s) -> auto-stops
            vm.TickPlaybackAt(TimeSpan.FromSeconds(4.0));

            Assert.False(vm.IsPlaying);
            Assert.False(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(10), vm.EffectivePreviewPosition);
            Assert.Equal(TimeSpan.FromSeconds(10), vm.PlayheadPosition);
            Assert.Equal(10.0, vm.PlayheadSeconds, precision: 6);
            Assert.Equal(anchorTimecode, vm.CurrentTimecode);
            Assert.Equal("Preview stopped.", announcements.Last());
            Assert.False(project.IsDirty);
            Assert.Equal(originalFirstEnd, videoTrack.Clips[0].TimelineEnd);
            Assert.Equal(originalSecondStart, videoTrack.Clips[1].TimelineStart);
            Assert.Empty(a11yEvents);
        });
    }

    [Fact]
    public void TogglePreviewAroundCut_PressingAgainStopsEarlyAndAnnouncesStop()
    {
        RunOnStaThread(() =>
        {
            var vm = new MainViewModel
            {
                CurrentProject = CreateTwoClipProject(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10))
            };
            var announcements = new List<string>();
            vm.Notifier.SpokenMessageGenerated += (_, msg) => announcements.Add(msg);

            // Mid-clip (no cut) at 5s -> window [3s, 7s]
            vm.SeekTo(TimeSpan.FromSeconds(5), allowSnap: false);
            announcements.Clear();

            vm.TogglePreviewAroundCut();
            Assert.True(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(3), vm.EffectivePreviewPosition);
            Assert.Equal("Playing preview from 00:00:03;00 to 00:00:07;00.", announcements.Last());

            vm.TickPlaybackAt(TimeSpan.FromSeconds(1.0));
            Assert.Equal(TimeSpan.FromSeconds(4), vm.EffectivePreviewPosition);
            Assert.Equal(TimeSpan.FromSeconds(5), vm.PlayheadPosition);

            // Press P again -> stops early
            vm.TogglePreviewAroundCut();
            Assert.False(vm.IsPlaying);
            Assert.False(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(5), vm.PlayheadPosition);
            Assert.Equal(TimeSpan.FromSeconds(5), vm.EffectivePreviewPosition);
            Assert.Equal("Preview stopped.", announcements.Last());
        });
    }

    [Fact]
    public void TogglePreviewAroundCut_ClampsAtStartAndEndOfTimeline()
    {
        RunOnStaThread(() =>
        {
            var vm = new MainViewModel
            {
                CurrentProject = CreateTwoClipProject(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10))
            };
            var announcements = new List<string>();
            vm.Notifier.SpokenMessageGenerated += (_, msg) => announcements.Add(msg);

            // At very start (0s) -> [0s, 2s]
            vm.SeekTo(TimeSpan.Zero, allowSnap: false);
            announcements.Clear();
            vm.TogglePreviewAroundCut();
            Assert.Equal(TimeSpan.Zero, vm.EffectivePreviewPosition);
            Assert.Equal("Playing preview from 00:00:00;00 to 00:00:02;00.", announcements.Last());

            vm.TickPlaybackAt(TimeSpan.FromSeconds(2.0));
            Assert.False(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.Zero, vm.PlayheadPosition);
            Assert.Equal("Preview stopped.", announcements.Last());

            // At very end (20s) -> [18s, 20s]
            vm.SeekTo(TimeSpan.FromSeconds(20), allowSnap: false);
            announcements.Clear();
            vm.TogglePreviewAroundCut();
            Assert.Equal(TimeSpan.FromSeconds(18), vm.EffectivePreviewPosition);
            Assert.Equal("Playing preview from 00:00:18;00 to 00:00:20;00.", announcements.Last());

            vm.TickPlaybackAt(TimeSpan.FromSeconds(2.0));
            Assert.False(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(20), vm.PlayheadPosition);
            Assert.Equal("Preview stopped.", announcements.Last());
        });
    }

    [Fact]
    public void TogglePreviewAroundCut_EmptyTimeline_AnnouncesNothingToPreview()
    {
        RunOnStaThread(() =>
        {
            var vm = new MainViewModel
            {
                CurrentProject = Project.CreateDefault("Empty")
            };
            string? lastSpoken = null;
            vm.Notifier.SpokenMessageGenerated += (_, msg) => lastSpoken = msg;

            vm.TogglePreviewAroundCut();

            Assert.False(vm.IsPlaying);
            Assert.False(vm.IsPreviewingAroundCut);
            Assert.Equal("Timeline is empty. Nothing to preview.", lastSpoken);
        });
    }

    [Fact]
    public void PausePlayback_WhilePreviewingAroundCut_StopsPreviewAndKeepsPlayhead()
    {
        RunOnStaThread(() =>
        {
            var vm = new MainViewModel
            {
                CurrentProject = CreateTwoClipProject(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10))
            };
            var announcements = new List<string>();
            vm.Notifier.SpokenMessageGenerated += (_, msg) => announcements.Add(msg);

            vm.SeekTo(TimeSpan.FromSeconds(10), allowSnap: false);
            announcements.Clear();

            vm.TogglePreviewAroundCut();
            vm.TickPlaybackAt(TimeSpan.FromSeconds(1.2));
            vm.PausePlayback();

            Assert.False(vm.IsPlaying);
            Assert.False(vm.IsPreviewingAroundCut);
            Assert.Equal(TimeSpan.FromSeconds(10), vm.PlayheadPosition);
            Assert.Equal("Preview stopped.", announcements.Last());
        });
    }
}
