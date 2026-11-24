// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Core;

public enum DxfExportScope { Document, Selection, Layer }
public enum DxfExportUnit { Millimeters, Centimeters, Inches }
public sealed record DxfExportOptions
{
    public DxfExportScope Scope { get; init; }
    public DxfExportUnit Unit { get; init; }
    public Guid? LayerId { get; init; }
    public IReadOnlyCollection<IShape> Selection { get; init; } = Array.Empty<IShape>();
    internal double MillimetersPerUnit => Unit switch
    {
        DxfExportUnit.Millimeters => 1,
        DxfExportUnit.Centimeters => 10,
        DxfExportUnit.Inches => 25.4,
        _ => throw new ArgumentOutOfRangeException(nameof(Unit))
    };
}
public sealed record DxfExportOmission(Guid Id, string Name, ShapeType Type, string Reason);
public sealed record DxfExportReport(int ExportedObjects, int EntityCount,
    IReadOnlyList<DxfExportOmission> SkippedObjects, IReadOnlyList<string> Warnings,
    DxfExportUnit Unit, string Version, string? OutputPath)
{
    public bool RequiresConfirmation => SkippedObjects.Count != 0 || Warnings.Count != 0;
}
