// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class AngleGuideBasicTests
{
    // Completes the existing DegeneratePathResizeTests BASIC matrix with these
    // three objects. The full suite still executes all native/converted shapes.
    [Theory]
    [InlineData("compound")] [InlineData("text")] [InlineData("text-path")]
    public async Task BasicCreationSelectionMoveResizeRotateHistoryDuplicateDelete(string kind)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await new UiSmokeSession().Session.Dispatch(() => VerifyBasicShape(kind), timeout.Token);
    }

    private static void VerifyBasicShape(string kind)
    {
        var document = new Document(); var vm = new MainWindowViewModel(document);
        var selection = new SelectionService();
        IShape shape;
        if (kind == "compound")
            shape = new CompoundPathShape(new ITypedPathShape[] {
                new PathShape(new[] { new Point(10, 10), new Point(50, 10), new Point(50, 50), new Point(10, 50) }, true),
                new PathShape(new[] { new Point(70, 10), new Point(90, 10), new Point(90, 40), new Point(70, 40) }, true) });
        else shape = new TextShape(new Point(100, 100), "Angle", fontSize: 20);
        vm.AddShape(shape);
        if (kind == "text-path")
        {
            var support = ShapeCatalog.CreateDefault(ShapeType.Circle, new Point(100, 100));
            vm.AddShape(support); TextPathService.Place(document, new[] { shape, support });
        }
        if (shape is ITextShape text) SelectionOverlayHitTests.Measure(text);
        selection.Select(shape); Assert.True(selection.IsSelected(shape));
        var hit = shape is ITextShape inkText ? ((TextShape)inkText).PathVisualState is { } visual
            ? visual.Anchor : SelectionOverlayHitTests.InkPoint(inkText) : shape.Points[0];
        if (kind != "text-path") Assert.True(ShapeHitTester.HitTest(shape, hit, 1));
        var initialCount = vm.GetAllShapes().Count();
        void Change(string name, Action action)
        {
            var before = ShapeStateCapture.Capture(shape); action(); var after = ShapeStateCapture.Capture(shape);
            document.History.Record(ShapeStateCapture.Command(name, new[] { before }, new[] { after }, document.NotifyModified));
            document.History.Undo(); Assert.True(before.StateEquals(ShapeStateCapture.Capture(shape)));
            document.History.Redo(); Assert.True(after.StateEquals(ShapeStateCapture.Capture(shape)));
        }
        Change("Move", () => shape.Translate(10, 5));
        Change("Resize", () =>
        {
            var start = DegeneratePathResizeTests.Handle(shape, TransformationHandleKind.SouthEast);
            ShapeResizeInteraction.Begin(shape, TransformationHandleKind.SouthEast, start).Apply(new Point(start.X + 10, start.Y + 5));
        });
        Change("Rotate", () =>
        {
            var pivot = new Point(shape.RotationPivotX, shape.RotationPivotY);
            ShapeRotationInteraction.Begin(shape, new Point(pivot.X + 100, pivot.Y))
                .Apply(new Point(pivot.X + 71, pivot.Y + 70), false, new LineAngularConstraintPreferences());
        });
        var duplicate = Assert.Single(vm.DuplicateShapes(new[] { shape }));
        document.History.Undo(); Assert.Equal(initialCount, vm.GetAllShapes().Count());
        document.History.Redo(); Assert.Equal(initialCount + 1, vm.GetAllShapes().Count());
        vm.DeleteShapes(new[] { shape, duplicate }); Assert.Equal(initialCount - 1, vm.GetAllShapes().Count());
        document.History.Undo(); Assert.Contains(shape, vm.GetAllShapes()); Assert.Contains(duplicate, vm.GetAllShapes());
        document.History.Redo(); Assert.DoesNotContain(shape, vm.GetAllShapes());
    }

    [Theory]
    [InlineData("node")] [InlineData("c1")] [InlineData("c2")]
    public void SnappedPathGestureHasOneExactUndoRedo(string kind)
    {
        var path = new PathShape(new[] { new Point(0, 0), new Point(100, 0) });
        path.SetSegmentCubicBezier(path.Segments[0].Id, new Point(30, 10), new Point(70, 10));
        var document = new Document(); document.ActiveLayer.AddShape(path);
        var before = ShapeStateCapture.Capture(path);
        var node = new PathNodeEditingInteraction(path, new LineAngularConstraintPreferences());
        var control = new PathSegmentEditingInteraction(path, new LineAngularConstraintPreferences());
        if (kind == "node") { node.Select(path.Nodes[1].Id, false); node.BeginDrag(path.Nodes[1].Position); }
        else { control.Select(path.Segments[0].Id); control.BeginControlDrag(kind == "c1" ? BezierControlKind.Control1 : BezierControlKind.Control2, kind == "c1" ? new Point(30, 10) : new Point(70, 10)); }
        for (var i = 0; i < 100; i++)
        {
            if (kind == "node") node.ApplyDrag(new Point(70, 71), false, null, null, .01);
            else control.ApplyControlDrag(kind == "c1" ? new Point(30, 31) : new Point(70, -31), false);
        }
        Assert.False(document.History.CanUndo);
        node.EndDrag(); control.EndControlDrag();
        var after = ShapeStateCapture.Capture(path);
        document.History.Record(ShapeStateCapture.Command("Drag", new[] { before }, new[] { after }));
        document.History.Undo(); Assert.False(document.History.CanUndo);
        Assert.True(before.StateEquals(ShapeStateCapture.Capture(path)));
        document.History.Redo(); Assert.True(after.StateEquals(ShapeStateCapture.Capture(path)));
    }
}
