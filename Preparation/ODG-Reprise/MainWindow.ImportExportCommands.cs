// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool CanExportDrawing() => _viewModel?.Document.PageBounds is { } bounds &&
        double.IsFinite(bounds.MinX) && double.IsFinite(bounds.MinY) &&
        double.IsFinite(bounds.MaxX) && double.IsFinite(bounds.MaxY) &&
        bounds.Width > 0 && bounds.Height > 0;

    private void InitializeImportExportCommands()
    {
        // Flyout items live outside the window's logical tree. Resolve the
        // translated caption from the window, including live language changes.
        ExportRasterQuickMenu.Bind(MenuItem.HeaderProperty, this.GetResourceObservable("Menu.File.ExportImage"));
        var import = new UiCommand(() => OnImportClick(this, new RoutedEventArgs()), () => _viewModel != null);
        UiCommands.Register("file.import", import, "Importer un dessin", "Fichier");
        ImportFileMenu.Command = ImportDrawingButton.Command = import;

        // These are the existing UI export routes, including the raster renderer
        // (which is not an IExporter). File filters are not a capability registry.
        var svg = new UiCommand(() => OnExportSvgClick(this, new RoutedEventArgs()), CanExportDrawing);
        var pdf = new UiCommand(() => OnExportPdfClick(this, new RoutedEventArgs()), CanExportDrawing);
        var dxf = new UiCommand(() => OnExportDxfClick(this, new RoutedEventArgs()), CanExportDrawing);
        var image = new UiCommand(() => OnExportRasterClick(this, new RoutedEventArgs()), CanExportDrawing);
        UiCommands.Register("file.export.svg", svg, "Exporter SVG", "Fichier");
        UiCommands.Register("file.export.pdf", pdf, "Exporter PDF", "Fichier");
        UiCommands.Register("file.export.dxf", dxf, "Exporter DXF", "Fichier");
        UiCommands.Register("file.export.image", image, "Exporter une image", "Fichier");
        ExportSvgMenu.Command = ExportSvgQuickMenu.Command = svg;
        ExportPdfMenu.Command = ExportPdfQuickMenu.Command = pdf;
        ExportDxfMenu.Command = ExportDxfQuickMenu.Command = dxf;
        ExportRasterMenu.Command = ExportRasterQuickMenu.Command = image;

        // A blank valid page is exportable. Scope/content diagnostics remain in
        // each established dialog; no snapshot or encoder runs during UI refresh.
        var exports = new[] { svg, pdf, dxf, image };
        var chooseExport = new UiCommand(() => { }, () => Array.Exists(exports, command => command.CanExecute(null)));
        UiCommands.Register("file.export", chooseExport, "Exporter le document", "Fichier");
        ExportFileMenu.Command = ExportDrawingButton.Command = chooseExport;
        // Avalonia submenu parents do not use the leaf-command enabled state.
        void RefreshExportMenu() => ExportFileMenu.IsEnabled = chooseExport.CanExecute(null);
        chooseExport.CanExecuteChanged += (_, _) => RefreshExportMenu();
        RefreshExportMenu();
    }
}
