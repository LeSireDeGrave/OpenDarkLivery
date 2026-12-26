// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record TranslationVisual(Control Control,ITransform? Original,TranslateTransform Offset,IShape Shape,ShapeBounds InitialBounds);
    private TranslationVisual[] _translationVisuals=Array.Empty<TranslationVisual>();

    private static ITransform? AddTranslationVisualOffset(Control control,TranslateTransform offset)
    {
        var original=control.RenderTransform;var transform=new TransformGroup();
        if(original!=null)transform.Children.Add(new MatrixTransform(original.Value));
        transform.Children.Add(offset);control.RenderTransform=transform;
        return original;
    }

    private bool CanRetainTranslationVisuals(bool allowImages=false)
    {
        if(_viewModel==null)return false;
        using var timing=InteractionPerformance.Measure("Drawing.Translation.Eligibility");
        using var hierarchy=new DocumentHierarchyReadScope();
        var selected=_groupDrag.DragShapes;
        var leaves=selected.SelectMany(GroupHierarchy.Leaves).ToArray();
        return !leaves.Any(s=>s is ImageShape image&&(!(allowImages||_independentCanvas)||image.Clip!=null)||
                s is ITextShape && !_independentCanvas || s is LinkedCloneShape or DynamicArrayShape or VectorMasterShape||s.VisualStyle.StainedGlass!=null)&&
            // HasClones already walks descendants. Reuse one document index,
            // rather than scanning the entire document once per selected leaf.
            !selected.Any(s=>LinkedCloneService.HasClones(_viewModel.Document,s))&&
            !_viewModel.GetAllShapes().OfType<TextShape>().Any(t=>t.PathBinding!=null);
    }

    private void BeginTranslationVisuals()
    {
        if(DenseDragActive||!CanRetainTranslationVisuals())return;
        var selected=_groupDrag.DragShapes.ToHashSet();
        // These renderers can have document-wide dependencies/recomposition.
        // Retain their established refresh path rather than freezing a dependent.
        bool Selected(IShape shape)
        {for(IShape? current=shape;current!=null;current=AffineGeometry.Parent(current))if(selected.Contains(current))return true;return false;}
        var candidates=DrawingCanvas.Children.SelectMany(c=>c.GetVisualDescendants().OfType<Control>().Prepend(c))
            .Where(c=>c.Tag is IShape shape&&(shape is not IGroupShape||c is ProjectedCanvas)&&Selected(shape)).ToHashSet();
        if(candidates.Any(c=>c.GetVisualAncestors().OfType<ProjectedCanvas>().Any(p=>!candidates.Contains(p))))return;
        var controls=candidates.Where(c=>!c.GetVisualAncestors().OfType<Control>().Any(candidates.Contains)).ToArray();
        if(controls.Length==0)return;
        _translationVisuals=controls.Select(control=>
        {
            var offset=new TranslateTransform();var original=AddTranslationVisualOffset(control,offset);
            var shape=(IShape)control.Tag!;
            return new TranslationVisual(control,original,offset,shape,shape.GetWorldBounds());
        }).ToArray();
    }

    private bool RefreshTranslationVisuals()
    {
        if(_translationVisuals.Length==0)return false;
        if(_translationVisuals.Any(item=>item.Control.Parent==null)){ClearTranslationVisuals();return false;}
        using var timing=InteractionPerformance.Measure("Drawing.Translation.Update");
        foreach(var item in _translationVisuals)
        {
            var bounds=item.Shape.GetWorldBounds();
            item.Offset.X=bounds.MinX-item.InitialBounds.MinX;item.Offset.Y=bounds.MinY-item.InitialBounds.MinY;
        }
        InteractionPerformance.Count("Drawing.Translation.Controls",_translationVisuals.Length);
        _pointerIndexDeferred=true;InteractionPerformance.Count("Drawing.PointerIndex.Deferred");
        DrawActiveGroupIndicator();RefreshTransformationSelection();
        return true;
    }

    private void ClearTranslationVisuals()
    {
        if(_axisDistance!=null)CanvasViewport.InteractionSurface.Children.Remove(_axisDistance);
        _axisDistance=null;
        foreach(var item in _translationVisuals)item.Control.RenderTransform=item.Original;
        _translationVisuals=Array.Empty<TranslationVisual>();
    }
}
