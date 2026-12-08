// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal enum AutoMeshEvidence { ObservedUv, ReconstructedJoin, ApproximateEnvelope, MultiviewDepth, TransferredUv, ReconstructedSurface, PanelInterpolation, EstimatedAi, ColmapComplement, DimensionalComponent, SegmentedComponent }
internal enum AutoMeshVehiclePart
{
    Unknown, Hood, Roof, Door, Fender, Bumper, Window, Headlight, TailLight, Mirror, Wheel, Wing, Diffuser, AirIntake,
    Rocker, Windscreen, SideWindow, RearWindow, Hatch, WheelArch, AirOutlet
}
internal enum AutoMeshMaterialFamily { Unspecified, BodyPaint, Glass, Rubber, Carbon, Metal, Plastic, Light }
internal readonly record struct AutoMeshPartLabel(AutoMeshVehiclePart Part, AutoMeshMaterialFamily Material, float Confidence,
    string Indicator);
internal sealed record AutoMeshSurfaceInfo(AutoMeshEvidence Evidence, AutoMeshVehiclePart Part, AutoMeshMaterialFamily MaterialFamily,
    float Confidence, string Indicator, bool VerifiedUv, bool VerifiedMaterial);
internal readonly record struct AutoMeshColorEvidence(int Views, int Dark, int Red, int BrightNeutral);

internal sealed class AutoMeshSemantics(Vector3 minimum, Vector3 maximum, float wheelbase)
{
    internal bool LikelyPaintable(Vector3 point, Vector3 normal)
    {
        var part = Classify(point, normal, false, default).Part;
        return part is AutoMeshVehiclePart.Hood or AutoMeshVehiclePart.Roof or AutoMeshVehiclePart.Door or AutoMeshVehiclePart.Fender;
    }

    internal AutoMeshPartLabel Classify(Vector3 p, Vector3 normal, bool observed, AutoMeshColorEvidence color)
    {
        var size = maximum - minimum;
        var height = Math.Max(size.Y, .0001f);
        var lateral = Math.Abs(p.X - (minimum.X + maximum.X) / 2) / Math.Max(size.X * .5f, .0001f);
        var y = (p.Y - minimum.Y) / height;
        var axial = p.Z >= 0 ? p.Z / Math.Max(maximum.Z, .0001f) : p.Z / Math.Max(-minimum.Z, .0001f);
        var end = Math.Abs(axial);
        var wheel = Math.Abs(Math.Abs(p.Z) - wheelbase / 2);
        var radius = Math.Min(Math.Max(-minimum.Y, height * .12f), wheelbase * .24f);
        var visibleDark = color.Views >= 2 && color.Dark >= 2 && color.Dark * 3 >= color.Views * 2;
        var visibleRed = color.Views >= 2 && color.Red >= 2 && color.Red * 3 >= color.Views * 2;
        var visibleBright = color.Views >= 2 && color.BrightNeutral >= 2 && color.BrightNeutral * 3 >= color.Views * 2;
        if (!observed)
        {
            if (lateral > .66 && y < .51 && MathF.Sqrt(wheel * wheel + p.Y * p.Y) < radius * 1.06f)
            {
                var hub = MathF.Sqrt(wheel * wheel + p.Y * p.Y) < radius * .57f && Math.Abs(normal.X) > .67f;
                return Label(AutoMeshVehiclePart.Wheel, hub && visibleBright ? AutoMeshMaterialFamily.Metal : AutoMeshMaterialFamily.Rubber,
                    hub && visibleBright ? .77f : .69f, hub && visibleBright ? "essieu + ton neutre clair" : "volume autour d’un essieu");
            }
            if (axial < -.65 && y is > .28f and < .75f && visibleRed)
                return Label(AutoMeshVehiclePart.TailLight, AutoMeshMaterialFamily.Light, .83f, "arrière + rouge dans plusieurs vues");
            if (axial > .62 && lateral > .46f && y is > .23f and < .67f && visibleBright)
                return Label(AutoMeshVehiclePart.Headlight, AutoMeshMaterialFamily.Light, .73f, "avant extérieur + ton clair dans plusieurs vues");
            if (visibleDark && y is > .58f and < .93f && axial is > -.78f and < .60f && normal.Y > -.28f)
                return Label(AutoMeshVehiclePart.Window, AutoMeshMaterialFamily.Glass, .72f, "zone d’habitacle + ton sombre dans plusieurs vues");
            if (!visibleDark && y is > .67f and < .86f && axial is > -.60f and < .43f
                && (Math.Abs(normal.X) > .52f && lateral > .52f || normal.Y > .18f && Math.Abs(normal.Z) > .41f))
                return Label(AutoMeshVehiclePart.Window, AutoMeshMaterialFamily.Glass, .48f, "bande inclinée de l’habitacle");
            if (y is > .47f and < .78f && lateral > .91f && axial is > -.09f and < .57f)
                return Label(AutoMeshVehiclePart.Mirror, AutoMeshMaterialFamily.Plastic, .43f, "saillie latérale à hauteur d’habitacle");
            if (axial > .61f && y is > .13f and < .47f && visibleDark && normal.Z > .30f)
                return Label(AutoMeshVehiclePart.AirIntake, AutoMeshMaterialFamily.Plastic, .69f, "face avant basse + ton sombre");
            if (axial < -.68f && y < .21f && normal.Z < -.25f)
                return Label(AutoMeshVehiclePart.Diffuser, AutoMeshMaterialFamily.Carbon, .44f, "partie inférieure arrière");
        }
        var paint = observed ? AutoMeshMaterialFamily.BodyPaint : AutoMeshMaterialFamily.Unspecified;
        if (axial < -.86f && y > .79f && normal.Y > .52f)
            return Label(AutoMeshVehiclePart.Wing, observed ? paint : AutoMeshMaterialFamily.Carbon, .38f, "volume horizontal haut en porte-à-faux arrière");
        if (y > .80f && end < .66f && normal.Y > .44f)
            return Label(AutoMeshVehiclePart.Roof, paint, .78f, "couronne supérieure");
        if (axial > .32f && y is > .44f and < .88f && normal.Y > .36f)
            return Label(AutoMeshVehiclePart.Hood, paint, .72f, "panneau supérieur avant");
        if (end > .75f && y < .65f && Math.Abs(normal.Z) > .40f)
            return Label(AutoMeshVehiclePart.Bumper, observed ? paint : AutoMeshMaterialFamily.Plastic, .62f, "extrémité basse orientée vers la caméra axiale");
        if (lateral > .55f && wheel < 1.32f * radius && y < .76f)
            return Label(AutoMeshVehiclePart.Fender, paint, .62f, "panneau latéral voisin d’un essieu");
        if (lateral > .54f && end < .65f && y is > .26f and < .77f && Math.Abs(normal.X) > .49f)
            return Label(AutoMeshVehiclePart.Door, paint, .55f, "panneau latéral entre les essieux");
        return Label(AutoMeshVehiclePart.Unknown, paint, 0, "indices insuffisants");
    }

    internal static string Name(AutoMeshVehiclePart part) => part switch
    {
        AutoMeshVehiclePart.Hood => "Capot", AutoMeshVehiclePart.Roof => "Toit", AutoMeshVehiclePart.Door => "Portières",
        AutoMeshVehiclePart.Fender => "Ailes", AutoMeshVehiclePart.Bumper => "Pare-chocs", AutoMeshVehiclePart.Window => "Vitrages",
        AutoMeshVehiclePart.Headlight => "Phares", AutoMeshVehiclePart.TailLight => "Feux arrière",
        AutoMeshVehiclePart.Mirror => "Rétroviseurs", AutoMeshVehiclePart.Wheel => "Roues", AutoMeshVehiclePart.Wing => "Aileron",
        AutoMeshVehiclePart.Diffuser => "Diffuseur", AutoMeshVehiclePart.AirIntake => "Entrées d'air",
        AutoMeshVehiclePart.Rocker => "Bas de caisse", AutoMeshVehiclePart.Windscreen => "Pare-brise",
        AutoMeshVehiclePart.SideWindow => "Vitres latérales", AutoMeshVehiclePart.RearWindow => "Lunette arrière",
        AutoMeshVehiclePart.Hatch => "Hayon", AutoMeshVehiclePart.WheelArch => "Passages de roues",
        AutoMeshVehiclePart.AirOutlet => "Sorties d’air", _ => "Pièce indéterminée"
    };

    private static AutoMeshPartLabel Label(AutoMeshVehiclePart part, AutoMeshMaterialFamily material, float confidence, string indicator) =>
        new(part, material, confidence, indicator);
}
