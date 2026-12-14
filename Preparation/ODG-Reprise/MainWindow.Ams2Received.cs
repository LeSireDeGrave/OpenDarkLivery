// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _readingReceived;
    private static readonly FilePickerFileType ReceivedLiveryFileType = new("Livrée LMU, AMS2, Rally, AC EVO, Assetto Corsa 2014 ou PMR")
    {
        Patterns = ["*.dds", "*.zip", "*.xml", "ui_skin.json", "livery.json", "body_livery_albedo.png",
            AceEvoTextures.Manifest, AceEvoTextures.Color, LeMansUltimateProfile.Body, LeMansUltimateProfile.Region]
    };

    private async Task OpenReceivedLivery(string? path = null)
    {
        if (_readingReceived || _odlIoBusy || OwnedWindows.Count != 0) return;
        _readingReceived = true;
        Ams2Page? page = null;
        try
        {
            if (path == null)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "J’ai une livrée", AllowMultiple = false,
                    FileTypeFilter = [ReceivedLiveryFileType]
                });
                if (files.Count == 0) return;
                path = files[0].TryGetLocalPath() ?? throw new IOException("Choisissez une livrée locale.");
            }
            bool fromFolder = Directory.Exists(path);
            if (fromFolder)
            {
                var folder = path;
                path = new[] { LeMansUltimateProfile.Body, AceEvoTextures.Manifest, AceEvoTextures.Color, RallyReceivedLivery.Body, "body_livery_albedo.png", "ui_skin.json" }
                    .Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists)
                    ?? AcReceivedLivery.Entry(folder)
                    ?? throw new IOException("Aucune livrée LMU, Rally, AC EVO ou Assetto Corsa 2014 dans ce dossier.");
            }
            if (await RunLiveryIo(() => PmrLivery.Open(path)) is { } pmr)
            {
                await ShowPmrPremium(null, null, pmr, false);
                return;
            }
            var input = await RunLiveryIo(() => ReceivedLiveryFiles.Read(path));
            var lmu = await RunLiveryIo(() => LmuReceivedLivery.TryRead(path, input));
            if (lmu != null)
            {
                await ShowLmuPremium(null, null, new(), lmu);
                return;
            }
            var evo = await RunLiveryIo(() => AceEvoReceivedLivery.TryRead(path, input));
            if (evo != null)
            {
                await ShowEvoPremium(null, null, new(), evo);
                return;
            }
            var rally = await RunLiveryIo(() => RallyReceivedLivery.TryRead(path, input));
            if (rally != null)
            {
                await ShowRallyInstallationGuide(null, null, new(), new(), rally);
                return;
            }
            var ac = await RunLiveryIo(() => AcReceivedLivery.TryRead(path, input, fromFolder));
            if (ac != null)
            {
                await ShowAcPremium(null, null, ac);
                return;
            }
            var package = await RunLiveryIo(() => Ams2ReceivedLivery.Open(path, input));
            Ams2ReceivedLivery.Selection received;
            Task<bool>? showing = null;
            var manual = false;
            if (package.Choices.Count == 1 && package.Choices[0].Identified)
                received = package.Select(package.Choices[0], package.Choices[0].Vehicles.Single());
            else
            {
                page = new Ams2Page(this, Path.GetFileName(path));
                var selection = ReceivedFields(page, package, null);
                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Accept(object? sender, RoutedEventArgs e) => ready.TrySetResult(true);
                page.Manual = () =>
                {
                    manual = !manual;
                    page.Next.Content = manual ? "Continuer en manuel" : "Continuer";
                };
                page.Next.Click += Accept;
                showing = page.Dialog.ShowDialog<bool>(this);
                page.Fit();
                await Task.WhenAny(showing, ready.Task);
                page.Next.Click -= Accept;
                if (showing.IsCompleted) return;
                received = selection();
            }
            await ShowAms2Premium(null, null, null, new(received.Car), received.Car, package, received, page, showing, manual);
        }
        catch (Exception error)
        {
            if (page?.Dialog.IsVisible == true) page.Dialog.Close(false);
            await ShowMessage("Livrée reçue", error.Message);
        }
        finally { _readingReceived = false; }
    }

    private sealed record ReceivedVehicle(Ams2Vehicle Car)
    {
        public override string ToString() => Car.Name + " · " + (Car == Ams2Vehicle.Oreca ? "LMP2 IMSA" :
            VehicleCatalog.Find("ams2", "", Car.CatalogId)?.Class.Name ?? Car.Id);
    }

    private static Func<Ams2ReceivedLivery.Selection> ReceivedFields(Ams2Page page, Ams2ReceivedLivery package,
        Ams2ReceivedLivery.Selection? current)
    {
        page.Content.Children.Clear();
        page.Step(0);
        page.Vehicle.Text = "Automobilista 2";
        page.Back.IsVisible = false;
        page.Next.Content = "Continuer";
        var options = package.Choices;
        var body = new ComboBox { Name = "ReceivedBody", ItemsSource = options, HorizontalAlignment = HorizontalAlignment.Stretch };
        var vehicles = new ComboBox { Name = "ReceivedVehicle", HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Choisissez la voiture et sa catégorie" };
        AutomationProperties.SetName(body, "Livrée reçue");
        AutomationProperties.SetName(vehicles, "Véhicule et variante AMS2");
        if (options.Count > 1)
        {
            page.Content.Children.Add(WorkshopHeading("Quelle livrée du pack ?", 18));
            page.Content.Children.Add(body);
        }
        else page.Content.Children.Add(LiveryLabel(options[0].Name));
        var heading = WorkshopHeading("Pour quelle voiture ?", 18);
        page.Content.Children.Add(heading);
        page.Content.Children.Add(vehicles);
        void Change()
        {
            var choice = (Ams2ReceivedLivery.Choice?)body.SelectedItem;
            var candidates = choice?.Vehicles.Select(v => new ReceivedVehicle(v)).OrderBy(v => v.ToString()).ToArray() ?? [];
            vehicles.ItemsSource = candidates;
            vehicles.SelectedIndex = choice?.Identified == true ? 0 :
                Array.FindIndex(candidates, v => v.Car == current?.Car && current.Item == choice);
            heading.IsVisible = vehicles.IsVisible = choice is { Identified: false };
            page.Next.IsEnabled = vehicles.SelectedItem != null;
            page.Fit();
        }
        body.SelectionChanged += (_, _) => Change();
        vehicles.SelectionChanged += (_, _) => page.Next.IsEnabled = vehicles.SelectedItem != null;
        body.SelectedIndex = current != null ? options.IndexOf(current.Item) : options.Count == 1 ? 0 : -1;
        Change();
        return () => body.SelectedItem is Ams2ReceivedLivery.Choice choice && vehicles.SelectedItem is ReceivedVehicle target
            ? package.Select(choice, target.Car) : throw new IOException("Choisissez la livrée et la voiture correspondante.");
    }

    private Task EditReceivedCopy(Ams2ReceivedLivery.Choice item) => EditReceivedCopy(item.Name, item.Body);

    private async Task EditReceivedCopy(string name, byte[] body, bool png = false, bool tga = false)
    {
        if (_viewModel?.Document is not Document previous) return;
        var id = previous.OdlId;
        var pixels = await RunLiveryIo(() =>
        {
            if (png) return LiveryTextures.ReadPng(body);
            if (tga) return LiveryTextures.ReadTga(new MemoryStream(body, false));
            using var image = new ImageMagick.MagickImage(body, ImageMagick.MagickFormat.Dds);
            return ImagePixels.FromRgba((int)image.Width, (int)image.Height, image.ToByteArray(ImageMagick.MagickFormat.Rgba));
        });
        await NewProjectAsync();
        if (_viewModel.Document is not Document document || document.OdlId == id) return;
        document.PageBounds = new(0, 0, pixels.WidthMm, pixels.HeightMm);
        _viewModel.AddShape(new ImageShape(pixels, new(document.PageBounds.CenterX, document.PageBounds.CenterY), name: name));
        CanvasViewport.FitWorkspace();
    }
}
