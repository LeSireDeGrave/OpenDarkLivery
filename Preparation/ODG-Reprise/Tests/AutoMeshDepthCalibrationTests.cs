// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshDepthCalibrationTests
{
    [Fact]
    public async Task PackagedWorkerRunsOfflineWithCpuFromTheNativeService()
    {
        var root = Environment.GetEnvironmentVariable("ODL_LOCAL_DEPTH_RUNTIME");
        var source = Environment.GetEnvironmentVariable("ODL_LOCAL_DEPTH_RECIPE_SOURCE");
        var target = Environment.GetEnvironmentVariable("ODL_LOCAL_DEPTH_RECIPE_OUTPUT");
        if (root == null || source == null || target == null) return;
        var kit = Assert.Single(Directory.EnumerateDirectories(source,"Mire-*"));
        var cameras = AutoMeshDenseCameras.ReadColmap(Path.Combine(source,"cameras-verite"));
        var captures = Directory.EnumerateDirectories(Path.Combine(kit,"captures"))
            .Select(path => (Path:path,Name:Path.GetFileName(path))).Where(x => cameras.ContainsKey(x.Name) && !x.Name.StartsWith("controle-",StringComparison.Ordinal)
                && File.Exists(Path.Combine(x.Path,AutoMeshColorStudy.FileName))).Take(2)
            .Select(x => new DenseCapture(x.Name,Path.Combine(x.Path,"ancre.png"),cameras[x.Name].Width,cameras[x.Name].Height,
                new Dictionary<int,DenseObservation>(),0,0,false)).ToArray();
        Assert.Equal(2,captures.Length);
        var model = Path.Combine(root,"model");
        var driver = new AutoMeshLocalDepth(Path.Combine(root,"python.exe"),Path.Combine(root,"automesh_local_depth.py"),
            Path.Combine(root,"packages"),Path.Combine(model,"model.onnx"),Path.Combine(model,"preprocessor_config.json"));
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var result = await driver.Run(target,captures,cameras,limit.Token,cpu:true,profile:true);
        using var receipt = JsonDocument.Parse(File.ReadAllBytes(result.Process.Path));
        Assert.Equal("CPUExecutionProvider",receipt.RootElement.GetProperty("Providers")[0].GetString());
        foreach (var view in result.Views)
        {
            var camera = cameras[view.Name];
            var frame = new DenseFrame(Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,1);
            var map = AutoMeshDepthFusion.Read(Path.Combine(result.Directory,$"map-{view.Id}.bin"),camera,frame);
            Assert.Equal((camera.Width,camera.Height),(map.Width,map.Height));
            Assert.True(map.Values.Max() > map.Values.Min());
        }
    }

    [Fact]
    public void QualifiesNonplanarDisparityOnReservedAnchorsAndRejectsFlatPrediction()
    {
        const int width = 320, height = 256;
        var camera = new DenseCamera(width,height,260,260,160,128,Quaternion.Identity,Vector3.Zero);
        var target = new DenseTarget("test","calibration","",width,height,8);
        var points = new DensePoint?[target.Rows*target.Columns];
        var samples = new Dictionary<int,DenseObservation>();
        var values = Enumerable.Range(0,width*height).Select(i =>
            3f + .8f*MathF.Sin(i%width/23f) + .4f*MathF.Cos(i/width/17f)).ToArray();
        for (var y = 12; y < height-12; y += 14)
        for (var x = 12; x < width-12; x += 16)
        {
            var raw = values[y*width+x];
            var z = 1/(.22f+.037f*raw);
            var p = new Vector3((x+.5f-160)*z/260,(y+.5f-128)*z/260,z);
            var id = samples.Count;
            samples.Add(id,new(new(x+.5f,y+.5f),1));
            points[id] = new(p,-Vector3.UnitZ,0);
        }
        var part = new AutoMeshPart("mesure",0,[Vector3.Zero,Vector3.UnitX,Vector3.UnitY],
            [Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],[Vector2.Zero,Vector2.UnitX,Vector2.UnitY],[0,1,2]);
        var frame = new DenseFrame(Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,1);
        var fit = new DenseFit(part,points,new(1,target,"Test","Test",1,1,0,0,0,0,0,0,0,0,0,null,0,new(1,1,1),[]),frame);
        var capture = new DenseCapture("pose","",width,height,samples,0,0,false);
        var estimate = new AutoMeshDepthFusion.DepthView(camera,width,height,values,Vector3.Zero);
        var yes = AutoMeshDepthCalibration.Fit(estimate,null,capture,fit,CancellationToken.None);
        Assert.True(yes.Report.Qualified);
        Assert.NotNull(yes.Field);
        Assert.InRange(yes.Report.Residuals.Single(x => x.Method == yes.Report.Decision).P95Mm,0,.01);
        var flat = estimate with { Values = Enumerable.Repeat(1f,values.Length).ToArray() };
        var no = AutoMeshDepthCalibration.Fit(flat,null,capture,fit,CancellationToken.None);
        Assert.False(no.Report.Qualified);
        Assert.Null(no.Field);
    }
}
