// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _closingDocument;
    private Flyout? _zoomFlyout;
    private ZoomPaletteControl? _zoomPalette;
    private bool CanCloseCurrentDocument() => !IsHomePage && !_closingDocument && !_closeConfirmationActive &&
        !_odlIoBusy && !_workshops.ClosingAll && !OperationPaletteDecisionPending && _workshopDraft?.Busy != true;
    private async Task CloseCurrentDocumentAsync()
    {
        if (!CanCloseCurrentDocument()) return;
        _closingDocument = true;
        try
        {
            EndInlineTextEditing();
            if (!await ConfirmDiscardChangesAsync()) return;
            if (_workshops.Pages.Count == 1) ReturnToEmptyHome();
            else
            {
                // Activate the surviving editor while the old native window still exists.
                if (_workshops.Active == this)
                {
                    var pages = _workshops.Pages;
                    var index = pages.IndexOf(this);
                    var next = !_workshopEditorOpened && _previousWorkshop is { } previous && pages.Contains(previous)
                        ? previous : pages.Skip(index+1).Concat(pages.Take(index).Reverse())
                            .FirstOrDefault(p => !p.IsHomePage) ?? pages.First(p => p != this);
                    SelectTab(next,keepBehind:true);
                    // Keep the last frame behind the successor through its first render.
                    var rendered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    next.RequestAnimationFrame(_=>next.RequestAnimationFrame(_=>rendered.TrySetResult(true)));
                    await Task.WhenAny(rendered.Task,Task.Delay(300));
                    if(!_workshops.Pages.Contains(this) || _workshops.Active==this)return;
                }
                _allowWindowClose = true;
                Close();
            }
        }
        finally
        {
            _closingDocument = false;
            if (IsVisible) RefreshStatusBarPremium();
        }
    }
    private void InitializeStatusBarPremium()
    {
        var close=new UiCommand(()=>_ = CloseCurrentDocumentAsync(),CanCloseCurrentDocument);
        UiCommands.Register("file.closeDocument",close,WindowUx.Text("StatusBar.CloseDocument"),"Fichier");
        WorkspaceStatusBar.FindControl<Button>("CloseDocumentButton")!.Command=close;
        DockShell.SetHiddenSides((Application.Current as App)?.HiddenDockSides ?? Array.Empty<DockSide>());
        foreach(var (side,name,key) in new[]{(DockSide.Left,"LeftPanelsButton","StatusBar.LeftPanels"),(DockSide.Bottom,"BottomPanelsButton","StatusBar.BottomPanels"),(DockSide.Right,"RightPanelsButton","StatusBar.RightPanels")})
        {
            var command=new UiCommand(()=>DockShell.ToggleSide(side),()=>DockShell.CanToggleSide(side)&&!OperationPaletteDecisionPending);
            UiCommands.Register("workspace.side."+side.ToString().ToLowerInvariant(),command,WindowUx.Text(key),"Vue",()=>DockShell.IsSidePresented(side));
            WorkspaceStatusBar.FindControl<Button>(name)!.Command=command;
        }
        var zoom=new UiCommand(ShowZoomPalette,()=>!OperationPaletteDecisionPending);
        UiCommands.Register("view.zoom.settings",zoom,WindowUx.Text("StatusBar.ZoomSettings"),"Vue");
        UiCommands.Register("view.zoom.100",new UiCommand(()=>CanvasViewport.SetZoomPercentage(100)),WindowUx.Text("StatusBar.Zoom100"),"Vue");
        UiCommands.Register("view.zoom.page",new UiCommand(()=>{if(_viewModel is{} model)CanvasViewport.FitWorldBounds(model.Document.PageBounds);},()=>_viewModel!=null),WindowUx.Text("StatusBar.FitPage"),"Vue");
        UiCommands.Register("view.zoom.selection",new UiCommand(()=>{if(ZoomSelectionBounds() is{} bounds)CanvasViewport.FitWorldBounds(bounds);},()=>ZoomSelectionBounds()!=null),WindowUx.Text("StatusBar.FitSelection"),"Vue");
        AttachZoomFlyout();
        DockShell.LayoutChanged+=()=>{
            if(_freeWorkshopLayout==null && _workshops.Active==this)
                (Application.Current as App)?.SetHiddenDockSides(DockShell.HiddenSides);
            RefreshStatusBarPremium();
        };
        DockShell.SizeChanged+=(_,_)=>RefreshStatusBarPremium();
        App.LanguageChanged+=RefreshStatusBarPremium;
        Closed+=(_,_)=>{App.LanguageChanged-=RefreshStatusBarPremium;_zoomFlyout?.Hide();};
        RefreshStatusBarPremium();
    }
    private ShapeBounds? ZoomSelectionBounds()
    {
        var shapes=_selectionService.GetSelectedShapes().Where(s=>s.IsVisible).ToArray();
        if(shapes.Length==0)return null;
        var bounds=CanvasViewportControl.SelectionBounds(shapes);
        return double.IsFinite(bounds.Width+ bounds.Height+bounds.MinX+bounds.MinY)&&bounds.Width>=0&&bounds.Height>=0&&bounds.Width+bounds.Height>0?bounds:null;
    }
    private void RefreshStatusBarPremium()
    {
        if(UiCommands.FindCommand("file.closeDocument") is not UiCommand close)return;
        close.RaiseCanExecuteChanged();
        foreach(var (side,name) in new[]{(DockSide.Left,"LeftPanelsButton"),(DockSide.Bottom,"BottomPanelsButton"),(DockSide.Right,"RightPanelsButton")})
        {
            var button=WorkspaceStatusBar.FindControl<Button>(name)!;var shown=DockShell.IsSidePresented(side);
            button.Classes.Set("selected",shown);AutomationProperties.SetHelpText(button,WindowUx.Text(shown?"StatusBar.Shown":"StatusBar.Hidden"));
            (button.Command as UiCommand)?.RaiseCanExecuteChanged();
        }
        foreach(var id in new[]{"view.zoom.settings","view.zoom.100","view.zoom.page","view.zoom.selection"})(UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
        WorkspaceStatusBar.FindControl<Button>("ZoomSettingsButton")!.IsEnabled=!OperationPaletteDecisionPending;
        if(OperationPaletteDecisionPending)_zoomFlyout?.Hide();
        _zoomPalette?.Refresh();
    }
    private void ShowZoomPalette()
    {
        if(_zoomFlyout==null)return;
        if(_zoomFlyout.IsOpen)_zoomFlyout.Hide();
        else _zoomFlyout.ShowAt(WorkspaceStatusBar.FindControl<Button>("ZoomSettingsButton")!);
    }
    private void AttachZoomFlyout()
    {
        var button=WorkspaceStatusBar.FindControl<Button>("ZoomSettingsButton")!;
        var panel=new ZoomPaletteControl(CanvasViewport);
        panel.Page.Command=UiCommands.FindCommand("view.zoom.page");panel.Selection.Command=UiCommands.FindCommand("view.zoom.selection");
        var flyout=new Flyout{Content=panel,Placement=PlacementMode.TopEdgeAlignedRight,
            PlacementConstraintAdjustment=PopupPositionerConstraintAdjustment.SlideX|PopupPositionerConstraintAdjustment.SlideY|
                PopupPositionerConstraintAdjustment.FlipY|PopupPositionerConstraintAdjustment.ResizeX|PopupPositionerConstraintAdjustment.ResizeY,
            OverlayDismissEventPassThrough=true,OverlayInputPassThroughElement=CanvasViewport};
        void UpdateAnchor()
        {
            if(!flyout.IsOpen||button.TranslatePoint(default,this) is not{} at)return;
            // Avalonia 12.1.1 only tracks target-local Bounds. A parent group can
            // move while those bounds stay identical: anchor in owner coordinates.
            flyout.Popup.PlacementTarget=this;
            flyout.Popup.PlacementRect=new Rect(at,button.Bounds.Size);
        }
        button.LayoutUpdated+=(_,_)=>UpdateAnchor();
        flyout.Opened+=(_,_)=>{UpdateAnchor();panel.Refresh();panel.Percentage.FindControl<TextBox>("ValueEditor")!.Focus();};
        flyout.Closed+=(_,_)=>panel.Percentage.StopHold();
        // Let wheel and canvas input retain their normal route. A press there
        // dismisses through the Flyout API, without consuming the canvas gesture.
        CanvasViewport.AddHandler(PointerPressedEvent,(_,_)=>flyout.Hide(),RoutingStrategies.Tunnel);
        _zoomPalette=panel;_zoomFlyout=flyout;button.Flyout=flyout;
    }
}
