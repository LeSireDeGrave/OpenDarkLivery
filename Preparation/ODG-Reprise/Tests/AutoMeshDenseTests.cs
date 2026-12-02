// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshDenseTests
{
    [Fact]
    public void GrayCodeRecoversExactAtlasAndRejectsDuplicateProjection()
    {
        var root = TestOutput.WorkDirectory("dense-decoding");
        var target = Target(43, 35);
        var kit = AutoMeshDensePattern.Export(root, target, CancellationToken.None);
        var pose = Directory.CreateDirectory(Path.Combine(root, "pose")).FullName;
        foreach (var frame in AutoMeshDensePattern.Frames(target))
        {
            var tga = File.ReadAllBytes(Path.Combine(kit, frame, "customskin.tga"));
            using var image = new SKBitmap(target.Width * 2 + 5, target.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
            for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var copy = x >= target.Width + 5;
                var u = copy ? x - target.Width - 5 : x;
                var color = u < target.Width && (!copy || u < 8 && y < 8)
                    ? Color((y * target.Width + u) * 4 + 18) : new SKColor(93, 93, 93);
                image.SetPixel(x, y, color);
            }
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var output = File.Create(Path.Combine(pose, frame + ".png"));
            data.SaveTo(output);
            SKColor Color(int i) => new((byte)(tga[i + 2] * .72 + 12), (byte)(tga[i + 1] * .65 + 18), (byte)(tga[i] * .55 + 23));
        }
        var captured = AutoMeshDensePattern.Read(pose, target, false, CancellationToken.None);
        Assert.Equal(target.Columns * target.Rows, captured.Samples.Count);
        Assert.Equal(1, captured.Ambiguous);
        Assert.Equal(0, captured.Samples[0].Confidence);
        for (var id = 1; id < captured.Samples.Count; id++)
            Assert.InRange(Vector2.Distance(captured.Samples[id].Pixel, target.Uv(id) * new Vector2(target.Width, target.Height)), 0, .001f);
    }

    [Fact]
    public void PerspectiveFusionPreservesObservedUvAndExcludesHoldoutAndAmbiguities()
    {
        var target = Target(64, 64);
        const int size = 640;
        var cameras = new Dictionary<string, DenseCamera>
        {
            ["ajustement-gauche"] = Camera(-1.3f, 4),
            ["ajustement-droite"] = Camera(1.05f, 3.8f),
            ["controle"] = Camera(.25f, 3.6f)
        };
        var wheel = new Dictionary<DenseWheel, Vector3>
        {
            [DenseWheel.RearLeft] = new(.8f, 0, -1.2565f), [DenseWheel.RearRight] = new(-.8f, 0, -1.2565f),
            [DenseWheel.FrontLeft] = new(.8f, 0, 1.2565f), [DenseWheel.FrontRight] = new(-.8f, 0, 1.2565f)
        };
        var references = cameras.Where(p => p.Key != "controle").SelectMany(pair => wheel.Select(item =>
        {
            var p = pair.Value.Project(item.Value)!.Value;
            return new DenseWheelMark(pair.Key, item.Key, p.X, p.Y);
        })).ToArray();
        var captures = cameras.Select(pair =>
        {
            var samples = new Dictionary<int, DenseObservation>();
            for (var i = 0; i < target.Columns * target.Rows; i++)
            {
                if (i == 9) continue; // no measurement
                var uv = target.Uv(i);
                var position = new Vector3((uv.X - .5f) * .35f, .52f - uv.Y * .28f, -.3f);
                var pixel = pair.Value.Project(position)!.Value;
                if (pair.Key == "controle") pixel.X += 1.5f;
                samples[i] = i == 22 && pair.Key == "ajustement-gauche" ? new(default, 0) : new(pixel, 1);
            }
            return new DenseCapture(pair.Key, Path.Combine(Path.GetTempPath(), "absent-ancre.png"), size, size, samples,
                pair.Key == "ajustement-gauche" ? 1 : 0, 100, pair.Key == "controle");
        }).ToArray();
        var fit = AutoMeshDense.Reconstruct(target, captures, cameras, references, 2.513, "référence de la fixture", "calibrées",
            null, CancellationToken.None);
        Assert.Equal(62, fit.Report.AcceptedPoints);
        Assert.Equal(1, fit.Report.AmbiguousCells);
        Assert.Equal(0, fit.Report.ApproximationTriangles);
        Assert.Null(fit.Points[9]);
        Assert.Null(fit.Points[22]);
        Assert.DoesNotContain(target.Uv(9), fit.Surface.Uvs!);
        Assert.DoesNotContain(target.Uv(22), fit.Surface.Uvs!);
        Assert.InRange(fit.Report.Views.Single(v => v.Holdout).RmsPixels!.Value, 1.49, 1.51);
        Assert.All(fit.Report.Views.Where(v => !v.Holdout), v => Assert.InRange(v.RmsPixels!.Value, 0, .01));
        var glb = Path.Combine(TestOutput.WorkDirectory("dense-fusion"), "measured.glb");
        LiveryDelivery.Write(glb, StudioModel.WriteAutoMesh([fit.Surface]));
        var model = StudioModel.Read(glb);
        Assert.True(model.Mesh(0, 0).HasActiveUvs);
        var comparison = AutoMeshDenseQualification.Compare("AutoMesh-003", model.GeometryForQualification(0, 0, 0).ToArray(),
            fit, captures, cameras, CancellationToken.None).Single(c => c.Independent);
        Assert.InRange(comparison.GraphicRmsPixels!.Value, 1.49, 1.51);
        Assert.Null(comparison.SilhouetteIoU);

        static DenseCamera Camera(float x, float distance)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
            var center = new Vector3(x, .35f, distance);
            return new(size, size, 395, 395, 320, 320, turn, Vector3.Transform(-center, turn));
        }
    }

    [Fact]
    public void LmuSessionRestoresOriginalAfterChangingFrame()
    {
        var root = TestOutput.WorkDirectory("dense-lmu-backup");
        var game = Directory.CreateDirectory(Path.Combine(root, "lmu")).FullName;
        Directory.CreateDirectory(Path.Combine(game, "Support", "LiveryTemplates"));
        File.WriteAllBytes(Path.Combine(game, "start_protected_game.exe"), [1]);
        var destination = Directory.CreateDirectory(Path.Combine(game, LeMansUltimateProfile.ShowroomDirectory)).FullName;
        var color = Path.Combine(destination, "customskin.tga");
        var region = Path.Combine(destination, "customskin_region.tga");
        File.WriteAllBytes(color, [5, 27, 38]);
        var project = new LiveryProject("lmu", "fixture", "GTE", "template", 43, 35, Guid.Empty, null, null, true,
            [], null, [], "guide", null, null);
        var path = AutoMeshDensePattern.Export(root, DenseTarget.For(project), CancellationToken.None);
        var kit = AutoMeshDenseSession.LoadKit(path, project);
        AutoMeshDenseSession.InstallFrame(path, game, project, kit, "ancre");
        var anchorHash = LiveryDelivery.Fingerprint(color);
        Assert.True(File.Exists(region));
        AutoMeshDenseSession.InstallFrame(path, game, project, kit, "code-01-plus");
        Assert.NotEqual(anchorHash, LiveryDelivery.Fingerprint(color));
        AutoMeshDenseSession.Restore(path, project);
        Assert.False(File.Exists(region));
        Assert.False(AutoMeshDenseSession.IsInstalled(path));
        Assert.Equal<byte>([5, 27, 38], File.ReadAllBytes(color));
    }

    [Fact]
    public void ExportPorscheCalibrationWhenDeliveryPathsAreProvided()
    {
        var projectPath = Environment.GetEnvironmentVariable("ODL_DENSE_EXPORT_PROJECT");
        var output = Environment.GetEnvironmentVariable("ODL_DENSE_EXPORT_OUTPUT");
        if (projectPath == null || output == null) return;
        using var source = File.OpenRead(projectPath);
        var document = OdlArchive.Read(source).Document;
        var project = Assert.IsType<LiveryProject>(document.Livery);
        Assert.True(AutoMesh.Supports(project));
        var path = AutoMeshDensePattern.Export(output, DenseTarget.For(project), CancellationToken.None);
        var kit = AutoMeshDenseSession.LoadKit(path, project);
        Assert.All(kit.Frames, f => Assert.Equal(18 + 4096L * 4096 * 4, new FileInfo(Path.Combine(path, f, "customskin.tga")).Length));
        Assert.Equal(18 + 4096L * 4096 * 3, new FileInfo(Path.Combine(path, "customskin_region.tga")).Length);
    }

    private static DenseTarget Target(int width, int height) => new("lmu", "fixture", "guide", width, height);
}
