// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void InitializeCanvasNavigation()
    {
        if(_viewModel==null)return;
        var document=_viewModel.Document;
        CanvasViewport.NavigationContentBounds=ReadNavigationContentBounds;
        document.StateChanged+=NavigationDocumentChanged;
        CanvasViewport.InvalidateNavigationBounds();
        Closed+=(_,_)=>
        {
            document.StateChanged-=NavigationDocumentChanged;
            CanvasViewport.NavigationContentBounds=null;
        };
    }
    private void NavigationDocumentChanged(object? sender,EventArgs e)=>CanvasViewport.InvalidateNavigationBounds();
    private ShapeBounds? ReadNavigationContentBounds()
    {
        InteractionPerformance.Count("CanvasNavigation.BoundsPass");
        ShapeBounds? result=null;
        if(_viewModel==null)return result;
        using var reads=new PathGeometryCache.ReadScope();
        foreach(var layer in _viewModel.Document.Layers)
            foreach(var shape in layer.Shapes)
            {
                InteractionPerformance.Count("CanvasNavigation.BoundsRead");
                var bounds=shape.GetWorldBounds();
                if(CanvasNavigationRange.IsFinite(bounds))result=result is{} prior?CanvasNavigationRange.Union(prior,bounds):bounds;
            }
        return result;
    }
}
