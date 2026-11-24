// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly ContentControl _workDockSlot = new() { Name = "WorkDockSlot", HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
    private readonly Dictionary<DockSide, string> _workPreviousTabs = new();
    private OperationWorkPanel? _workPanel;
    private Window? _workWindow;
    private Action? _workCancel;
    private string _workWindowName = "OperationWorkWindow", _workTitle = "";
    private bool _workChanging;
    private bool HasWorkOperation => _workPanel?.Body.Content != null;

    private void InitializeWorkPanel()
    {
        var left = new UiCommand(() => DockWorkPanel(DockSide.Left), () => HasWorkOperation && !OperationPaletteDecisionPending && (_workWindow != null || WorkDockSide != DockSide.Left));
        var right = new UiCommand(() => DockWorkPanel(DockSide.Right), () => HasWorkOperation && !OperationPaletteDecisionPending && (_workWindow != null || WorkDockSide != DockSide.Right));
        var detach = new UiCommand(FloatWorkPanel, () => HasWorkOperation && _workWindow == null && !OperationPaletteDecisionPending);
        UiCommands.Register("work.dock.left", left, WindowUx.Text("Work.DockLeft"), "Vue");
        UiCommands.Register("work.dock.right", right, WindowUx.Text("Work.DockRight"), "Vue");
        UiCommands.Register("work.detach", detach, WindowUx.Text("Work.Detach"), "Vue");
        UiCommands.Register("work.show", new UiCommand(RevealWorkPanel, () => HasWorkOperation && !OperationPaletteDecisionPending), WindowUx.Text("Work.Title"), "Vue");
        _workPanel = new(left, right, detach);
        DockShell.AddPanel("work", WindowUx.Text("Work.Title"), _workDockSlot);
        DockShell.ShowPanel("work", false); // Saved presentation is a preference, never a restored operation.
        WorkspaceStatusBar.FindControl<Button>("WorkActiveButton")!.Command = UiCommands.FindCommand("work.show");
        DockShell.LayoutChanged += RefreshWorkPanel;
        DockShell.PanelMoving += (id, from, to) =>
        {
            if (id != "work" || _workChanging) return;
            RememberPreviousTab(to);
            if (DockShell.Layout.Active.GetValueOrDefault(from) == "work" && _workPreviousTabs.TryGetValue(from, out var previous))
                DockShell.Layout.Active[from] = previous;
        };
        DockShell.SizeChanged += (_, _) => RefreshWorkPanel();
        Closed += (_, _) => CloseWorkPanel();
        RefreshWorkPanel();
    }

    private DockSide WorkDockSide => DockShell.Layout.Panels.Single(p => p.Id == "work").Dock;
    private void ShowWorkPanel(Control content, string title, string floatingName, Action cancel)
    {
        if (HasWorkOperation) throw new InvalidOperationException("Une opération de travail est déjà active.");
        _workTitle = title; _workWindowName = floatingName; _workCancel = cancel;
        _workPreviousTabs.Clear(); _workPanel!.Body.Content = content;
        if (DockShell.Layout.WorkPanelFloating) FloatWorkPanel(); else DockWorkPanel(WorkDockSide);
    }

    private void RememberPreviousTab(DockSide side)
    {
        if (DockShell.Layout.Active.TryGetValue(side, out var id) && id != "work") _workPreviousTabs[side] = id;
    }
    private void HideDockedWork()
    {
        var side = WorkDockSide;
        var restore = DockShell.Layout.Active.GetValueOrDefault(side) == "work";
        _workDockSlot.Content = null;
        DockShell.ShowPanel("work", false);
        if (restore && _workPreviousTabs.TryGetValue(side, out var id) &&
            DockShell.Layout.Panels.Any(p => p.Id == id && p.Visible && p.Dock == side)) DockShell.ShowPanel(id);
    }
    private void HideFloatingWork()
    {
        if (_workWindow is not { } window) return;
        _workWindow = null; window.Content = null; _operationPaletteWindows.Remove(window);
        if (window.IsVisible) window.Close();
    }
    private void DockWorkPanel(DockSide side)
    {
        if (!HasWorkOperation || side == DockSide.Bottom) return;
        _workChanging = true;
        try
        {
            HideFloatingWork(); HideDockedWork(); RememberPreviousTab(side);
            DockShell.Layout.WorkPanelFloating = false;
            DockShell.SetPanelAvailable("work", true);
            _workDockSlot.Content = _workPanel;
            DockShell.MovePanel("work", side);
        }
        finally { _workChanging = false; RefreshWorkPanel(); }
    }
    private void FloatWorkPanel()
    {
        if (!HasWorkOperation || _workWindow != null) return;
        _workChanging = true;
        try
        {
            HideDockedWork(); DockShell.SetPanelAvailable("work", false);
            DockShell.Layout.WorkPanelFloating = true; UpdateLayout();
            DockShell.Layout.OperationPalettes.TryGetValue("WorkPanel", out var saved);
            var selection = WorkSelectionScreenBounds();
            var window = new Window { Name = _workWindowName, Title = _workTitle, Content = _workPanel,
                Width = 520, Height = 720, MinWidth = 240, MinHeight = 200,
                SizeToContent = SizeToContent.Manual, CanResize = true, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            WindowUx.Prepare(window, constrainChoices: false);
            WindowUx.FitToWorkArea(window, this, saved, selection, new Size(520, 720));
            bool opening = true;
            window.Opened += (_, _) =>
            {
                WindowUx.FitToWorkArea(window, this, saved, selection, new Size(520, 720)); opening = false;
            };
            void Remember()
            {
                if (opening || _workChanging || !window.IsVisible || window.WindowState != WindowState.Normal) return;
                var screen = window.Screens.ScreenFromWindow(window);
                var area = screen?.WorkingArea;
                DockShell.Layout.OperationPalettes["WorkPanel"] = new(window.Position.X, window.Position.Y, window.ClientSize.Width, window.ClientSize.Height,
                    area is { } a ? new PaletteScreen(a.X, a.Y, a.Width, a.Height, screen!.Scaling) : null);
                _layoutSaveTimer.Stop(); _layoutSaveTimer.Start();
            }
            window.PositionChanged += (_, _) => Remember(); window.SizeChanged += (_, _) => Remember();
            window.KeyDown += (_, e) => { if (e.Key == Key.Escape && !OperationPaletteDecisionPending) { _workCancel?.Invoke(); e.Handled = true; } };
            window.Closing += (_, e) =>
            {
                if (_workChanging || !ReferenceEquals(_workWindow, window) || e.CloseReason == WindowCloseReason.OwnerWindowClosing) return;
                e.Cancel = true;
                if (OperationPaletteDecisionPending) { OwnedWindows.Last(w => w.IsDialog).Activate(); return; }
                Dispatcher.UIThread.Post(() => _workCancel?.Invoke());
            };
            _workWindow = window; _operationPaletteWindows.Add(window); window.Show(this);
        }
        finally { _workChanging = false; RefreshWorkPanel(); }
        _layoutSaveTimer.Stop(); _layoutSaveTimer.Start();
    }
    private PixelRect? WorkSelectionScreenBounds()
    {
        var shapes = _selectionService.GetSelectedShapes().Where(s => s.IsVisible).ToArray();
        if (shapes.Length == 0) return null;
        var bounds = shapes.Select(s => s.GetWorldBounds()).ToArray();
        var a = CanvasViewport.InteractionSurface.PointToScreen(CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY))));
        var b = CanvasViewport.InteractionSurface.PointToScreen(CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY))));
        var visible = new PixelRect(CanvasViewport.InteractionSurface.PointToScreen(default),
            PixelSize.FromSize(CanvasViewport.InteractionSurface.Bounds.Size, RenderScaling));
        var target = new PixelRect(new PixelPoint(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y)), new PixelSize(Math.Max(1,Math.Abs(b.X-a.X)),Math.Max(1,Math.Abs(b.Y-a.Y)))).Intersect(visible);
        return target.Width > 0 && target.Height > 0 ? target : null;
    }
    private void RevealWorkPanel()
    {
        if (!HasWorkOperation) return;
        if (_workWindow != null) _workWindow.Activate();
        else { RememberPreviousTab(WorkDockSide); DockShell.ShowPanel("work"); }
    }
    private void RefreshWorkPanel()
    {
        if (_workPanel == null || _workChanging) return;
        _workPanel.IsEnabled = !OperationPaletteDecisionPending;
        var button = WorkspaceStatusBar.FindControl<Button>("WorkActiveButton")!;
        button.IsVisible = HasWorkOperation;
        var visible = _workWindow?.IsVisible == true || DockShell.IsPanelPresented("work");
        button.Classes.Set("selected", visible);
        ToolTip.SetTip(button, visible ? _workTitle : WindowUx.Text("Work.Hidden") + " — " + _workTitle);
        foreach (var id in new[] { "work.show", "work.dock.left", "work.dock.right", "work.detach" })
            (UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
        UiCommands.CreateSymmetry.RaiseCanExecuteChanged(); UiCommands.EditSymmetry.RaiseCanExecuteChanged();
    }
    private void CloseWorkPanel()
    {
        if (_workPanel == null || !HasWorkOperation) return;
        _workChanging = true;
        try { HideFloatingWork(); HideDockedWork(); _workPanel.Body.Content = null; _workCancel = null; DockShell.SetPanelAvailable("work", false); }
        finally { _workChanging = false; RefreshWorkPanel(); }
        if (!IsVisible) _workspaceLayoutStore?.Save(DockShell.Layout);
    }
}
