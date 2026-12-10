// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshFormComponentReport(string Name, AutoMeshVehiclePart Part, string[] FittingViews,
    string Source, int KeptTriangles, int RejectedTriangles, string? Detail = null, AutoMeshPanelCurveReport? Curves = null);
internal sealed record AutoMeshFormAxle(string Name, float CentreX, float CentreY, float CentreZ,
    double SpacingMetres, string SpacingBasis, double? DocumentedTrackMetres);
internal sealed record AutoMeshFormReport(AutoMeshFormProfile Profile, AutoMeshFormAxle[] Axles,
    AutoMeshFormDimension[] MissingMeasures, AutoMeshFormComponentReport[] Components, int RemovedApproximateTriangles,
    AutoMeshContinuity Continuity, int RejectedOutsideHeight, float? GroundY, float? RoofLimitY,
    int PreservedApproximateTriangles);
internal sealed record AutoMeshFormResult(AutoMeshPart[] Parts, Dictionary<string, AutoMeshSurfaceInfo> Evidence, AutoMeshFormReport Report);

internal static class AutoMeshForm
{
    internal static readonly AutoMeshVehiclePart[] SegmentedParts =
    [
        AutoMeshVehiclePart.Hood, AutoMeshVehiclePart.Fender, AutoMeshVehiclePart.Door, AutoMeshVehiclePart.Rocker,
        AutoMeshVehiclePart.Roof, AutoMeshVehiclePart.Windscreen, AutoMeshVehiclePart.SideWindow, AutoMeshVehiclePart.RearWindow,
        AutoMeshVehiclePart.Hatch, AutoMeshVehiclePart.Bumper, AutoMeshVehiclePart.Headlight, AutoMeshVehiclePart.TailLight,
        AutoMeshVehiclePart.Mirror, AutoMeshVehiclePart.Wing, AutoMeshVehiclePart.Diffuser, AutoMeshVehiclePart.WheelArch,
        AutoMeshVehiclePart.AirIntake, AutoMeshVehiclePart.AirOutlet
    ];

    internal static string MaskName(AutoMeshVehiclePart part) => $"piece-{part.ToString().ToLowerInvariant()}.png";

    private sealed record Replacement(AutoMeshPart Mesh, AutoMeshSurfaceInfo Evidence, Vector3 Min, Vector3 Max,
        AutoMeshSurfaceIndex? Contact);

    internal static AutoMeshFormResult Refine(DenseFit fit, AutoMeshPart[] baseline, Dictionary<string, AutoMeshSurfaceInfo> evidence,
        AutoMeshFormProfile profile, IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras,
        float spacing, CancellationToken token, bool refinePanels = true, bool protectAllPaint = false)
    {
        profile.Validate(fit.Report.Target);
        var training = captures.Where(capture => !capture.Holdout && cameras.ContainsKey(capture.Name)).ToArray();
        var paint = baseline.Where(part => part.Uvs != null).ToArray();
        var painted = new AutoMeshSurfaceIndex(paint.SelectMany(AutoMeshSurfaceIndex.Faces));
        var extraPaint = paint.Where(part => part != fit.Surface);
        using var visibility = AutoMeshMeasuredVisibility.Raster(fit, training, cameras, token,
            extraPaint: protectAllPaint ? null : extraPaint.FirstOrDefault(), protectFullPaint: true,
            additionalPaint: protectAllPaint ? extraPaint : null);
        var replacements = new List<Replacement>();
        var components = new List<AutoMeshFormComponentReport>();
        var axles = new List<AutoMeshFormAxle>();
        var tyresAtGround = new List<float>();
        foreach (var group in (fit.WheelCenters ?? []).GroupBy(wheel => IsFront(wheel.Wheel)))
        {
            var wheels = group.ToArray();
            if (wheels.Length != 2) continue;
            var left = wheels.Single(wheel => wheel.Wheel is DenseWheel.FrontLeft or DenseWheel.RearLeft);
            var right = wheels.Single(wheel => wheel.Wheel is DenseWheel.FrontRight or DenseWheel.RearRight);
            var axle = (left.Position + right.Position) / 2;
            var axis = Vector3.Normalize(left.Position - right.Position);
            var groupName = group.Key ? "Avant" : "Arrière";
            var diameter = profile.Measure(group.Key ? AutoMeshFormDimension.FrontTyreDiameter : AutoMeshFormDimension.RearTyreDiameter);
            var width = profile.Measure(group.Key ? AutoMeshFormDimension.FrontTyreWidth : AutoMeshFormDimension.RearTyreWidth);
            var rim = profile.Measure(group.Key ? AutoMeshFormDimension.FrontRimDiameter : AutoMeshFormDimension.RearRimDiameter);
            var measuredTrack = Vector3.Distance(left.Position, right.Position);
            var track = profile.MarksOnOuterHub && width != null ? measuredTrack - width.Value : measuredTrack;
            axles.Add(new(groupName, axle.X, axle.Y, axle.Z, track,
                profile.MarksOnOuterHub && width == null ? "Écartement des centres visibles, voie inconnue"
                : profile.MarksOnOuterHub ? "Centres visibles triangulés, largeur du pneu déduite" : "Centres des roues triangulés",
                profile.Measure(group.Key ? AutoMeshFormDimension.FrontTrack : AutoMeshFormDimension.RearTrack)?.Value));
            if (diameter == null || width == null)
            {
                components.Add(new($"Roues · {groupName}", AutoMeshVehiclePart.Wheel, [],
                    "Centres multivues", 0, 0, "Diamètre ou largeur de pneu à documenter."));
                continue;
            }
            if (!float.IsFinite(axis.LengthSquared()) || track <= width.Value || diameter.Value >= fit.Report.WheelbaseMetres)
                throw new InvalidDataException($"Cotes de roues incohérentes : essieu {groupName.ToLowerInvariant()}.");
            foreach (var wheel in wheels)
            {
                token.ThrowIfCancellationRequested();
                var outward = wheel == left ? axis : -axis;
                var center = profile.MarksOnOuterHub ? wheel.Position - .5f * width.Value * outward : wheel.Position;
                if (!diameter.Estimated && !width.Estimated)
                    tyresAtGround.Add(center.Y - diameter.Value / 2);
                var name = $"Roue {AutoMeshDense.WheelLabel(wheel.Wheel)}";
                var source = $"Centre triangulé ({wheel.ErrorPixels:F2} px), diamètre et largeur : {diameter.Source} / {width.Source}"
                    + (diameter.Estimated || width.Estimated ? " · cote estimée" : "");
                var tyre = Revolve(name + " · pneumatique", 3, center, outward, TireProfile(diameter.Value / 2, width.Value / 2, rim?.Value / 2), true);
                var kept = Add(tyre, AutoMeshVehiclePart.Wheel, AutoMeshMaterialFamily.Rubber, AutoMeshEvidence.DimensionalComponent, source, []);
                if (kept && rim is { } ring && ring.Value < diameter.Value)
                {
                    var halfWidth = width.Value / 2;
                    var radius = ring.Value / 2;
                    var wheelFace = Revolve(name + " · jante", 4, center, outward,
                        [new(.34f * halfWidth, .02f * radius), new(.38f * halfWidth, .30f * radius),
                            new(.67f * halfWidth, .70f * radius), new(.80f * halfWidth, .94f * radius),
                            new(.71f * halfWidth, radius)], false);
                    Add(wheelFace, AutoMeshVehiclePart.Wheel, AutoMeshMaterialFamily.Metal, AutoMeshEvidence.DimensionalComponent,
                        ring.Source + " · profil de jante estimé", []);
                }
            }
        }

        foreach (var part in SegmentedParts)
        {
            token.ThrowIfCancellationRequested();
            var mask = MaskName(part);
            var views = training.Where(capture => File.Exists(Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!, mask))).ToArray();
            if (views.Length == 0) continue;
            var name = AutoMeshSemantics.Name(part) + " · contours calibrés";
            var basis = "Contours complets annotés sur les vues d’ajustement";
            try
            {
                var hull = AutoMeshPerspectiveHull.Reconstruct(fit, views, cameras, spacing / 2, token, mask);
                var (material, family) = part switch
                {
                    AutoMeshVehiclePart.Windscreen or AutoMeshVehiclePart.SideWindow or AutoMeshVehiclePart.RearWindow
                        => (10, AutoMeshMaterialFamily.Glass),
                    AutoMeshVehiclePart.Headlight => (12, AutoMeshMaterialFamily.Light),
                    AutoMeshVehiclePart.TailLight => (13, AutoMeshMaterialFamily.Light),
                    AutoMeshVehiclePart.Diffuser or AutoMeshVehiclePart.Wing => (1, AutoMeshMaterialFamily.Carbon),
                    _ => (8, AutoMeshMaterialFamily.Unspecified)
                };
                Add(hull.Surface with { Name = name, Material = material }, part, family,
                    AutoMeshEvidence.SegmentedComponent, basis, hull.FittingViews);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException)
            {
                components.Add(new(name, part, views.Select(view => view.Name).ToArray(), basis, 0, 0, ex.Message));
            }
        }

        var output = new List<AutoMeshPart>();
        var provenance = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var removed = 0;
        var preserved = 0;
        var outOfHeight = 0;
        var height = profile.Measure(AutoMeshFormDimension.Height);
        tyresAtGround.Sort();
        float? ground = profile.ConstrainHeight && height is { Estimated: false } && tyresAtGround.Count == 4
            ? (tyresAtGround[1] + tyresAtGround[2]) / 2 : null;
        var roofLimit = ground + height?.Value;
        foreach (var part in baseline)
        {
            token.ThrowIfCancellationRequested();
            var info = evidence[part.Name];
            var near = replacements.Where(competitor => CouldReplace(info.Part, competitor.Evidence.Part)).ToArray();
            if (part.Uvs != null || info.VerifiedUv || near.Length == 0 && ground == null)
            {
                output.Add(part);
                provenance.Add(part.Name, info);
                continue;
            }
            var indices = new List<uint>(part.Indices.Length);
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                var face = new AutoMeshSurfaceIndex.Face(part.Points[part.Indices[i]],
                    part.Points[part.Indices[i + 1]], part.Points[part.Indices[i + 2]]);
                var center = face.Center;
                if (ground is { } yMin && roofLimit is { } yMax
                    && (center.Y < yMin - spacing / 2 || center.Y > yMax + spacing / 2)) { outOfHeight++; continue; }
                var withinBounds = false;
                var replaces = false;
                foreach (var candidate in near)
                {
                    if (Vector3.Clamp(center, candidate.Min, candidate.Max) != center) continue;
                    withinBounds = true;
                    if (candidate.Contact is { } contact && contact.Nearest(center, 1.5f * spacing, face.Normal, .2f) == null
                        && !contact.Crosses(face)) continue;
                    replaces = true;
                    break;
                }
                if (replaces) { removed++; continue; }
                if (withinBounds) preserved++;
                indices.Add(part.Indices[i]); indices.Add(part.Indices[i + 1]); indices.Add(part.Indices[i + 2]);
            }
            if (indices.Count == 0) continue;
            output.Add(part with { Indices = indices.ToArray() });
            provenance.Add(part.Name, info);
        }
        foreach (var replacement in replacements)
        {
            output.Add(replacement.Mesh);
            provenance.Add(replacement.Mesh.Name, replacement.Evidence);
        }
        return new(output.ToArray(), provenance, new(profile, axles.ToArray(),
            Enum.GetValues<AutoMeshFormDimension>().Where(key => profile.Measure(key) == null).ToArray(),
            components.ToArray(), removed, AutoMeshFusion.Continuity(output), outOfHeight, ground, roofLimit, preserved));

        bool Add(AutoMeshPart mesh, AutoMeshVehiclePart part, AutoMeshMaterialFamily material,
            AutoMeshEvidence basis, string source, string[] views)
        {
            var indices = new List<uint>(mesh.Indices.Length);
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            var i = 0;
            foreach (var face in AutoMeshSurfaceIndex.Faces(mesh))
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                if (PreservesPaint(face))
                {
                    indices.Add(mesh.Indices[i]); indices.Add(mesh.Indices[i + 1]); indices.Add(mesh.Indices[i + 2]);
                    min = Vector3.Min(min, Vector3.Min(face.A, Vector3.Min(face.B, face.C)));
                    max = Vector3.Max(max, Vector3.Max(face.A, Vector3.Max(face.B, face.C)));
                }
                i += 3;
            }
            var retained = mesh with { Indices = indices.ToArray() };
            AutoMeshPanelCurveReport? curveReport = null;
            var segmented = refinePanels && basis == AutoMeshEvidence.SegmentedComponent && indices.Count > 0;
            if (segmented && part is not (AutoMeshVehiclePart.Headlight or AutoMeshVehiclePart.TailLight))
                (retained, curveReport) = AutoMeshPanelCurvature.Fit(retained, spacing / 2, token,
                    point => painted.Nearest(point, .003f + .10f * spacing) != null, PreservesPaint);
            if (curveReport is { MovedVertices: > 0 }) source += " · courbure sous contrainte";
            components.Add(new(mesh.Name, part, views, source, indices.Count / 3,
                (mesh.Indices.Length - indices.Count) / 3, Curves: curveReport));
            if (indices.Count == 0) return false;
            var margin = new Vector3(spacing);
            replacements.Add(new(retained,
                new(basis, part, material, 0, source, false, false), min - margin, max + margin,
                segmented ? new(AutoMeshSurfaceIndex.Faces(retained)) : null));
            return true;
        }

        bool PreservesPaint(AutoMeshSurfaceIndex.Face face) =>
            !painted.Crosses(face) && painted.Nearest(face.Center, .003f, face.Normal, .5f) == null
            && !visibility.OccludesPaint(face, .002f);
    }

    private static bool IsFront(DenseWheel wheel) => wheel is DenseWheel.FrontLeft or DenseWheel.FrontRight;

    private static bool CouldReplace(AutoMeshVehiclePart original, AutoMeshVehiclePart replacement) =>
        original == replacement || original == AutoMeshVehiclePart.Window
            && replacement is AutoMeshVehiclePart.Windscreen or AutoMeshVehiclePart.SideWindow or AutoMeshVehiclePart.RearWindow;

    private static Vector2[] TireProfile(float radius, float width, float? rim)
    {
        var inner = rim is { } measured && measured < radius ? measured : radius * .67f;
        return [new(-.74f * width, inner), new(-width, inner + .22f * (radius - inner)), new(-.91f * width, .96f * radius),
            new(-.63f * width, radius), new(.63f * width, radius), new(.91f * width, .96f * radius),
            new(width, inner + .22f * (radius - inner)), new(.74f * width, inner)];
    }

    private static AutoMeshPart Revolve(string name, int material, Vector3 center, Vector3 axis, Vector2[] profile, bool closed)
    {
        const int steps = 64;
        var vertical = Vector3.Normalize(Vector3.UnitY - axis * Vector3.Dot(axis, Vector3.UnitY));
        var horizontal = Vector3.Cross(axis, vertical);
        var points = new Vector3[profile.Length * steps];
        var normals = new Vector3[points.Length];
        var indices = new List<uint>();
        for (var row = 0; row < profile.Length; row++)
        for (var j = 0; j < steps; j++)
        {
            var angle = j * MathF.Tau / steps;
            points[row * steps + j] = center + axis * profile[row].X
                + (vertical * MathF.Cos(angle) + horizontal * MathF.Sin(angle)) * profile[row].Y;
        }
        for (var row = 0; row < (closed ? profile.Length : profile.Length - 1); row++)
        for (var j = 0; j < steps; j++)
        {
            var nextRow = (row + 1) % profile.Length;
            var next = (j + 1) % steps;
            var (a, b, c, d) = (row * steps + j, row * steps + next, nextRow * steps + j, nextRow * steps + next);
            if (closed)
            {
                Triangle(a, b, c);
                Triangle(b, d, c);
            }
            else
            {
                Triangle(a, c, b);
                Triangle(b, c, d);
            }
        }
        for (var i = 0; i < normals.Length; i++) normals[i] = Vector3.Normalize(normals[i]);
        return new(name, material, points, normals, null, indices.ToArray());

        void Triangle(int a, int b, int c)
        {
            var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            normals[a] += normal; normals[b] += normal; normals[c] += normal;
            indices.Add((uint)a); indices.Add((uint)b); indices.Add((uint)c);
        }
    }
}
