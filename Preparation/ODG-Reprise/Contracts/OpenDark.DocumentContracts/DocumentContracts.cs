// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Immutable;

namespace OpenDark.DocumentContracts;

/// <summary>Experimental schema. Not a plugin loader or a released Plugin API V1.</summary>
public static class ContractSchema { public const int Version = 1; }
public enum SnapshotScope { Selection, Document }
public enum VectorShapeKind { Unsupported, Path, CompoundPath, Group }
public enum SegmentKind { Line, CubicBezier }
public enum FillRule { Legacy, NonZero, EvenOdd }
public enum NodeKind { Angle, Smooth, Symmetric }
public enum CornerKind { Sharp, Rounded, InvertedRounded }
public enum LineCap { Butt, Round, Square }
public enum LineJoin { Miter, Round, Bevel }
public enum TransactionStatus { Applied, AppliedWithWarnings, Invalid, StaleRevision, Cancelled, Busy, WrongThread, Failed, Disposed }

public readonly record struct Point2(double X, double Y);
public readonly record struct Bounds2(double MinX, double MinY, double MaxX, double MaxY);
/// <summary>(x,y) -> (A*x+C*y+E, B*x+D*y+F). Left*right applies right first.</summary>
public readonly record struct Affine2(double A, double B, double C, double D, double E, double F)
{ public static Affine2 Identity => new(1, 0, 0, 1, 0, 0); }
public readonly record struct ColorRgba(byte R, byte G, byte B, byte A = 255);
/// <summary>Opaque, session-bound revision. Never manufacture a token or compare fingerprints across sessions.</summary>
public readonly record struct DocumentRevision(Guid SessionId, long Sequence, string Fingerprint);

public sealed record StyleSnapshot(bool FillEnabled, ColorRgba Fill, double Opacity,
    bool StrokeEnabled, ColorRgba Stroke, double StrokeWidthMm, LineCap Cap, LineJoin Join,
    double MiterLimit, ImmutableArray<double> Dashes, double DashOffset, bool HasUnsupportedEffects = false)
{
    public static StyleSnapshot Solid(ColorRgba fill) => new(true, fill, 1, false,
        new(0, 0, 0), .5, LineCap.Round, LineJoin.Miter, 10, ImmutableArray<double>.Empty, 0);
    /// <summary>Groups support opacity only. Other style fields are canonical neutral values.</summary>
    public static StyleSnapshot Group(double opacity = 1) => new(false, new(0, 0, 0, 0), opacity, false,
        new(0, 0, 0, 0), .5, LineCap.Butt, LineJoin.Miter, 10, ImmutableArray<double>.Empty, 0);
}
public sealed record PathNodeSnapshot(Guid Id, Point2 Position, double CornerRadiusMm = 0,
    CornerKind Corner = CornerKind.Sharp, NodeKind Kind = NodeKind.Angle);
public sealed record PathSegmentSnapshot(Guid Id, SegmentKind Kind, Guid StartNodeId, Guid EndNodeId,
    Point2 Control1 = default, Point2 Control2 = default);
/// <summary>Index is an ordered position, not a persistent object ID. Native private contour IDs are not persisted.</summary>
public sealed record ContourSnapshot(int Index, bool IsClosed, ImmutableArray<PathNodeSnapshot> Nodes,
    ImmutableArray<PathSegmentSnapshot> Segments);
/// <summary>Native contour coordinates, without applying the owner's affine a second time.</summary>
public sealed record GeometrySnapshot(FillRule FillRule, ImmutableArray<ContourSnapshot> Contours);
public sealed record ShapeSnapshot(Guid Id, string Name, string NativeType, VectorShapeKind Kind,
    Guid LayerId, Guid? ParentId, bool IsVisible, bool IsLocked, bool IsFlattened,
    Affine2 LocalToDocument, StyleSnapshot Style, GeometrySnapshot? Geometry,
    ImmutableArray<ShapeSnapshot> Children);
public sealed record LayerSnapshot(Guid Id, string Name, bool IsVisible, bool IsLocked, ImmutableArray<Guid> RootIds);
public sealed record SelectionSnapshot(ImmutableArray<Guid> ShapeIds);
public sealed record DocumentSnapshot(int SchemaVersion, DocumentRevision Revision, Bounds2 Page,
    Guid ActiveLayerId, SnapshotScope Scope, ImmutableArray<LayerSnapshot> Layers,
    ImmutableArray<ShapeSnapshot> Roots, SelectionSnapshot Selection);

/// <summary>Detached input. Transform is local-to-parent; root parent is the destination layer (document coordinates).
/// Groups have children and no geometry. Simple Paths use Legacy; explicit fill rules use CompoundPath, even with one contour.</summary>
public sealed record VectorShapeDefinition(Guid Id, string Name, VectorShapeKind Kind,
    Affine2 LocalToParent, StyleSnapshot Style, GeometrySnapshot? Geometry,
    ImmutableArray<VectorShapeDefinition> Children);
/// <summary>Only supported write operation in schema 1: one complete group in an existing layer.</summary>
public sealed record InsertVectorGroup(DocumentRevision ExpectedRevision, Guid LayerId, int Index,
    VectorShapeDefinition Group, string HistoryName, bool SelectInsertedGroup = true);
public sealed record TransactionResult(TransactionStatus Status, string Message, Guid? InsertedGroupId,
    ImmutableArray<string> Warnings)
{
    public bool Applied => Status is TransactionStatus.Applied or TransactionStatus.AppliedWithWarnings;
}

/// <summary>Owner-thread host service. Capture can throw a bounded business/argument exception;
/// Insert reports validation/cancellation/failure without exposing internal document types.</summary>
public interface IDocumentContractSession : IDisposable
{
    DocumentSnapshot Capture(SnapshotScope scope, CancellationToken cancellationToken = default);
    TransactionResult Insert(InsertVectorGroup operation, CancellationToken cancellationToken = default);
}
