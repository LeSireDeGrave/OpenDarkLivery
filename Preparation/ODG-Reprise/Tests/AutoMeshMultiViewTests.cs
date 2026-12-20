// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshMultiViewTests
{
    [Fact]
    public void RefinesOpenWheelSilhouettesWithoutUsingTheIndependentView()
    {
        var car = new[]
        {
            Box("Cellule",new(-.38f,.12f,-1.7f),new(.38f,.65f,1.8f)),
            Box("Aileron",new(-.7f,.73f,-1.8f),new(.7f,.83f,-1.6f)),
            Box("Roue avant gauche",new(-.82f,.01f,1),new(-.62f,.49f,1.5f)),
            Box("Roue avant droite",new(.62f,.01f,1),new(.82f,.49f,1.5f)),
            Box("Roue arrière gauche",new(-.86f,.01f,-1.4f),new(-.62f,.49f,-.89f)),
            Box("Roue arrière droite",new(.62f,.01f,-1.4f),new(.86f,.49f,-.89f))
        };
        var side = View("side",AutoMeshDirection.Side,false,(10,78),(10,32),(13,28),(16,28),(16,39),(82,39),(82,78))
            with { Features = [new("mire",new(56.6f,62.4f),UvCode: 23)] };
        var top = View("top",AutoMeshDirection.Top,false,(10,9),(16,9),(16,28),(82,28),(82,60),(16,60),(16,74),(10,74))
            with { Features = [new("mire",new(56.6f,38.4f),UvCode: 23)] };
        var front = View("front",AutoMeshDirection.Front,false,(24,78),(24,38),(33,38),(33,34),(68,34),(68,38),(75,38),(75,78));
        var withheld = View("holdout",AutoMeshDirection.OppositeSide,true,(1,1),(70,1),(70,70),(1,70))
            with { Features = [new("mire",new(48.4f,62.4f),UvCode: 23)] };
        var input = new AutoMeshMultiViewInput(1,"atlas","Monoplace de qualification algorithmique",[side,top,front],.05f);
        var a = AutoMeshMultiView.Refine(car,input,"","atlas",.06f);
        var b = AutoMeshMultiView.Refine(car,input with { Views = [side,top,front,withheld] },"","atlas",.06f);
        Assert.Throws<InvalidDataException>(() => AutoMeshMultiView.Refine(car,input,"","autre atlas",.06f));
        Assert.Contains(a.Report.Views, score => score.RefinedIoU > score.InitialIoU);
        Assert.NotEmpty(a.Envelope!.Indices);
        Assert.Null(a.Envelope.Uvs);
        Assert.Equal(a.Envelope.Points,b.Envelope!.Points);
        Assert.All(a.Envelope.Normals, normal => Assert.InRange(normal.Length(), .999f, 1.001f));
        var track = Assert.Single(b.Report.Tracks!);
        Assert.InRange(Vector3.Distance(track.Position.Value,new(.2f,.4f,.3f)),0,.0001f);
        Assert.InRange(track.Reprojection.Single(error => error.Holdout).ErrorPixels,4.99,5.01);
        Assert.True(b.Report.Views.Single(view => view.Holdout).View == "holdout");
        for (var i = 0; i < car.Length; i++)
        {
            Assert.Equal(a.Parts[i].Points,b.Parts[i].Points);
            Assert.Same(car[i].Uvs,b.Parts[i].Uvs);
            Assert.All(b.Parts[i].Normals, n => Assert.True(float.IsFinite(n.LengthSquared())));
        }
    }

    [Fact]
    public void CalibrationCodeRecoversAllCellsAndTheirOrientation()
    {
        const int n = AutoMeshUvMarker.Cells;
        Span<byte> cells = stackalloc byte[n*n];
        for (var id = 0; id < 256; id++)
        for (var turn = 0; turn < 4; turn++)
        {
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var (column,row) = turn switch { 0 => (x,y), 1 => (n-1-y,x), 2 => (n-1-x,n-1-y), _ => (y,n-1-x) };
                cells[row*n+column] = AutoMeshUvMarker.IsLight(id,x,y) ? (byte)210 : (byte)20;
            }
            Assert.True(AutoMeshUvMarker.TryDecode(cells,out var decoded,out var orientation));
            Assert.Equal(id,decoded);
            Assert.Equal(turn,orientation);
            cells[0] = 220;
            Assert.False(AutoMeshUvMarker.TryDecode(cells,out _,out _));
        }
    }

    [Fact]
    public void ReadsAnExportedStyleMarkerFromAnImage()
    {
        const int id = 178;
        using var bitmap = new SKBitmap(100,100);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint();
        canvas.Clear(SKColors.White);
        for (var y=0;y<AutoMeshUvMarker.Cells;y++)
        for (var x=0;x<AutoMeshUvMarker.Cells;x++)
        {
            paint.Color = AutoMeshUvMarker.IsLight(id,x,y) ? SKColors.White : SKColors.Black;
            canvas.DrawRect(20+x*10,20+y*10,10,10,paint);
        }
        canvas.Flush();
        Vector2[] corners = [new(20,20),new(80,20),new(80,80),new(20,80)];
        Assert.True(AutoMeshUvMarker.TrySample(bitmap,corners,out var decoded,out var center));
        Assert.Equal(id,decoded);
        Assert.Equal(new Vector2(50,50),center);
        Array.Reverse(corners);
        Assert.False(AutoMeshUvMarker.TrySample(bitmap,corners,out _,out _));
    }

    private static AutoMeshSilhouette View(string name,AutoMeshDirection direction,bool holdout,params (int X,int Y)[] outline)
    {
        AutoMeshScale[] marks = [new(new(50,80),0,0), new(new(72,36),1,1)];
        if (direction == AutoMeshDirection.Top) marks = [new(new(50,45),0,0),new(new(72,12),1,1)];
        return new(name,direction,holdout,100,100,marks,outline.Select(p => new AutoMeshImagePoint(p.X,p.Y)).ToArray());
    }

    private static AutoMeshPart Box(string name,Vector3 min,Vector3 max)
    {
        Vector3[] points = [new(min.X,min.Y,min.Z),new(max.X,min.Y,min.Z),new(max.X,max.Y,min.Z),new(min.X,max.Y,min.Z),
            new(min.X,min.Y,max.Z),new(max.X,min.Y,max.Z),new(max.X,max.Y,max.Z),new(min.X,max.Y,max.Z)];
        uint[] faces = [0,2,1,0,3,2,4,5,6,4,6,7,0,4,7,0,7,3,1,2,6,1,6,5,0,1,5,0,5,4,3,7,6,3,6,2];
        return new(name,0,points,Enumerable.Repeat(Vector3.UnitY,8).ToArray(),new Vector2[8],faces);
    }
}
