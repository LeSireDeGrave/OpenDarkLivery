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
            var clones = matches.Sum(image => LinkedCloneService.ClonesOf(document, image).Count);
            if (!await ConfirmAsync(title, $"Remplacer {matches.Length} occurrence(s) dans les calques communs. "
                + $"{clones} clone(s) lié(s) suivront la mise à jour. Les images indépendantes des variantes sont conservées.",
                "Remplacer", 275) || !ReferenceEquals(document.Livery, project)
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
