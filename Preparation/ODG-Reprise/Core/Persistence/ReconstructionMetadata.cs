// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record BlenderLink(Guid Channel, string SourceSha256)
{
    internal bool IsValid => Channel != Guid.Empty && SourceSha256 is { Length: 64 }
        && SourceSha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

internal enum AutoMeshStyle { GT, Prototype, Monoplace, Rallye, Tourisme }
internal enum AutoMeshFidelity { Parametric, ReferenceRefined, VerifiedUv, MultiView }
internal sealed record AutoMeshProfile(int Version, AutoMeshStyle Style, float Length, float FrontWidth, float RearWidth,
    float Wheelbase, float RoofHeight, float TireRadius, int Samples, AutoMeshFidelity Fidelity = AutoMeshFidelity.Parametric,
    float FrontRoof = .22f, float RearRoof = -.61f);

internal sealed record AutoMeshVector(float X, float Y, float Z)
{
#if ODL_STUDIO_3D
    internal Vector3 Value => new(X,Y,Z);
#endif
}

internal sealed record AutoMeshFeatureScore(string Name, double? InitialError, double? RefinedError, string Unit);
internal sealed record AutoMeshSilhouetteScore(string View, bool Holdout, double InitialIoU, double RefinedIoU,
    double InitialWidthError, double RefinedWidthError, double InitialHeightError, double RefinedHeightError,
    AutoMeshFeatureScore[] Features);
internal sealed record AutoMeshReprojection(string View, bool Holdout, double ErrorPixels);
internal sealed record AutoMeshTrack(int Code, AutoMeshVector Position, AutoMeshReprojection[] Reprojection);
internal sealed record AutoMeshMultiViewReport(string Provenance, AutoMeshSilhouetteScore[] Views,
    AutoMeshTrack[]? Tracks = null);
