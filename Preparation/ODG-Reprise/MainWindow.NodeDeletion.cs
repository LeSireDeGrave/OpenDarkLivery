// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _nodeDeletionPending;
    private ITypedPathShape? _nodeDeletionPreviewPath;
    private int[] _nodeDeletionPreviewContours=Array.Empty<int>();

    private async Task<PathNodeDeletionPlan?> ReviewNodeDeletion(PathNodeDeletionPlan plan,PathNodeEditingInteraction editor)
    {
        if(!plan.RequiresConfirmation)return plan;
        var document=_viewModel!.Document;var owner=PathEditOwner(editor.Path);
        var before=ShapeStateCapture.Capture(owner);var selection=editor.SelectedNodeIds.ToHashSet();
        _nodeDeletionPending=true;_nodeDeletionPreviewPath=editor.Path;
        _nodeDeletionPreviewContours=plan.Concerns.Select(c=>c.Index).ToArray();
        RefreshPathInteractionVisuals();(UiCommands.DeleteSelection as UiCommand)?.RaiseCanExecuteChanged();
        var dialog=new Window{Title="Terminer la suppression",Width=Math.Max(320,Math.Min(460,Bounds.Width-40)),
            SizeToContent=SizeToContent.Height,MaxHeight=Math.Max(240,Bounds.Height-30),CanResize=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var remove=new Button{Content="Supprimer également ce contour",Margin=new Avalonia.Thickness(4)};
        var cancel=new Button{Content="Annuler",IsCancel=true,IsDefault=true,Margin=new Avalonia.Thickness(4)};
        remove.Click+=(_,_)=>dialog.Close(true);cancel.Click+=(_,_)=>dialog.Close(false);
        var details=string.Join("\n\n",plan.Concerns.Select(c=>$"Contour {c.Index} — {c.RemainingNodes} nœud(s) restant(s), {c.WidthMm:0.##} × {c.HeightMm:0.##} mm.\n{c.Reason}"));
        dialog.Content=new StackPanel{Margin=new Avalonia.Thickness(16),Spacing=12,Children={
            new TextBlock{Text=plan.Concerns.Count==1
                ?"Cette suppression ferait disparaître tout le contour, y compris des nœuds non sélectionnés. Il est surligné dans le dessin."
                :"Cette suppression ferait disparaître les contours ci-dessous, y compris leurs parties non sélectionnées. Ils sont surlignés dans le dessin.",TextWrapping=TextWrapping.Wrap},
            new ScrollViewer{MaxHeight=Math.Min(240,Math.Max(100,Bounds.Height*.35)),
                Content=new TextBlock{Text=details,TextWrapping=TextWrapping.Wrap}},
            new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Children={remove,cancel}}}};
        try
        {
            var agreed=await dialog.ShowDialog<bool>(this);
            if(!agreed||!ReferenceEquals(_pathNodeEditing,editor)||!ReferenceEquals(_viewModel?.Document,document)||
                DocumentHierarchyLocator.Find(document,owner)==null||!editor.SelectedNodeIds.SetEquals(selection)||
                !before.StateEquals(ShapeStateCapture.Capture(owner)))return null;
            return plan.AfterConfirmation;
        }
        finally
        {
            _nodeDeletionPending=false;_nodeDeletionPreviewPath=null;_nodeDeletionPreviewContours=Array.Empty<int>();
            if(IsVisible)RefreshPathInteractionVisuals();
            (UiCommands.DeleteSelection as UiCommand)?.RaiseCanExecuteChanged();
        }
    }

    private void DrawNodeDeletionPreview()
    {
        if(_nodeDeletionPreviewPath is not {} source)return;
        var contours=ContourGeometry.Contours(source).ToArray();var root=AffineGeometry.EffectiveTransform(source);
        foreach(var index in _nodeDeletionPreviewContours)
        {
            var contour=contours[index-1];var matrix=ReferenceEquals(contour,source)?root:root*contour.DocumentTransform;
            var geometry=new PathGeometry{Figures=new PathFigures{CreatePathFigure(contour)},
                Transform=new MatrixTransform(new Avalonia.Matrix(matrix.A,matrix.B,matrix.C,matrix.D,matrix.E,matrix.F))};
            _pathInteractionVisuals.Add(new Avalonia.Controls.Shapes.Path{Data=geometry,Stroke=Brushes.OrangeRed,
                StrokeThickness=3/CanvasViewport.ViewportState.EffectivePixelsPerMillimeter,IsHitTestVisible=false,
                Tag="NodeDeletion019CHighlight"});
        }
    }
}
