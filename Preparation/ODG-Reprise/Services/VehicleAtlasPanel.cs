// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.Services;

internal enum PanelEvidence { Estimated, Named, Confirmed }

internal sealed record VehicleAtlasPanel(int Id, string Name, PanelEvidence Evidence)
{
    internal string Label => $"{Name} · {(Evidence == PanelEvidence.Confirmed ? "confirmé" :
        Evidence == PanelEvidence.Named ? "nom du modèle" : "estimé")}";
}
