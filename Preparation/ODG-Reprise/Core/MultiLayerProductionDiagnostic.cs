// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

public sealed record GraphicsLayerInfo(Guid Id, string Name)
{
    public static GraphicsLayerInfo From(ILayer layer) => new(layer.Id, layer.Name);

    public string Label => Name;
}

/// <summary>Read-only production diagnostic, reusable by a future preflight consumer.</summary>
public sealed record LayerMergeDiagnostic(GraphicsLayerInfo A, GraphicsLayerInfo B, GraphicsLayerInfo Destination)
{
    public const string Code = "graphics.multiple-source-layers";
    public const string Title = "Opération sur plusieurs calques";
    public const string ConfirmationTitle = "Opération sur plusieurs calques";

    public string Details => $"A : {A.Label}\nB : {B.Label}\nDestination : {Destination.Label}";
    public string PanelMessage => Title + "\nLes objets appartiennent à plusieurs calques.\n" + Details;
    public string ConfirmationMessage => "Les objets sélectionnés appartiennent à plusieurs calques.\nRésultat : " + Destination.Label;
    public static LayerMergeDiagnostic? Analyze(ILayer a, ILayer b, ILayer destination) =>
        a.Id == b.Id ? null : new(GraphicsLayerInfo.From(a), GraphicsLayerInfo.From(b), GraphicsLayerInfo.From(destination));
}
