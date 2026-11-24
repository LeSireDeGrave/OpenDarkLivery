// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>UI invalidation only; never stored in the document.</summary>
public enum PropertyUpdateKind
{
    Translation,
    Paint,
    VisualBounds,
    Geometry
}
