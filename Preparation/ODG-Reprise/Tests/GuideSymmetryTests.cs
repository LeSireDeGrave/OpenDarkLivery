// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class GuideSymmetryTests
{
    [Theory]
    [InlineData(GuideOrientation.Horizontal, SymmetryContentOrientation.Preserve, false)]
    [InlineData(GuideOrientation.Horizontal, SymmetryContentOrientation.Mirror, true)]
    [InlineData(GuideOrientation.Horizontal, SymmetryContentOrientation.Rotate180, false)]
    [InlineData(GuideOrientation.Vertical, SymmetryContentOrientation.Preserve, true)]
    [InlineData(GuideOrientation.Vertical, SymmetryContentOrientation.Mirror, false)]
    [InlineData(GuideOrientation.Vertical, SymmetryContentOrientation.Rotate180, true)]
    public void GuideDuplicationPreservesSourceAndRoundTrips(GuideOrientation axis, SymmetryContentOrientation orientation, bool live)
    {
        var document = new Document();
        var guide = new WorkspaceGuide(axis, 126) { Name = "Axe décentré", Symmetry = new(), IsLocked = true };
        var otherGuide = new WorkspaceGuide(axis == GuideOrientation.Horizontal ? GuideOrientation.Vertical : GuideOrientation.Horizontal, 44)
            { Name = "Alignement" };
        document.Guides.Add(guide);
        document.Guides.Add(otherGuide);
        var image = new ImageShape(ImagePixels.FromRgba(2, 1, [255, 0, 0, 255, 0, 128, 255, 255]), new(26, 21));
        image.Resize(22, 7);
        var text = new TextShape(new(42, 34), "PX 07");
        var triangle = ShapeCatalog.CreateDefault(ShapeType.Triangle, new(36, 45));
        var source = new GroupShape([image, text, triangle]);
        var parent = new GroupShape([source]);
        parent.DocumentTransform = DocumentAffine.Translation(19, 23) * DocumentAffine.Rotation(12);
        source.DocumentTransform = DocumentAffine.ShearX(.24);
        document.ActiveLayer.AddShape(parent);

        Point[] Points(IShape shape) => GroupHierarchy.Leaves(shape is LinkedCloneShape clone ? clone.Materialize() : shape)
            .SelectMany(leaf => leaf.Points.Select(point => AffineGeometry.ToWorld(leaf, point))).ToArray();
        void Check(Point[] expected, Point[] actual)
        {
            Assert.Equal(expected.Length, actual.Length);
            foreach (var (a, b) in expected.Zip(actual)) Assert.InRange(a.DistanceTo(b), 0, 1e-8);
        }
        var original = Points(source);
        var bounds = source.GetWorldBounds();
        var center = new Point(bounds.CenterX, bounds.CenterY);
        var reflection = axis == GuideOrientation.Horizontal ? ReflectionAxis.Horizontal(126) : ReflectionAxis.Vertical(126);
        var target = reflection.Reflect(center);
        var expected = original.Select(p => orientation switch
        {
            SymmetryContentOrientation.Mirror => reflection.Reflect(p),
            SymmetryContentOrientation.Rotate180 => new Point(target.X + center.X - p.X, target.Y + center.Y - p.Y),
            _ => new Point(p.X + target.X - center.X, p.Y + target.Y - center.Y)
        }).ToArray();
        var operation = new GuideDuplication(document, guide, new(SymmetrySourceSide.Negative, orientation, live), [source]);
        Check(expected, Points(Assert.Single(operation.Preview)));
        Assert.Single(parent.Children);
        Assert.Equal(0, document.History.UndoCount);
        operation.Apply(_ => { });
        var copy = parent.Children[1];
        Check(original, Points(source));
        Check(expected, Points(copy));
        document.History.Undo();
        Assert.Same(source, Assert.Single(parent.Children));
        document.History.Redo();
        Check(expected, Points(parent.Children[1]));

        using var buffer = new MemoryStream();
        OdlArchive.Write(buffer, OdlGraphMapper.Capture(document));
        var restored = OdlArchive.Read(buffer).Document;
        Assert.Equal("Axe décentré", restored.Guides[0].Name);
        Assert.Equal(live, restored.Guides[0].Symmetry!.IsLive);
        Assert.Equal("Alignement", restored.Guides[1].Name);
        Assert.Null(restored.Guides[1].Symmetry);
        var restoredParent = (IGroupShape)Assert.Single(restored.ActiveLayer.Shapes);
        Check(expected, Points(restoredParent.Children[1]));
        if (live)
        {
            var linked = Assert.IsType<LinkedCloneShape>(restoredParent.Children[1]);
            AffineGeometry.ApplyWorld([restoredParent.Children[0]], DocumentAffine.Translation(13, 9));
            var moved = Points(linked);
            Assert.True(moved[0].DistanceTo(expected[0]) > 1);
            var independent = LinkedCloneService.BreakLink(restored, linked);
            Check(moved, Points(independent));
            AffineGeometry.ApplyWorld([independent], DocumentAffine.Translation(2, -3));
            Assert.InRange(moved[0].DistanceTo(Points(independent)[0]), 3.60, 3.61);
        }
    }

    [Theory]
    [InlineData("Brush")]
    [InlineData("Spray")]
    [InlineData("Eraser")]
    [InlineData("Smudge")]
    [InlineData("Bucket")]
    [InlineData("Gradient")]
    public void PaintUsesOneMaskedReflection(string toolName)
    {
        var tool = Enum.Parse<RasterTool>(toolName);
        const int size = 40;
        var tile = new PaintTile(0, 0);
        var layers = new System.Collections.Generic.Dictionary<PaintTile, ImageShape>();
        var mask = Enumerable.Repeat((byte)255, size * size).ToArray();
        for (var y = 0; y < size; y++) mask[y * size + 27] = 0;
        if (tool is RasterTool.Eraser or RasterTool.Smudge)
        {
            var pixels = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var offset = (y * size + x) * 4;
                pixels[offset] = y < 15 ? (byte)255 : (byte)0;
                pixels[offset + 3] = 255;
            }
            layers.Add(tile, new ImageShape(ImagePixels.FromRgba(size, size, pixels), new(0, 0)));
        }
        var brush = new RasterBrush(12, .8, 1, 1, .2, .8, 36, false);
        var axis = new RasterSymmetry(GuideOrientation.Vertical, 20, SymmetrySourceSide.Negative);
        var stroke = new RasterPaintStroke(size, size, layers, mask, tool, brush, VectorColor.Parse("#0A9ED8"), symmetry: axis);
        var before = stroke.Sample(11, 12);
        if (tool == RasterTool.Bucket) stroke.Bucket(11, 12, 0);
        else if (tool == RasterTool.Gradient) stroke.Gradient(new(11, 12), new(11, 30), VectorColor.Parse("#FF5050"));
        else { stroke.Move(new(11.5f, 10.5f), 1); stroke.FinishPath(new(11.5f, 26.5f), 1); }
        Assert.Contains(tile, stroke.Changed);
        Assert.Contains(Enumerable.Range(0, size), y => stroke.Sample(11, y) != before);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size / 2; x++)
            if (x != 12) Assert.Equal(stroke.Sample(x, y), stroke.Sample(size - x - 1, y));
        Assert.Equal(layers.Count == 0 ? (byte)0 : (byte)255, stroke.Sample(27, 18).A);
    }
}
