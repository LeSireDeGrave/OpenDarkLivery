// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Point = Avalonia.Point;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunVehicleAdaptation(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using var sample = new VehicleUvAdaptationTests.Fixture(Path.Combine(output, "maillage-temoin"));
        var metadata = new LiveryModel("panneaux.obj", sample.Mesh.Sha256, true, 0, 0);
        var design = MainWindow.BuildStudioModelDocument(sample.Mesh, metadata, 1024, 1024);
        design.Title = "Panneaux synthétiques · contrôle de l’adaptation UV";
        design.Livery = design.Livery! with { Game = "lmu", Vehicle = sample.Atlas.Vehicle, VehicleClass = "Qualification", Model = null };
        var seed = Path.Combine(output, "Panneaux-controle-sans-modele.odl");
        using (var stream = File.Create(seed)) OdlArchive.Write(stream, OdlGraphMapper.Capture(design));
        if (File.Exists(Path.Combine(output, "Template_GTE_PorscheRSR.psd")))
        {
            var psd = Path.Combine(output, "Template_GTE_PorscheRSR.psd");
            var checksum = WorkshopAsset.Read(psd, "Studio 397");
            var official = await Task.Run(() => NativeWorkshopPsd.Prepare(WorkshopCatalog.PorscheRsr, psd));
            Assert.Equal((4096, 4096), WorkshopCatalog.PngDimensions(official.Guide));
            Assert.True(checksum.Matches());
        }
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.Width = 1500;
        window.Height = 970;
        var open = typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!;
        await (Task)open.Invoke(window, [seed])!;
        var document = (Document)((MainWindowViewModel)typeof(MainWindow).GetField("_viewModel", flags)!.GetValue(window)!).Document;
        var originalHash = document.Livery!.GuideHash;
        var origin = WorkshopAsset.Read(sample.PathObj, "Maillage témoin synthétique");
        var adaptation = (Task)typeof(MainWindow).GetMethod("AdaptVehicleModel", flags)!
            .Invoke(window, [document, document.Livery, sample.Source, 0, 0, origin, null])!;
        var dialog = await Until(() => window.OwnedWindows.FirstOrDefault(item => item.Title == "Adapter les UV au gabarit du véhicule"),
            () => adaptation.Exception?.GetBaseException().Message);
        await Dispatcher.UIThread.InvokeAsync(dialog.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var guides = dialog.GetVisualDescendants().OfType<VehicleUvGuideControl>().ToArray();
        Assert.Equal(2, guides.Length);
        var island = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        for (var index = 0; index < sample.Plan.Islands.Length; index++)
        {
            island.SelectedIndex = index;
            foreach (var mark in sample.Plan.Islands[index].Landmarks)
            {
                Click(guides[0], mark.Source);
                Click(guides[1], mark.Target);
            }
        }
        FindButton("Projeter la grille de contrôle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var checkedBox = await Until(() => dialog.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(check =>
            check.IsEnabled && check.Content?.ToString()?.StartsWith("J’ai contrôlé", StringComparison.Ordinal) == true),
            () => dialog.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text)
                .FirstOrDefault(text => text?.Contains("invalide", StringComparison.OrdinalIgnoreCase) == true
                    || text?.Contains("Chevauchement", StringComparison.OrdinalIgnoreCase) == true));
        var view = await Until(() => dialog.GetVisualDescendants().OfType<LiveryPreviewControl>().SingleOrDefault());
        await Until(() => view.GpuMetrics is { FullUploads: > 0 } ? view : null);
        CaptureNativeClient(dialog, Path.Combine(output, "adaptation-panneaux-windows.png"));
        checkedBox.IsChecked = true;
        FindButton("Enregistrer dans la bibliothèque et ouvrir en 3D").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await adaptation;
        var browser = new WorkshopCatalog();
        var cached = Assert.IsType<PreparedVehicleModel>(browser.FindPreparedModel(document.Livery!));
        Assert.Equal(1, cached.Binding.UvSet);
        Assert.Equal(cached.Binding, document.Livery!.Model);
        Assert.Equal(originalHash, document.Livery.GuideHash);
        Assert.NotNull(document.PortableModel);
        var planPath = Path.Combine(output, "Panneaux-controle.odluvmatch");
        File.WriteAllBytes(planPath, (sample.Plan with { Atlas = UvProfileKey.For(document.Livery, (1024, 1024)) }).Encode());
        var proof = Path.Combine(output, "Panneaux-adaptes-autonomes.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(proof);
        Assert.True(await (Task<bool>)typeof(MainWindow).GetMethod("SaveDocumentAsync", flags)!.Invoke(window, [true])!);
        await (Task)open.Invoke(window, [seed])!;
        await Until(() => document.Livery?.Model);
        Assert.Equal(cached.Binding, document.Livery!.Model);
        return;

        Button FindButton(string caption) => dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, caption));
        void Click(VehicleUvGuideControl control, VehicleUvPoint point)
        {
            var size = Math.Min(control.Bounds.Width, control.Bounds.Height);
            var position = new Point((control.Bounds.Width - size) / 2 + size * point.X,
                (control.Bounds.Height - size) / 2 + size * point.Y);
            control.RaiseEvent(new PointerPressedEventArgs(control, mouse, dialog, control.TranslatePoint(position, dialog)!.Value, 1,
                new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        }
    }
}
