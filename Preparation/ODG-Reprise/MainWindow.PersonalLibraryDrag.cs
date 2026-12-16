// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private LibraryPlacementDrag? _libraryPlacementDrag;

    private sealed class LibraryPlacementDrag(IDocument document, OverlayLayer overlay, CancellationTokenSource cancellation)
    {
        internal IDocument Document { get; } = document;
        internal ILayer Layer { get; } = document.ActiveLayer;
        internal OverlayLayer Overlay { get; } = overlay;
        internal CancellationTokenSource Cancellation { get; } = cancellation;
        internal ScreenPoint Pointer { get; set; }
        internal PersonalLibraryContent.Placement? Placement { get; set; }
        internal Canvas? Preview { get; set; }
    }

    private async Task BeginLibraryPlacementDragAsync(Guid id, PointerEventArgs e)
    {
        var surface = CanvasViewport.InteractionSurface;
        if (!CanInsertPersonalLibrary() || _viewModel == null || OverlayLayer.GetOverlayLayer(surface) is not { } overlay) return;
        CancelLibraryPlacementDrag();
        var drag = new LibraryPlacementDrag(_viewModel.Document, overlay,
            CancellationTokenSource.CreateLinkedTokenSource(_personalLibraryLifetime.Token))
        { Pointer = e.GetPosition(surface) };
        _libraryPlacementDrag = drag;
        try
        {
            var content = await PersonalLibrary.LoadAsync(id, drag.Cancellation.Token);
            if (!ReferenceEquals(_libraryPlacementDrag, drag)) return;
            if (!CanDropLibraryPlacement(drag)) { CancelLibraryPlacementDrag(); return; }
            drag.Placement = PersonalLibraryContent.PreparePlacement(content, PreparePersonalLibraryText);
            var preview = new Canvas
            {
                Name = "LibraryPlacementPreview",
                Opacity = .55,
                IsHitTestVisible = false,
                UseLayoutRounding = false,
                RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute)
            };
            RenderOptions.SetRequiresFullOpacityHandling(preview, true);
            foreach (var shape in drag.Placement.Shapes)
                if (shape.IsVisible && CreateShapeControl(shape) is { } visual) preview.Children.Add(visual);
            Views.DocumentImageControl.Compose(preview.Children.ToArray());
            drag.Preview = preview;
            UpdateLibraryPlacementPreview(drag);
            overlay.Children.Add(preview);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (PersonalLibraryStore.Recoverable(error))
        {
            if (!ReferenceEquals(_libraryPlacementDrag, drag)) return;
            CancelLibraryPlacementDrag();
            LibraryPanel.ShowError(error.Message);
        }
    }

    private bool CanDropLibraryPlacement(LibraryPlacementDrag drag) =>
        CanInsertPersonalLibrary() && ReferenceEquals(_viewModel?.Document, drag.Document) &&
        ReferenceEquals(drag.Document.ActiveLayer, drag.Layer);

    private void MoveLibraryPlacementDrag(PointerEventArgs e)
    {
        if (_libraryPlacementDrag is not { } drag) return;
        drag.Pointer = e.GetPosition(CanvasViewport.InteractionSurface);
        UpdateLibraryPlacementPreview(drag);
    }

    private DocumentAffine LibraryPlacementTranslation(PersonalLibraryContent.Placement placement, ScreenPoint pointer)
    {
        var world = CanvasViewport.ViewportState.ScreenToWorld(pointer);
        return placement.TranslationTo(new Core.Point(world.X, world.Y));
    }

    private void UpdateLibraryPlacementPreview(LibraryPlacementDrag drag)
    {
        if (drag.Preview is not { } preview || drag.Placement is not { } placement) return;
        var surface = CanvasViewport.InteractionSurface;
        if (surface.TransformToVisual(drag.Overlay) is not { } toOverlay || !CanDropLibraryPlacement(drag))
        {
            preview.IsVisible = false;
            return;
        }
        var delta = LibraryPlacementTranslation(placement, drag.Pointer);
        // The pointer is already in viewport-local DIP. Apply the same world translation
        // as insertion, then the live camera and the viewport-to-overlay layout transform.
        preview.RenderTransform = new MatrixTransform(Matrix.CreateTranslation(delta.E, delta.F) *
            CanvasViewport.ViewportState.Transform * toOverlay);
        preview.IsVisible = true;
    }

    private void FinishLibraryPlacementDrag(PointerEventArgs e)
    {
        if (_libraryPlacementDrag is not { } drag) return;
        var surface = CanvasViewport.InteractionSurface;
        var position = e.GetPosition(surface);
        var hit = this.InputHitTest(e.GetPosition(this)) as Visual;
        var canDrop = drag.Preview is { IsVisible: true } && CanDropLibraryPlacement(drag) &&
            new Rect(surface.Bounds.Size).Contains(position) &&
            (ReferenceEquals(hit, surface) || hit != null && surface.IsVisualAncestorOf(hit));
        CancelLibraryPlacementDrag();
        if (!canDrop || drag.Placement is not { } placement) return;
        try
        {
            CommitLibraryPlacement(drag.Document, placement, LibraryPlacementTranslation(placement, position));
            surface.Focus();
        }
        catch (Exception error) when (PersonalLibraryStore.Recoverable(error)) { LibraryPanel.ShowError(error.Message); }
    }

    private void CancelLibraryPlacementDrag()
    {
        if (_libraryPlacementDrag is not { } drag) return;
        _libraryPlacementDrag = null;
        if (drag.Preview != null) drag.Overlay.Children.Remove(drag.Preview);
        drag.Cancellation.Cancel();
        drag.Cancellation.Dispose();
    }
}
