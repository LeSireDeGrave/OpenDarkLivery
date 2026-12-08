// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshCleanupTests
{
    [Fact]
    public void RemovesOnlyCoveredApproximationsAndDoesNotWeldUvVertices()
    {
        var observed = new AutoMeshPart("Peinture", 0,
            [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, 0, 0)],
            Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            [new(.1f, 0), new(1, 0), new(0, 1), new(.9f, .8f)], [0, 1, 2, 3, 1, 2]);
        var calibrated = new AutoMeshPart("Vitre calibrée", 10,
            [new(2, 0, 0), new(3, 0, 0), new(2, 1, 0)], Enumerable.Repeat(Vector3.UnitZ, 3).ToArray(), null, [0, 1, 2]);
        var approximate = new AutoMeshPart("Enveloppe vitrée", 10,
            [new(2, 0, .003f), new(3, 0, .003f), new(2, 1, .003f), new(4, 0, 0), new(5, 0, 0), new(4, 1, 0)],
            Enumerable.Repeat(-Vector3.UnitZ, 6).ToArray(), null, [0, 1, 2, 3, 4, 5, 3, 4, 5, 3, 3, 4]);
        var source = new Dictionary<string, AutoMeshSurfaceInfo>
        {
            [observed.Name] = new(AutoMeshEvidence.ObservedUv, AutoMeshVehiclePart.Unknown, AutoMeshMaterialFamily.BodyPaint,
                1, "mesuré", true, false),
            [calibrated.Name] = new(AutoMeshEvidence.SegmentedComponent, AutoMeshVehiclePart.Windscreen,
                AutoMeshMaterialFamily.Glass, 1, "calibré", false, false),
            [approximate.Name] = new(AutoMeshEvidence.ApproximateEnvelope, AutoMeshVehiclePart.Window,
                AutoMeshMaterialFamily.Glass, 0, "approximatif", false, false)
        };
        var token = CancellationToken.None;
        var audit = AutoMeshCleanup.Audit([observed, calibrated, approximate], source, token);
        Assert.Equal(1, audit["ObservedUv"].CoincidentVertices);
        Assert.Equal(1, audit["ApproximateEnvelope"].Degenerate);
        var result = AutoMeshCleanup.Repair([observed, calibrated, approximate], source, .025f, token);
        Assert.Same(observed, result.Parts[0]);
        Assert.Equal(new uint[] { 3, 4, 5 }, result.Parts[2].Indices);
        var stats = result.Changes[approximate.Name];
        Assert.Equal(1, stats.Competing);
        Assert.Equal(1, stats.Duplicate);
        Assert.Equal(3, stats.NormalCorrections);
    }
}
