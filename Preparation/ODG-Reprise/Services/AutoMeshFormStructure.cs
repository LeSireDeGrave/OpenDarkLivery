// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshFormStructureResult(AutoMeshPart[] Parts, AutoMeshFormMeasure[] Cotes);

internal static class AutoMeshFormStructure
{
    private sealed record Family(float Length, float Width, float Height, float Wheelbase, float FrontOverhangShare,
        float Shoulder, float RoofWidth, float RoofFront, float RoofRear, float FrontEndHeight, float RearEndHeight);
    private readonly record struct Section(float Z, float HalfWidth, float Top, float ShoulderWidth);

    internal static AutoMeshFormStructureResult Build(AutoMeshFormProfile profile)
    {
        profile.Validate(profile.Atlas);
        var defaults = profile.Family switch
        {
            AutoMeshBodyFamily.CompetitionGt => new Family(4.55f, 1.99f, 1.22f, 2.64f, .52f, .58f, .63f, .16f, .19f, .45f, .51f),
            AutoMeshBodyFamily.EndurancePrototype => new Family(4.95f, 2f, 1.05f, 2.95f, .47f, .52f, .46f, .17f, .11f, .32f, .57f),
            AutoMeshBodyFamily.SingleSeater => new Family(5.20f, 1.65f, .98f, 3.40f, .55f, .49f, .34f, .10f, .12f, .20f, .33f),
            AutoMeshBodyFamily.RallyHatchback => new Family(4.02f, 1.81f, 1.37f, 2.57f, .56f, .53f, .74f, .22f, .31f, .42f, .71f),
            AutoMeshBodyFamily.Sedan => new Family(4.64f, 1.82f, 1.46f, 2.78f, .46f, .53f, .72f, .21f, .19f, .44f, .45f),
            AutoMeshBodyFamily.Coupe => new Family(4.40f, 1.85f, 1.34f, 2.64f, .54f, .55f, .65f, .17f, .22f, .43f, .49f),
            _ => new Family(4.36f, 1.86f, 1.40f, 2.66f, .57f, .54f, .70f, .21f, .25f, .43f, .63f)
        };
        var used = new List<AutoMeshFormMeasure>();
        var wheelbase = Resolve(AutoMeshFormDimension.Wheelbase, defaults.Wheelbase);
        var length = Resolve(AutoMeshFormDimension.Length, wheelbase * defaults.Length / defaults.Wheelbase);
        var width = Resolve(AutoMeshFormDimension.Width, defaults.Width);
        var height = Resolve(AutoMeshFormDimension.Height, defaults.Height);
        var room = length - wheelbase;
        var overhangFront = Resolve(AutoMeshFormDimension.FrontOverhang, room * defaults.FrontOverhangShare);
        var overhangRear = Resolve(AutoMeshFormDimension.RearOverhang, room - overhangFront);
        var roofHeight = Resolve(AutoMeshFormDimension.RoofHeight, height);
        var roofOffset = Resolve(AutoMeshFormDimension.RoofOffset, 0);
        var widthFront = .5f * Resolve(AutoMeshFormDimension.FrontFenderWidth, width);
        var widthRear = .5f * Resolve(AutoMeshFormDimension.RearFenderWidth, width);
        if (room <= 0 || overhangFront <= 0 || overhangRear <= 0)
            throw new InvalidDataException("La longueur et les porte-à-faux doivent encadrer les deux essieux.");
        if (profile.Measure(AutoMeshFormDimension.Length) != null
            && MathF.Abs(overhangFront + overhangRear - room) > .005f)
            throw new InvalidDataException("La longueur diffère de la somme des porte-à-faux et de l’empattement.");
        if (MathF.Abs(roofOffset) >= .35f * wheelbase)
            throw new InvalidDataException("Position du pavillon incohérente avec l’empattement.");
        var frontAxle = wheelbase / 2;
        var low = .12f * height;
        var shoulder = defaults.Shoulder * height;
        var angle = Resolve(AutoMeshFormDimension.WindscreenAngle, 31.0f);
        var roofFront = Math.Min(roofOffset + defaults.RoofFront * wheelbase, .40f * wheelbase);
        var roofRear = Math.Max(roofOffset - defaults.RoofRear * wheelbase, -.40f * wheelbase);
        var screenBase = Math.Clamp(roofFront + (roofHeight - shoulder) / MathF.Tan(angle * MathF.PI / 180),
            roofFront + .03f * wheelbase, frontAxle + .45f * overhangFront);
        var rearGlassBase = Math.Max(roofRear - .14f * wheelbase, -frontAxle - .42f * overhangRear);
        var frontWidth = Math.Min(widthFront, .5f * width);
        var rearWidth = Math.Min(widthRear, .5f * width);
        var stations = new[]
        {
            new Section(-frontAxle - overhangRear, .79f * rearWidth, defaults.RearEndHeight * height, .93f),
            new Section(rearGlassBase, widthRear, Math.Max(.95f * shoulder, defaults.RearEndHeight * height), .90f),
            new Section(roofRear, .5f * width * .91f, .98f * roofHeight, defaults.RoofWidth),
            new Section(roofOffset, .5f * width * .90f, roofHeight, defaults.RoofWidth),
            new Section(roofFront, .5f * width * .92f, .98f * roofHeight, defaults.RoofWidth),
            new Section(screenBase, widthFront, shoulder, .92f),
            new Section(frontAxle + overhangFront, .76f * frontWidth, defaults.FrontEndHeight * height, .91f)
        };
        var sections = new[] { "Hayon ou pont arrière", "Transition arrière", "Pavillon arrière", "Pavillon avant", "Baie avant", "Capot et face avant" };
        if (stations.Zip(stations.Skip(1)).Any(pair => pair.First.Z >= pair.Second.Z))
            throw new InvalidDataException("Les stations longitudinales de la base se chevauchent.");
        var guide = new AutoMeshGuideCurve(stations.Select(section => section.Z).ToArray(),
            stations.Select(section => new Vector3(section.HalfWidth, section.Top, section.ShoulderWidth)).ToArray());
        var parts = sections.Select(Panel).ToList();
        parts.Add(End("Fermeture de la face avant", stations[^1], true));
        parts.Add(End("Fermeture de la face arrière", stations[0], false));
        return new(parts.ToArray(), used.ToArray());

        float Resolve(AutoMeshFormDimension key, float fallback)
        {
            var value = profile.Measure(key) ?? new(key, fallback, "Proportion de la famille " + AutoMeshFormProfile.Name(profile.Family), true);
            used.Add(value);
            return value.Value;
        }

        (Vector3 Point, Vector3 Normal) Sample(Section section, Vector3 slope, int side)
        {
            var angle = (side % 48) * MathF.Tau / 48;
            var (sin, cos) = MathF.SinCos(angle);
            var y = (1 + sin) / 2;
            var heightSlope = cos / 2;
            var shoulder = 1 - (1 - section.ShoulderWidth) * y * y;
            var widthAtY = section.HalfWidth * shoulder;
            var radial = new Vector3(-sin * widthAtY - cos * section.HalfWidth * 2 * (1 - section.ShoulderWidth) * y * heightSlope,
                (section.Top - low) * heightSlope, 0);
            var longitudinal = new Vector3(cos * (slope.X * shoulder + section.HalfWidth * slope.Z * y * y), slope.Y * y, 1);
            return (new(cos * widthAtY, low + (section.Top - low) * y, section.Z),
                Vector3.Normalize(Vector3.Cross(radial, longitudinal)));
        }

        AutoMeshPart Panel(string name, int segment)
        {
            const int around = 48;
            var first = stations[segment];
            var last = stations[segment + 1];
            var rows = Math.Max(4, (int)MathF.Ceiling((last.Z - first.Z) / .04f));
            var points = new Vector3[(rows + 1) * around];
            var normals = new Vector3[points.Length];
            var indices = new List<uint>(rows * around * 6);
            for (var row = 0; row <= rows; row++)
            {
                var t = (float)row / rows;
                var (value, slope) = guide.Sample(segment, t);
                var section = row == 0 ? first : row == rows ? last
                    : new(first.Z + t * (last.Z - first.Z), value.X, value.Y, value.Z);
                for (var i = 0; i < around; i++)
                {
                    var index = row * around + i;
                    (points[index], normals[index]) = Sample(section, slope, i);
                }
            }
            for (var row = 0; row < rows; row++)
            for (var i = 0; i < around; i++)
            {
                var next = (i + 1) % around;
                var (a, b, c, d) = ((uint)(row * around + i), (uint)(row * around + next),
                    (uint)((row + 1) * around + i), (uint)((row + 1) * around + next));
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(b); indices.Add(d); indices.Add(c);
            }
            return new(name, 0, points, normals, null, indices.ToArray());
        }

        AutoMeshPart End(string name, Section section, bool forward)
        {
            var points = Enumerable.Range(0, 48).Select(index => Sample(section, Vector3.Zero, index).Point)
                .Append(new(0, (section.Top + low) / 2, section.Z)).ToArray();
            var normals = Enumerable.Repeat(forward ? Vector3.UnitZ : -Vector3.UnitZ, points.Length).ToArray();
            var indices = Enumerable.Range(0, 48).SelectMany(index => forward
                ? new uint[] { 48, (uint)index, (uint)((index + 1) % 48) }
                : new uint[] { 48, (uint)((index + 1) % 48), (uint)index }).ToArray();
            return new(name, 0, points, normals, null, indices);
        }
    }
}
