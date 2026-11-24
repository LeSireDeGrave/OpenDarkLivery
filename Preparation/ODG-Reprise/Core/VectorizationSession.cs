// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>A stable, non-destructive image snapshot and one native documentary transaction.</summary>
internal sealed class VectorizationSession
{
    private readonly IDocument _document;
    private readonly DocumentNodeLocation _location;
    private readonly IShapeStateSnapshot _before;
    private bool _finished;
    internal ImageShape Source { get; }
    internal ImageShape Snapshot { get; }
    internal DocumentAffine Placement { get; }
    internal DocumentAffine WorldPlacement { get; }
    internal VectorizationSession(IDocument document,ImageShape source)
    {
        _document=document;Source=source;
        if(source.AvailablePixels is null)throw new VectorizationException("Image liée indisponible. Retrouvez le fichier dans les propriétés de l'image.");
        _location=Location(document,source);
        _before=ShapeStateCapture.Capture(source);Snapshot=(ImageShape)source.Clone();
        Placement=source.DocumentTransform*source.PixelPlacement;
        WorldPlacement=AffineGeometry.EffectiveTransform(source)*source.PixelPlacement;
        if(!Placement.TryInverse(out _) || !WorldPlacement.TryInverse(out _))throw new VectorizationException("Transformation image non inversible.");
    }
    private static DocumentNodeLocation Location(IDocument document,ImageShape source)
    {
        var location=DocumentHierarchyLocator.Find(document,source);
        if(location==null || !ShapeEditPolicy.CanEdit(document,source,ShapeEditingLocks.All) || location.IsEffectivelyLocked ||
            !source.IsVisible || !location.Layer.IsVisible || location.Ancestors.Any(g=>!g.IsVisible||g.IsFlattened))
            throw new VectorizationException("Sélectionnez une image visible et déverrouillée dans le document.");
        return location;
    }
    internal bool IsCurrent()
    {
        if(_finished)return false;
        try
        {
            var location=Location(_document,Source);
            return Source.AvailablePixels is not null && ReferenceEquals(location.Layer,_location.Layer) && ReferenceEquals(location.ParentGroup,_location.ParentGroup) &&
                location.Index==_location.Index && _before.StateEquals(ShapeStateCapture.Capture(Source)) &&
                WorldPlacement==AffineGeometry.EffectiveTransform(Source)*Source.PixelPlacement;
        }
        catch(VectorizationException){return false;}
    }
    internal void Cancel()=>_finished=true;
    internal void Apply(VectorizationResult result,Action<IReadOnlyList<IShape>> select,string actionName)
    {
        if(!IsCurrent()||result.Shape==null)throw new VectorizationException("Aperçu périmé ou vide. Relancez la vectorisation.");
        var shape=result.Shape;var sourceVisible=Source.IsVisible;_finished=true;
        _document.History.Push(new UndoableAction(actionName,
            ()=>{DocumentHierarchyLocator.Find(_document,shape)!.RemoveAtIndex();if(result.HideSourceOnApply)Source.IsVisible=sourceVisible;select(new[]{Source});_document.NotifyModified();},
            ()=>{_location.Insert(_location.Index+1,shape);if(result.HideSourceOnApply)Source.IsVisible=false;select(new[]{shape});_document.NotifyModified();}));
    }
}
