// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshRasterWireTests
{
    [Fact]
    public void NativePngTracesSharedJunctionsAndFitsWholeAnchoredPanels()
    {
        const int size = 96;
        using var bitmap = new SKBitmap(size,size);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var ink = new SKPaint { Color = SKColors.Black, StrokeWidth = 2, Style = SKPaintStyle.Stroke };
        canvas.DrawRect(20,20,56,56,ink);
        canvas.DrawLine(20,48,76,48,ink);
        canvas.DrawLine(48,20,48,76,ink);
        canvas.Flush();
        using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
        var path = Path.Combine(Path.GetTempPath(), "odl-wire-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            File.WriteAllBytes(path,data.ToArray());
            var source = AutoMeshWireSource.Read(path);
            var wire = AutoMeshRasterWire.Trace(source,Assert.Single(source.Layers),AutoMeshWireInk.Automatic,.5f,CancellationToken.None);
            Assert.Equal(4,wire.Faces.Length);
            Assert.NotEmpty(wire.Junctions);
            Assert.Single(wire.Faces.Select(f => f.Chart).Distinct());
            var target = new DenseTarget("test","wire","",size,size,4);
            var points = Enumerable.Range(0,target.Columns*target.Rows).Select(i =>
            {
                var p = target.Uv(i);
                return p.X is > .22f and < .77f && p.Y is > .22f and < .77f
                    ? (DensePoint?)new(new(p.X,-p.Y,.3f),-Vector3.UnitZ,0) : null;
            }).ToArray();
            var a = new Vector3(.35f,-.35f,.3f);
            var actual = new AutoMeshPart("Mesure isolée",0,[a,a + .01f*Vector3.UnitX,a + .01f*Vector3.UnitY],
                [-Vector3.UnitZ,-Vector3.UnitZ,-Vector3.UnitZ],[new(.35f,.35f),new(.36f,.35f),new(.35f,.34f)],[0,2,1]);
            var fit = new DenseFit(actual,points,new(1,target,"Test","Test",1,1,0,0,0,0,0,0,0,0,0,null,0,new(1,1,1),[]),
                new(Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,1));
            var fitted = AutoMeshWirePanels.Fit(wire,fit,CancellationToken.None);
            Assert.NotNull(fitted.Estimated);
            Assert.InRange(fitted.Report.AcceptedWholeFaces,1,4);
            for (var i = 0; i < fitted.Estimated.Points.Length; i++)
            {
                var p = fitted.Estimated.Points[i];
                var uv = fitted.Estimated.Uvs![i];
                Assert.InRange(Vector2.Distance(uv,new(p.X,-p.Y)),0,.0001f);
                Assert.InRange(p.Z,.2999f,.3001f);
            }
            var noEvidence = AutoMeshWirePanels.Fit(wire,fit with { Points = new DensePoint?[points.Length] },CancellationToken.None);
            Assert.Null(noEvidence.Estimated);
            Assert.Equal(fitted.Flat.Indices,noEvidence.Flat.Indices);
        }
        finally { File.Delete(path); }
    }
}
