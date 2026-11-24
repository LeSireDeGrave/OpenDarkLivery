// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Views;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<IDocument?> PrepareDxfImportAsync(string path, ImportExportService service)
    {
        try { return service.ImportDxf(path); }
        catch (DxfUnitsRequiredException)
        {
            var factor = await Views.DxfUnitsDialog.ChooseAsync(this);
            return factor.HasValue ? service.ImportDxf(path, factor.Value) : null;
        }
    }

    internal static ShapeBounds? DxfDrawingBounds(IDocument drawing)
    {
        var bounds = drawing.Layers.SelectMany(l => l.Shapes).Select(s => s.GetWorldBounds()).ToArray();
        return bounds.Length == 0 ? null : new ShapeBounds(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY),
            bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
    }

    private async Task<ShapeBounds?> ChooseDxfPageAsync(IDocument drawing, string format = "DXF", ShapeBounds? initialPage = null)
    {
        var page = initialPage ?? _viewModel!.Document.PageBounds;
        if (DxfDrawingBounds(drawing) is not { } bounds) return page;
        if (bounds.MinX >= page.MinX && bounds.MinY >= page.MinY && bounds.MaxX <= page.MaxX && bounds.MaxY <= page.MaxY) return page;
        var enlarged = new ShapeBounds(Math.Min(page.MinX, bounds.MinX), Math.Min(page.MinY, bounds.MinY),
            Math.Max(page.MaxX, bounds.MaxX), Math.Max(page.MaxY, bounds.MaxY));
        enlarged = enlarged with { MaxX = enlarged.MinX + Math.Max(1, enlarged.Width), MaxY = enlarged.MinY + Math.Max(1, enlarged.Height) };
        var dialog = new Window { Title = WindowUx.Format("Dxf.PageTitle", format), Width = 660, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var message = new TextBlock { Name = "DxfExtentMessage", TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Text = WindowUx.Format("Dxf.ExtentDetails", format, bounds.Width, bounds.Height, page.Width, page.Height,
                bounds.MinX, bounds.MaxX, bounds.MinY, bounds.MaxY,
                Math.Max(0, page.MinX-bounds.MinX), Math.Max(0, bounds.MaxX-page.MaxX),
                Math.Max(0, page.MinY-bounds.MinY), Math.Max(0, bounds.MaxY-page.MaxY),
                enlarged.Width, enlarged.Height, enlarged.MinX, enlarged.MinY) };
        var enlarge = new Button { Content = "Agrandir le document au dessin", HorizontalAlignment = HorizontalAlignment.Stretch };
        var keep = new Button { Content = "Conserver le document actuel et importer aux dimensions réelles", HorizontalAlignment = HorizontalAlignment.Stretch };
        var cancel = new Button { Content = "Annuler", HorizontalAlignment = HorizontalAlignment.Right };
        ShapeBounds? chosen = null;
        enlarge.Click += (_, _) => { chosen = enlarged; dialog.Close(); };
        keep.Click += (_, _) => { chosen = page; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => cancel.Focus();
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = { WindowUx.Heading("Dxf.PageQuestion", "Help.PageBounds"), new Expander { Header = WindowUx.Text("Window.Details"), Content = message }, enlarge, keep, cancel } };
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(this);
        return chosen;
    }

    private void FitDxfDrawing(IDocument drawing)
    {
        if (DxfDrawingBounds(drawing) is { } bounds) CanvasViewport.FitImportedDrawingAfterLayout(bounds);
    }
}
