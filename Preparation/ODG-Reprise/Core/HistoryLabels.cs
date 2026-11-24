// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Core;

public sealed record HistoryStep(long StateId, string LabelKey, bool IsCurrent, bool IsFuture);

/// <summary>Central compatibility map for existing command names and property identifiers.
/// New commands can expose HistoryLabelKey directly. Unknown names never leak into user-facing history.</summary>
public static class HistoryLabels
{
    private static readonly Dictionary<string, string> Keys = new()
    {
        ["Texte sur chemin"] = "TextPath", ["Déplacement sur le chemin"] = "TextPathMove",
        ["Retirer du chemin"] = "TextPathRemove", ["Retourner le texte"] = "TextPathReverse",
        ["Décalage du texte sur chemin"] = "TextPathChange", ["Alignement du texte sur chemin"] = "TextPathChange",
        ["Côté du texte sur chemin"] = "TextPathChange",
        ["ShadowEnabled"] = "Shadow", ["ShadowColor"] = "Shadow", ["ShadowOpacity"] = "Shadow",
        ["ShadowOffsetX"] = "Shadow", ["ShadowOffsetY"] = "Shadow", ["ShadowBlur"] = "Shadow",
        ["Déplacer"] = "Move", ["PositionX"] = "Move", ["PositionY"] = "Move",
        ["Redimensionner"] = "Resize", ["Width"] = "Resize", ["Height"] = "Resize",
        ["PolygonOuterWidth"] = "Resize", ["PolygonOuterHeight"] = "Resize", ["StarOuterWidth"] = "Resize", ["StarOuterHeight"] = "Resize",
        ["Pivoter"] = "Rotate", ["RotationDegrees"] = "Rotate",
        ["CornerRadius"] = "Corner", ["OuterCornerRadius"] = "Corner", ["InnerCornerRadius"] = "Corner",
        ["PathCornerRadius"] = "Corner", ["Arrondir les angles"] = "Corner",
        ["Union"] = "Union", ["Différence A − B"] = "Difference", ["Intersection"] = "Intersection", ["Exclusion (XOR)"] = "Xor",
        ["Déplacer un nœud"] = "Node", ["Ajouter un nœud"] = "Node", ["Supprimer un nœud"] = "Node",
        ["Changer le type de nœud"] = "Node", ["Ouvrir ou fermer le tracé"] = "Node", ["Convertir le segment en ligne"] = "Node",
        ["Modifier une poignée Bézier"] = "Bezier", ["Convertir le segment en Bézier"] = "Bezier",
        ["Aplatir"] = "Flatten", ["Créer une copie et aplatir"] = "FlattenCopy",
        ["Convertir en bitmap"] = "Bitmap",
        ["Fusionner les calques"] = "MergeLayers",
        ["Fusionner le contenu du calque"] = "MergeLayerContent",
        ["Créer un clone lié"] = "CloneCreate", ["Rompre le lien"] = "CloneBreak",
        ["Créer"] = "Create", ["Supprimer"] = "Delete", ["Supprimer la source et traiter ses clones"] = "Delete", ["Dupliquer"] = "Duplicate",
        ["Convertir en chemin"] = "Convert", ["Grouper"] = "Group", ["Dégrouper"] = "Ungroup",
        ["Déplacer le pivot"] = "Pivot", ["RotationPivotX"] = "Pivot", ["RotationPivotY"] = "Pivot",
        ["Miroir horizontal"] = "Mirror", ["Miroir vertical"] = "Mirror", ["Symétrie assistée"] = "Symmetry",
        ["Décalage de contour"] = "Offset", ["Réparer le chemin"] = "Repair",
        ["StarPointCount"] = "Parameters", ["PolygonSideCount"] = "Parameters", ["SideCount"] = "Parameters",
        ["InnerRadiusPercent"] = "Parameters", ["StartRadius"] = "Parameters", ["EndRadius"] = "Parameters",
        ["Turns"] = "Parameters", ["Direction"] = "Parameters", ["TriangleKind"] = "Parameters",
        ["Name"] = "Rename", ["Renommer un objet"] = "Rename", ["Renommer un calque"] = "Rename",
        ["Réordonner un calque"] = "Layer", ["Déplacer vers un calque"] = "Layer",
        ["Modifier la visibilité du calque"] = "Layer", ["Modifier le verrouillage du calque"] = "Layer",
        ["StrokeWidth"] = "Appearance", ["FillColor"] = "Appearance", ["StyleOpacity"] = "Appearance",
        ["Modifier le dégradé"] = "Appearance", ["Dégradé"] = "Appearance", ["Pipette"] = "Appearance",
        ["Modifier les propriétés"] = "Appearance", ["Permuter contour et remplissage"] = "Appearance"
    };

    public static string ResourceKey(string? name) => "History." + (name != null && Keys.TryGetValue(name, out var key) ? key : "Change");
}
