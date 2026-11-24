// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Derived geometry only. Value snapshots also detect direct node edits and history restores.</summary>
internal static class PathGeometryCache
{
    private static readonly ConditionalWeakTable<PathShape, Entry> Entries = new();

    /// <summary>Retained read-scope API; revisions now make every cache lookup constant-time.</summary>
    internal readonly struct ReadScope : IDisposable
    {
        public void Dispose() { }
    }

    internal static Entry For(PathShape path)
    {
        var entry = Entries.GetOrCreateValue(path);
        // A selection changes no geometry. Direct node edits and all structural
        // mutators advance the revision, so even reads in a scope see edits.
        if (entry.Revision != path.GeometryRevision) entry.Validate(path);
        return entry;
    }

    internal sealed class Entry
    {
        internal long Revision = -1;
        internal long GeometryVersion;
        internal ShapeBounds? NativeStrokeBounds;
        internal NativeStrokeKey NativeStroke;
        internal readonly record struct NativeStrokeKey(bool Enabled, double Width, StrokeCap Cap, StrokeJoin Join, double Miter);
        internal ShapeBounds? WorldBounds;
        internal DocumentAffine WorldMatrix;
        internal double WorldStroke;
        internal StrokeJoin WorldJoin;
        internal StrokeCap WorldCap;
        internal double WorldMiter;
        private Node[] _nodes = Array.Empty<Node>();
        private IPathSegment[] _segments = Array.Empty<IPathSegment>();
        private bool _closed;
        internal ShapeBounds? Bounds;
        internal RoundedPolygonGeometry? Rounded;
        internal Dictionary<DocumentAffine, ShapeBounds>? AffineBounds;
        internal double? Length;
        internal DocumentAffine LengthMatrix;
        internal ShapeBounds NodeBounds;
        internal IReadOnlyList<Point>? Points;
        internal double Error;

        internal void Validate(PathShape path)
        {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("PathGeometryCache.Validate");
            Revision = path.GeometryRevision;
            if (Matches(path,out var sameNodes)) return;
            GeometryVersion++;
            WorldBounds = null;
            NativeStrokeBounds = null;
            if(_nodes.Length!=path.Nodes.Count)_nodes=new Node[path.Nodes.Count];
            if(!sameNodes)for (var i = 0; i < _nodes.Length; i++)
            {
                _nodes[i] = Node.From(path.Nodes[i]);
                var point = _nodes[i].Position;
                NodeBounds = i == 0 ? new(point.X,point.Y,point.X,point.Y) :
                    new(Math.Min(NodeBounds.MinX,point.X),Math.Min(NodeBounds.MinY,point.Y),
                        Math.Max(NodeBounds.MaxX,point.X),Math.Max(NodeBounds.MaxY,point.Y));
            }
            if(_segments.Length!=path.Segments.Count)_segments=new IPathSegment[path.Segments.Count];
            for (var i = 0; i < _segments.Length; i++) _segments[i] = path.Segments[i];
            _closed = path.IsClosed;
            Bounds = null;
            if(!sameNodes)Rounded = null;
            AffineBounds?.Clear();
            Length = null;
            Points = null;
        }

        private bool Matches(PathShape path,out bool sameNodes)
        {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("PathGeometryCache.Matches");
            sameNodes=_closed==path.IsClosed&&_nodes.Length==path.Nodes.Count;
            if(!sameNodes)return false;
            for (var i = 0; i < _nodes.Length; i++)
            {
                var a=_nodes[i];var b=path.Nodes[i];
                if(a.Id!=b.Id||!a.Position.X.Equals(b.Position.X)||!a.Position.Y.Equals(b.Position.Y)||
                    !a.Radius.Equals(b.CornerRadius)||a.Profile!=b.CornerProfile||a.Type!=b.NodeType)
                {sameNodes=false;return false;}
            }
            if(_segments.Length!=path.Segments.Count)return false;
            for (var i = 0; i < _segments.Length; i++)
                if (!Equals(_segments[i], path.Segments[i])) return false;
            return true;
        }

        private readonly record struct Node(Guid Id, Point Position, double Radius, CornerProfile Profile, BezierNodeType Type)
        {
            internal static Node From(PathNode node) => new(node.Id, node.Position, node.CornerRadius, node.CornerProfile, node.NodeType);
        }
    }
}
