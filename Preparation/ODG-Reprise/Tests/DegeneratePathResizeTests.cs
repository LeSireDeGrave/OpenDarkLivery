// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class DegeneratePathResizeTests
{
    public static IEnumerable<object[]> Reproductions =>
        from fixture in new[] { "horizontal-line", "vertical-line", "diagonal-line", "zero-width", "zero-height", "almost-flat", "almost-vertical" }
        from locked in new[] { false, true }
        from handle in Enum.GetValues<TransformationHandleKind>().Where(h => h is >= TransformationHandleKind.NorthWest and <= TransformationHandleKind.West)
        select new object[] { fixture, locked, handle };

    internal static ITypedPathShape Create(string fixture) => fixture switch
    {
        "horizontal-line" => ShapeToPathConverter.Convert(new OpenDarkLivery.Candidate.Core.LineShape(new Point(10, 20), new Point(110, 20))),
        "vertical-line" => ShapeToPathConverter.Convert(new OpenDarkLivery.Candidate.Core.LineShape(new Point(10, 20), new Point(10, 120))),
        "diagonal-line" => ShapeToPathConverter.Convert(new OpenDarkLivery.Candidate.Core.LineShape(new Point(10, 20), new Point(110, 120))),
        "zero-width" => new PathShape(new[] { new Point(0, 0), new Point(0, 30), new Point(0, 100) }),
        "zero-height" => new PathShape(new[] { new Point(0, 0), new Point(30, 0), new Point(100, 0) }),
        "almost-flat" => new PathShape(new[] { new Point(0, 0), new Point(100, 1e-12) }),
        "almost-vertical" => new PathShape(new[] { new Point(0, 0), new Point(1e-12, 100) }),
        _ => throw new ArgumentException(nameof(fixture))
    };

    internal static Point Handle(IShape shape, TransformationHandleKind kind)
    {
        var viewport = new ViewportState();
        var screen = TransformationOverlayLayoutCalculator.Calculate(shape, viewport).Handles.Single(h => h.Kind == kind).Center;
        var world = viewport.ScreenToWorld(screen); return new(world.X, world.Y);
    }

    [Theory]
    [MemberData(nameof(Reproductions))]
    public void OneDimensionalPathCanResizeAcrossAnchorAndBack(string fixture, bool locked, TransformationHandleKind handle)
    {
        var path = Create(fixture);
        var start = Handle(path, handle);
        var before = ShapeStateCapture.Capture(path);
        var ids = path.Nodes.Select(n => n.Id).ToArray();
        var document = new Document(); document.ActiveLayer.AddShape(path);
        var drag = ShapeResizeInteraction.Begin(path, handle, start, locked);
        foreach (var pointer in new[] { start, new Point(start.X + 20, start.Y + 20),
                     new Point(-100, -100), new Point(0, 0), new Point(100, 100), start })
        {
            drag.Apply(pointer);
            Assert.All(path.Nodes, n => { Assert.True(double.IsFinite(n.Position.X)); Assert.True(double.IsFinite(n.Position.Y)); });
            Assert.True(double.IsFinite(path.Width) && path.Width >= 0);
            Assert.True(double.IsFinite(path.Height) && path.Height >= 0);
            Assert.Equal(ids, path.Nodes.Select(n => n.Id));
            var after = ShapeStateCapture.Capture(path);
            document.History.Record(ShapeStateCapture.Command("Resize", new[] { before }, new[] { after }, document.NotifyModified));
            document.History.Undo(); Assert.True(before.StateEquals(ShapeStateCapture.Capture(path)));
            document.History.Redo(); Assert.True(after.StateEquals(ShapeStateCapture.Capture(path)));
        }
        Assert.True(before.StateEquals(ShapeStateCapture.Capture(path)));
    }

    [Theory]
    [InlineData("horizontal-line")] [InlineData("vertical-line")] [InlineData("diagonal-line")]
    public void ConvertedLineStillResizesAfterRotation(string fixture)
    {
        var path = Create(fixture); path.Rotate(37);
        var start = Handle(path, TransformationHandleKind.SouthEast);
        var drag = ShapeResizeInteraction.Begin(path, TransformationHandleKind.SouthEast, start);
        drag.Apply(new Point(start.X + 12, start.Y - 25));
        Assert.True(double.IsFinite(path.Width + path.Height));
    }

    [Fact]
    public void HorizontalCrossingMirrorsAroundFixedAnchorAndCanCancelExactly()
    {
        var path = Create("horizontal-line"); var before = ShapeStateCapture.Capture(path);
        var start = Handle(path, TransformationHandleKind.East);
        var drag = ShapeResizeInteraction.Begin(path, TransformationHandleKind.East, start, false);
        drag.Apply(new Point(-90, 20));
        Assert.Equal(new Point(10, 20), path.Nodes[0].Position);
        Assert.Equal(new Point(-90, 20), path.Nodes[1].Position);
        Assert.Equal(0, path.Height); Assert.True(drag.HasChanged);
        drag.Apply(new Point(10, 20)); // Exactly on the anchor: retain a usable length.
        Assert.InRange(path.Width, .099999999, .100000001);
        drag.Apply(new Point(210, 20)); Assert.Equal(200, path.Width, 9);
        drag.Cancel(); Assert.True(before.StateEquals(ShapeStateCapture.Capture(path)));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void ExactAnchorAndDistantPointerKeepOneDimensionalGeometryValid(bool vertical, bool locked)
    {
        var path = Create(vertical ? "vertical-line" : "horizontal-line");
        var anchor = path.Nodes[0].Position;
        var start = Handle(path, TransformationHandleKind.SouthEast);
        var drag = ShapeResizeInteraction.Begin(path, TransformationHandleKind.SouthEast, start, locked);
        drag.Apply(anchor);
        Assert.Equal(.1, vertical ? path.Height : path.Width, 8);
        Assert.Equal(0, vertical ? path.Width : path.Height);
        drag.Apply(vertical ? new Point(10, -80) : new Point(-90, 20));
        Assert.Equal(anchor, path.Nodes[0].Position);
        Assert.Equal(100, vertical ? path.Height : path.Width, 8);
        drag.Apply(new Point(1e6, 1e6));
        Assert.All(path.Nodes, n =>
        {
            Assert.InRange(n.Position.X, -GeometryConstants.MaxCoordinate, GeometryConstants.MaxCoordinate);
            Assert.InRange(n.Position.Y, -GeometryConstants.MaxCoordinate, GeometryConstants.MaxCoordinate);
        });
        Assert.Equal(0, vertical ? path.Width : path.Height);
    }

    [Theory]
    [InlineData("zero-width", 0, 200)] [InlineData("zero-height", 200, 0)]
    [InlineData("almost-flat", 200, 2e-12)] [InlineData("almost-vertical", 2e-12, 200)]
    public void DirectPathResizePreservesZeroAxesAndScalesSmallAxesConsistently(string fixture, double width, double height)
    {
        var path = Create(fixture); path.Resize(width, height);
        Assert.Equal(width, path.Width, 10); Assert.Equal(height, path.Height, 10);
        Assert.Equal(path.Nodes.Select(n => n.Position), path.Points);
    }

    [Fact]
    public void CubicControlsFollowAnchoredAffineResizeAndRepeatedSamplesDoNotDrift()
    {
        var path = Create("horizontal-line");
        path.SetSegmentCubicBezier(path.Segments[0].Id, new Point(30, 50), new Point(80, -10));
        path.Rotate(37);
        var initial = ShapeStateCapture.Capture(path);
        var start = Handle(path, TransformationHandleKind.East);
        var drag = ShapeResizeInteraction.Begin(path, TransformationHandleKind.East, start, false);
        var target = new Point(start.X + 20, start.Y + 15);
        drag.Apply(target); var first = ShapeStateCapture.Capture(path);
        for (var i = 0; i < 20; i++) drag.Apply(target);
        Assert.True(first.StateEquals(ShapeStateCapture.Capture(path)));
        Assert.All(path.Segments.OfType<PathCubicBezierSegment>(), s =>
        {
            Assert.True(double.IsFinite(s.Control1.X + s.Control1.Y));
            Assert.True(double.IsFinite(s.Control2.X + s.Control2.Y));
        });
        drag.Cancel(); Assert.True(initial.StateEquals(ShapeStateCapture.Capture(path)));
    }

    [Theory]
    [InlineData("line")] [InlineData("horizontal-line")] [InlineData("vertical-line")] [InlineData("diagonal-line")]
    [InlineData("rectangle")] [InlineData("rectangle-path")] [InlineData("circle")] [InlineData("circle-path")]
    [InlineData("triangle")] [InlineData("triangle-path")] [InlineData("path")]
    public void BasicSelectionMoveResizeRotateHistoryDuplicateDeleteRemainUsable(string fixture)
    {
        var geometry = new GeometryService();
        IShape shape = fixture switch
        {
            "line" => new OpenDarkLivery.Candidate.Core.LineShape(new Point(10, 20), new Point(110, 20)),
            "rectangle" or "rectangle-path" => geometry.CreateShape(ShapeType.Rectangle, new Point(80, 80), 60, 40),
            "circle" or "circle-path" => geometry.CreateShape(ShapeType.Circle, new Point(80, 80), 60, 60),
            "triangle" or "triangle-path" => geometry.CreateShape(ShapeType.Triangle, new Point(80, 80), 60, 60),
            "path" => new PathShape(new[] { new Point(0, 0), new Point(20, 10), new Point(50, 40) }),
            _ => Create(fixture)
        };
        if (fixture.EndsWith("-path", StringComparison.Ordinal)) shape = ShapeToPathConverter.Convert(shape);
        var doc = new Document(); doc.ActiveLayer.AddShape(shape);
        var selection = new SelectionService(); selection.Select(shape);
        Assert.True(selection.IsSelected(shape));
        Assert.True(ShapeHitTester.HitTest(shape, shape.Points[0], 1));
        void Change(string name, Action action)
        {
            var before = ShapeStateCapture.Capture(shape); action(); var after = ShapeStateCapture.Capture(shape);
            doc.History.Record(ShapeStateCapture.Command(name, new[] { before }, new[] { after }, doc.NotifyModified));
            doc.History.Undo(); Assert.True(before.StateEquals(ShapeStateCapture.Capture(shape)));
            doc.History.Redo(); Assert.True(after.StateEquals(ShapeStateCapture.Capture(shape)));
        }
        Change("Déplacer", () => shape.Translate(15, -8));
        Change("Redimensionner", () =>
        {
            if (shape is ILineShape line)
                TransformationDragInteraction.Begin(shape, TransformationHandleKind.LineEnd, shape.Points[1])
                    .Apply(new Point(shape.Points[1].X + 25, shape.Points[1].Y + 12));
            else
            {
                var start = Handle(shape, TransformationHandleKind.SouthEast);
                ShapeResizeInteraction.Begin(shape, TransformationHandleKind.SouthEast, start)
                    .Apply(new Point(start.X + 25, start.Y + 12));
            }
        });
        Change("Pivoter", () => shape.Rotate(31));
        if (shape is ITypedPathShape path)
            Change("Éditer un nœud", () => path.MoveNodes(new[] { path.Nodes[0].Id }, 2, -3));
        Assert.All(shape.Points, p => Assert.True(double.IsFinite(p.X + p.Y)));
        var vm = new MainWindowViewModel(doc);
        var duplicate = Assert.Single(vm.DuplicateShapes(new[] { shape }));
        Assert.NotEqual(shape.Id, duplicate.Id);
        var copied = ShapeStateCapture.Capture(duplicate);
        doc.History.Undo(); Assert.DoesNotContain(duplicate, doc.ActiveLayer.Shapes);
        doc.History.Redo(); Assert.Contains(duplicate, doc.ActiveLayer.Shapes);
        Assert.True(copied.StateEquals(ShapeStateCapture.Capture(duplicate)));
        vm.DeleteShapes(new[] { shape, duplicate }); Assert.Empty(doc.ActiveLayer.Shapes);
        doc.History.Undo(); Assert.Contains(shape, doc.ActiveLayer.Shapes); Assert.Contains(duplicate, doc.ActiveLayer.Shapes);
        doc.History.Redo(); Assert.Empty(doc.ActiveLayer.Shapes);
    }
}
