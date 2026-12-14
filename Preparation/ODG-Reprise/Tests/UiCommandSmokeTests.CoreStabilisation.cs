// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class UiCommandSmokeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task MirrorInDocumentCoordinates(bool vertical, bool changeView) => Run(f =>
    {
        var doc = (Document)f.Model.Document;
        var image = new ImageShape(ImagePixels.FromRgba(2, 1, [255,0,0,255,0,128,255,255]),new(40,50));
        image.Resize(24,12);
        var text = new TextShape(new(85,60),"Repère");
        var triangle = ShapeCatalog.CreateDefault(ShapeType.Triangle,new(60,85));
        var piece = new GroupShape([image,text,triangle]);
        var parent = new GroupShape([piece]);
        parent.DocumentTransform = DocumentAffine.Translation(48,24) * DocumentAffine.Rotation(17);
        piece.DocumentTransform = DocumentAffine.ShearX(.23);
        doc.ActiveLayer.AddShape(parent);
        doc.NotifyModified();
        f.Selection.Select(piece);
        f.Flush();
        if (changeView)
        {
            f.Viewport.ViewportState.ZoomAt(new(240,130),1.8);
            f.Viewport.ViewportState.PanBy(new(-64,47)); f.Flush();
        }
        var bounds = piece.GetWorldBounds();
        var axis = vertical ? ReflectionAxis.Vertical(bounds.CenterX) : ReflectionAxis.Horizontal(bounds.CenterY);
        static Core.Point[] Points(IGroupShape g) => g.Children.SelectMany(s => s.Points.Select(p => AffineGeometry.ToWorld(s,p))).ToArray();
        Core.Point[] Rendered(IGroupShape group) => group.Children.Select(s =>
        {
            var canvas = f.Viewport.DrawingCanvas;
            var visual = Assert.Single(canvas.Children,c => ReferenceEquals(c.Tag,s));
            Assert.True(visual.IsVisible && visual.Opacity > 0 && visual.Bounds.Width > 0 && visual.Bounds.Height > 0);
            var point = visual.TranslatePoint(new Avalonia.Point(visual.Bounds.Width*.31,visual.Bounds.Height*.42),canvas)!.Value;
            return new Core.Point(point.X,point.Y);
        }).ToArray();
        var original = Points(piece);
        var reflected = original.Select(axis.Reflect).ToArray();
        var ink = Rendered(piece).Select(axis.Reflect).ToArray();
        void Check(Core.Point[] expected, IGroupShape group)
        {
            var actual = Points(group);
            Assert.Equal(expected.Length,actual.Length);
            for (var i=0;i<actual.Length;i++)
                Assert.True(actual[i].DistanceTo(expected[i]) <= 1e-7,
                    $"Point {i} ({string.Join(", ",group.Children.Select(s => $"{s.Type}:{s.Points.Count}"))}) attendu {expected[i]}, obtenu {actual[i]}.");
        }
        f.Command(vertical ? "object.mirror.vertical" : "object.mirror.horizontal");
        Check(reflected,piece);
        Assert.All(Rendered(piece).Zip(ink),p => Assert.InRange(p.First.DistanceTo(p.Second),0,1e-5));
        f.Command("edit.undo"); Check(original,piece);
        f.Command("edit.redo"); Check(reflected,piece);
        using var buffer = new MemoryStream();
        OdlArchive.Write(buffer,OdlGraphMapper.Capture(doc));
        doc.AdoptOdl(OdlArchive.Read(buffer).Document,null);
        f.Flush(); // The canvas measures glyphs using the installed font after loading.
        Check(reflected,(IGroupShape)((IGroupShape)doc.ActiveLayer.Shapes.Single()).Children.Single());
    });

    [Fact]
    public void AssistedSymmetryUsesDocumentAxisInsideTransformedGroup()
    {
        var doc = new Document();
        ITypedPathShape half = new PathShape([new(0,0),new(12,10),new(0,20)]);
        half.DocumentTransform = DocumentAffine.Translation(20,0);
        var parent = new GroupShape([half]);
        parent.DocumentTransform = DocumentAffine.Translation(80,40);
        doc.ActiveLayer.AddShape(parent);
        var axis = ReflectionAxis.Vertical(100);
        var session = new SymmetryPreviewSession(doc,half);
        Assert.Equal(new Core.Point(100,40),session.Half!.Nodes[0].Position);
        session.Calculate(axis);
        var result = session.Apply(axis);
        var points = result.Points.Select(p => AffineGeometry.ToWorld(result,p)).ToArray();
        Assert.Contains(new Core.Point(88,50),points);
        Assert.Contains(new Core.Point(112,50),points);
        doc.History.Undo(); Assert.Same(half,parent.Children.Single());
        doc.History.Redo(); Assert.Same(result,parent.Children.Single());
        using var buffer = new MemoryStream();
        OdlArchive.Write(buffer,OdlGraphMapper.Capture(doc));
        var restored = ((IGroupShape)OdlArchive.Read(buffer).Document.ActiveLayer.Shapes.Single()).Children.Single();
        Assert.Equal(points,restored.Points.Select(p => AffineGeometry.ToWorld(restored,p)));
    }
}
