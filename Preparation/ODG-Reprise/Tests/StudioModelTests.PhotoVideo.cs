// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunPhotoVideo(MainWindow window, Document document, LiveryObjMesh mesh, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var target = Path.Combine(output, "CarConcept-Studio.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(target);
        window.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Showroom 3D"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var launch = await Until(() => window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && Equals(b.Content, "Studio Photo & Vidéo")));
        launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var studio = await Until(() => window.OwnedWindows.OfType<StudioPresentationWindow>().SingleOrDefault());
        var gpu = await Until(() => studio.Preview?.GpuMetrics, () => studio.Preview?.GpuFailure);
        var front = studio.Shot with
        {
            Name = "Photo sombre · trois-quarts", Azimuth = 219, Elevation = -18, Distance = 2.85, Focal = 60,
            PanX = 0, PanY = 0, Focus = 2.7, Aperture = .018, Samples = 8, WhiteBalance = 6000, KeyTemperature = 5200
        };
        var start = front with { Id = Guid.NewGuid(), Name = "Séquence · départ", Aperture = 0, WhiteBalance = 6500 };
        var end = start with { Id = Guid.NewGuid(), Name = "Séquence · 360°", Azimuth = start.Azimuth + 360 };
        var track = start with { Id = Guid.NewGuid(), Name = "Circuit 3D", Backdrop = StudioBackdrop.Circuit, Elevation = -26 };
        var garage = start with { Id = Guid.NewGuid(), Name = "Garage 3D", Backdrop = StudioBackdrop.Garage };
        using var brand = new SKBitmap(400, 140);
        using (var canvas = new SKCanvas(brand))
        using (var font = new SKFont(SKTypeface.Default, 106))
        using (var ink = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            canvas.Clear(SKColor.Parse("#BB433A"));
            canvas.DrawText("ODL", 200, 105, SKTextAlign.Center, font, ink);
        }
        var logo = new StudioAsset(Guid.NewGuid(), "ODL", StudioAssetKind.Logo, new OdlAttachment(StudioMediaRenderer.Encode(brand, false)));
        var photo = new StudioAsset(Guid.NewGuid(), "Fond de preuve", StudioAssetKind.Photo, new OdlAttachment(StudioMediaRenderer.Encode(brand, false)));
        var hdrBytes = "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 1 +X 8\n"u8.ToArray()
            .Concat(new byte[] { 2, 2, 0, 8, 136, 128, 136, 96, 136, 64, 136, 131 }).ToArray();
        var hdri = new StudioAsset(Guid.NewGuid(), "HDRI de preuve", StudioAssetKind.Hdri, new OdlAttachment(hdrBytes));
        var authored = Path.Combine(output, "Decor-controle.obj");
        File.WriteAllText(authored, """
            o Plateau
            v -3 0 -3
            v 3 0 -3
            v 3 0 3
            v -3 0 3
            v -3 2 3
            v 3 2 3
            f 1 2 3
            f 1 3 4
            f 4 3 6
            f 4 6 5
            """);
        var environment = new StudioAsset(Guid.NewGuid(), "Plateau OBJ de preuve", StudioAssetKind.Environment, StudioModel.Read(authored).Package());
        var withPhoto = front with { Id = Guid.NewGuid(), Name = "Fond photographique", Backdrop = StudioBackdrop.Photo,
            Background = photo.Id, Hdri = hdri.Id, Aperture = 0 };
        var withModel = front with { Id = Guid.NewGuid(), Name = "Décor OBJ importé", Backdrop = StudioBackdrop.Model,
            Environment = environment.Id, Aperture = 0 };
        var data = new StudioPresentation([front, start, end, garage, track, withPhoto, withModel],
            [new(start.Id, 0, StudioTransition.Linear), new(end.Id, 6, StudioTransition.Linear)], 6, true,
            new("OpenDarkLivery", "Car Concept", "005", "Livrée conçue dans l’atelier 2D/3D", logo.Id, 3, [0, 1, 2, 3, 4, 5]),
            [logo, photo, hdri, environment]);
        Assert.True((bool)typeof(StudioPresentationWindow).GetMethod("Save", flags)!.Invoke(studio, [data])!);
        typeof(StudioPresentationWindow).GetMethod("Select", flags)!.Invoke(studio, [front]);
        var token = CancellationToken.None;
        var photograph = await studio.Capture(front, 1920, 1080, false, false, token);
        AssertImage(photograph, 1920, 1080, false);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-studio.png"), photograph);
        var clear = await studio.Capture(front, 1920, 1080, false, true, token);
        AssertImage(clear, 1920, 1080, true);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-transparent.png"), clear);
        var outdoor = await studio.Capture(track, 1920, 1080, true, false, token);
        AssertImage(outdoor, 1920, 1080, false);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-circuit.jpg"), outdoor);
        studio.Preview!.SetForceSoftware(true);
        AssertImage(await studio.Capture(track, 480, 270, false, false, token), 480, 270, false);
        studio.Preview!.SetForceSoftware(false);
        studio.Present(garage);
        await Until(() => studio.Preview?.GpuMetrics, () => studio.Preview?.GpuFailure);
        var garagePhoto = await studio.Capture(garage, 1920, 1080, false, false, token);
        AssertImage(garagePhoto, 1920, 1080, false);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-garage.png"), garagePhoto);
        AssertImage(await studio.Capture(withPhoto, 480, 270, false, false, token), 480, 270, false);
        AssertImage(await studio.Capture(withModel, 480, 270, false, false, token), 480, 270, false);
        var board = await studio.CaptureBoard(data.Board, 3840, 2160, token);
        AssertImage(board, 3840, 2160, false);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-planche.png"), board);
        studio.Present(start);
        await Until(() => studio.Preview?.GpuMetrics, () => studio.Preview?.GpuFailure);
        var ffmpeg = StudioVideoEncoder.FindExecutable();
        Assert.NotNull(ffmpeg);
        await studio.ExportVideo(Path.Combine(output, "CarConcept-360.mp4"), new(StudioVideoFormat.Mp4, 1280, 720, 24, 18), 1, ffmpeg, token);
        await studio.ExportVideo(Path.Combine(output, "CarConcept-360.webm"), new(StudioVideoFormat.WebM, 960, 540, 15, 24), 1, ffmpeg, token);
        await studio.ExportVideo(Path.Combine(output, "Sequence-" + Guid.NewGuid().ToString("N")),
            new(StudioVideoFormat.PngSequence, 641, 361, 1, 0), 1, null, token);
        var camera = studio.Preview!;
        camera.SetForceSoftware(true);
        var cpu = await studio.Capture(start, 320, 180, false, false, token);
        AssertImage(cpu, 320, 180, false);
        Assert.Null(camera.GpuMetrics);
        camera.SetForceSoftware(false);
        studio.Present(front);
        await Until(() => studio.Preview?.GpuMetrics, () => studio.Preview?.GpuFailure);
        CaptureNativeClient(studio, Path.Combine(output, "Studio-Windows.png"));
        File.WriteAllText(Path.Combine(output, "rendu.txt"), gpu + Environment.NewLine + "Profondeur de champ, PNG transparent, circuit, garage, planche, MP4, WebM, séquence PNG et repli CPU vérifiés.");
        studio.Close();
        Assert.True(await (Task<bool>)typeof(MainWindow).GetMethod("SaveDocumentAsync", flags)!.Invoke(window, [true])!);
        using var stream = File.OpenRead(target);
        var reopened = OdlArchive.Read(stream).Document;
        Assert.Equal(7, reopened.Presentation!.Shots.Length);
        Assert.Equal(2, reopened.Presentation.Keys.Length);
        Assert.Equal(logo.Content.Bytes, reopened.Presentation.Assets.Single(a => a.Id == logo.Id).Content.Bytes);
        Assert.Equal(environment.Content.Bytes, reopened.Presentation.Assets.Single(a => a.Id == environment.Id).Content.Bytes);
        Assert.NotEmpty(reopened.StudioAtlases!.Others);
    }

    private static void AssertImage(byte[] bytes, int width, int height, bool alpha)
    {
        using var image = SKBitmap.Decode(bytes);
        Assert.Equal((width, height), (image.Width, image.Height));
        Assert.Equal(alpha ? (byte)0 : (byte)255, image.GetPixel(0, 0).Alpha);
        Assert.True(image.Pixels.Select(c => (uint)c).Distinct().Take(200).Count() >= 200);
    }

    private static async Task<T> Until<T>(Func<T?> find, Func<string?>? error = null) where T : class
    {
        for (var i = 0; i < 400; i++)
        {
            if (find() is { } result) return result;
            if (error?.Invoke() is { } reason) throw new InvalidOperationException(reason);
            await Task.Delay(50);
        }
        throw new InvalidOperationException("La vue attendue n’a pas été présentée.");
    }
}
