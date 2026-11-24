// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>v30 autonomous master. Geometry is owned data, never a source reference.</summary>
public sealed class VectorMasterData
{
    public PathShapeData Geometry { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public System.Collections.Generic.List<PathShapeData>? Appearance { get; set; }
    public DocumentAffine[]? ContourTransforms { get; set; }
    public ReflectionState Reflection { get; set; }
    public double InitialWidth { get; set; }
    public double InitialHeight { get; set; }
}
