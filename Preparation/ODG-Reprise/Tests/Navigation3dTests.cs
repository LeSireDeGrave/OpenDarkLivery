// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Numerics;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class Navigation3dTests
{
    private static readonly LiveryCamera Camera = new(0, 0, 3, Vector2.Zero);

    [Fact]
    public void RotationAndPanHaveIndependentAxesAndSensitivity()
    {
        var navigation = new Navigation3dPreferences(InvertRotationX: true, InvertPanY: true,
            RotationPercent: 200, PanPercent: 150);
        var rotated = navigation.Drag(Camera, false, 10, 10, 200, 300);
        Assert.Equal(-.18f, rotated.Yaw, 5);
        Assert.Equal(.18f, rotated.Pitch, 5);
        Assert.Equal(Camera.Pan, rotated.Pan);
        var panned = navigation.Drag(Camera, true, 10, 10, 200, 300);
        Assert.Equal(.075f, panned.Pan.X, 5);
        Assert.Equal(-.05f, panned.Pan.Y, 5);
        Assert.Equal(Camera.Yaw, panned.Yaw);
        Assert.Equal(Camera.Pitch, panned.Pitch);
    }

    [Fact]
    public void WheelDirectionAndSensitivityFollowTheProfile()
    {
        var defaults = Navigation3dPreferences.Default;
        var inverse = defaults with { InvertWheel = true, ZoomPercent = 200 };
        Assert.Equal(3 * .88f, defaults.Wheel(Camera, 1).Distance, 5);
        Assert.Equal(3 / (.88f * .88f), inverse.Wheel(Camera, 1).Distance, 5);
        Assert.Equal(3 * .88f * .88f, inverse.Wheel(Camera, -1).Distance, 5);
    }

    [Fact]
    public void ProfileSurvivesRestartAndOlderLayoutsUseDefaults()
    {
        var path = Path.Combine(TestOutput.WorkDirectory("navigation-3d"), "workspace-layout.json");
        File.WriteAllText(path, """{"Version":1}""");
        var store = new WorkspaceLayoutStore(path);
        Assert.Equal(Navigation3dPreferences.Default, store.Load().Navigation3d);
        var options = new Navigation3dPreferences(true, true, false, true, true, 140, 80, 175);
        var layout = store.Load();
        layout.Navigation3d = options;
        store.Save(layout);
        Assert.Equal(options, new WorkspaceLayoutStore(path).Load().Normalize().Navigation3d);
        Assert.Equal(100, (options with { ZoomPercent = int.MaxValue }).Normalize().ZoomPercent);
    }
}
