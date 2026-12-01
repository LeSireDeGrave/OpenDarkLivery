// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class StudioTimelineTests
{
    [Fact]
    public void FullTurnTravelZoomAndCutUseTimelineTime()
    {
        var first = StudioShot.From(new(0, 0, 3, Vector2.Zero));
        var second = first with { Id = Guid.NewGuid(), Azimuth = 360, Distance = 2, PanX = .1, Focal = 70, TrackX = .32 };
        var track = StudioPresentation.New(first) with
        {
            Duration = 4,
            Shots = [first, second],
            Keys = [new(first.Id, 0, StudioTransition.Linear), new(second.Id, 4, StudioTransition.Linear)]
        };
        var middle = track.At(2, first);
        Assert.Equal(180, middle.Azimuth);
        Assert.Equal(2.5, middle.Distance);
        Assert.Equal(.05, middle.PanX);
        Assert.Equal(.16, middle.TrackX);
        Assert.Equal((70 + first.Focal) / 2, middle.Focal, 10);
        var cut = track with { Keys = [track.Keys[0], track.Keys[1] with { Transition = StudioTransition.Cut }] };
        Assert.Equal(first, cut.At(3.9, first));
        Assert.Equal(second, cut.At(4, first));
        Assert.Equal(96, StudioPresentation.Frames(4, 24));
        Assert.Equal(100_000, StudioPresentation.Frames(100, 1000));
    }

    [Fact]
    public async Task CancellingASequenceLeavesOnlyCompletedFrames()
    {
        var root = Path.Combine(TestOutput.WorkDirectory("sequence-video"), Guid.NewGuid().ToString("N"));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StudioVideoEncoder.Export(root, new(StudioVideoFormat.PngSequence, 7, 5, 24, 0), 2, null,
                (_, _) => Task.FromResult(new byte[] { 1, 2, 3 }),
                (_, _) => cancellation.Cancel(), cancellation.Token));
        Assert.Single(Directory.EnumerateFiles(root));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Directory.EnumerateFiles(root).Single()));
    }
}
