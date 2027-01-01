// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async void OnReplaceLiveryLogo(object? sender, RoutedEventArgs e)
    {
        const string title = "Remplacer les occurrences du logo";
        if (_viewModel?.Document is not Document { Livery: { } project } document
            || _selectionService.GetSelectedShapes().ToArray() is not [var selection])
        {
            await ShowMessage(title, "Sélectionnez une image de la livrée maître ou l’un de ses clones liés.");
            return;
        }
        try
        {
            var resolved = selection is LinkedCloneShape clone ? clone.Source : selection;
            var location = DocumentHierarchyLocator.Find(document, resolved);
            if (resolved is not ImageShape { AvailablePixels: { } original } source || location == null
                || project.IsTechnical(location.Layer.Id) || project.IsVariantLayer(location.Layer.Id)
                || !LinkedCloneService.CanEdit(document, source))
            {
                await ShowMessage(title, "Sélectionnez le logo éditable dans un calque commun de la livrée maître.");
                return;
            }
            var matches = document.Layers.Where(layer => !project.IsTechnical(layer.Id) && !project.IsVariantLayer(layer.Id))
                .SelectMany(layer => layer.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>()
                .Where(image => image.AvailablePixels?.ContentKey == original.ContentKey && LinkedCloneService.CanEdit(document, image))
                .ToArray();
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Choisir le nouveau logo PNG",
                FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
            });
            if (files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
            var replacement = await RunLiveryIo(() => LiveryTextures.ReadPng(path));
            var linked = LinkedCloneService.ClonesOf(document, source).Count;
            var dialog = LiveryDialog(title, out var panel);
            panel.Children.Add(WorkshopSecondary($"Remplacer par {Path.GetFileName(path)} en conservant les positions et les dimensions. Les clones liés suivent leur maître. Les images indépendantes des variantes sont conservées."));
            panel.Children.Add(WorkshopButton($"Remplacer uniquement le maître et ses {linked} clones", () => dialog.Close(1)));
            if (matches.Length > 1)
                panel.Children.Add(WorkshopButton($"Remplacer aussi les copies indépendantes ({matches.Length} images communes)", () => dialog.Close(2)));
            panel.Children.Add(WorkshopButton("Annuler", () => dialog.Close(0)));
            var scope = await dialog.ShowDialog<int>(this);
            if (scope == 1) matches = [source];
            if (scope is not (1 or 2) || !ReferenceEquals(document.Livery, project)
                || matches.Any(image => image.AvailablePixels?.ContentKey != original.ContentKey
                    || !LinkedCloneService.CanEdit(document, image))) return;
            var before = matches.Select(image => (Image: image, State: image.CaptureParameters())).ToArray();
            document.History.Push(new LiveryEdit(title, () =>
            {
                foreach (var image in matches)
                {
                    image.SetEmbedded(replacement, Path.GetFileName(path), DocumentFormat.Png);
                    image.ReferencePath = null;
                }
            }, () =>
            {
                foreach (var (image, state) in before) image.RestoreParameters(state);
            }));
            RefreshAfterHistory();
        }
        catch (Exception ex) { await ShowMessage(title, ex.Message); }
    }
}
