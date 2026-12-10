// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private int? _workshopMaximizedPane;
    private Action? _refreshWorkshopViewButtons;
    private Action? _refreshWorkshopTexture;
    private bool _workshopAppliedSideBySide;

    private Control CreateWorkshopViewControls(Button uv, Button mixed, Button showroom)
    {
        var direction = new ComboBox
        {
            ItemsSource = new[] { "Automatique", "Côte à côte", "Superposées" },
            SelectedIndex = !DockShell.Layout.WorkshopSplitManual ? 0 : DockShell.Layout.WorkshopViewsSideBySide ? 1 : 2
        };
        direction.SelectionChanged += (_, _) =>
        {
            if (direction.SelectedIndex < 0) return;
            DockShell.Layout.WorkshopSplitManual = direction.SelectedIndex != 0;
            DockShell.Layout.WorkshopViewsSideBySide = direction.SelectedIndex == 1;
            SaveWorkshopViewPreferences();
            UpdateWorkshopLayout();
            FrameVisibleWorkshopUv();
        };
        var reverse = WorkshopButton("Inverser les vues", () =>
        {
            DockShell.Layout.WorkshopViewsReversed = !DockShell.Layout.WorkshopViewsReversed;
            SaveWorkshopViewPreferences();
            UpdateWorkshopLayout();
            FrameVisibleWorkshopUv();
        });
        var maximizeUv = WorkshopButton("Agrandir les UV", () => Maximize(0));
        var maximize3d = WorkshopButton("Agrandir la 3D", () => Maximize(1));
        var restore = WorkshopButton("Rétablir la vue mixte", () => Maximize(null));
        var inspector = new CheckBox { Content = "Calques et propriétés", IsChecked = _studioInspector?.IsVisible == true };
        inspector.IsCheckedChanged += (_, _) =>
        {
            if (_studioInspector != null) _studioInspector.IsVisible = inspector.IsChecked == true;
            FrameVisibleWorkshopUv();
        };
        _refreshWorkshopViewButtons = () =>
        {
            direction.IsVisible = _workshopLayout == 2;
            reverse.IsVisible = _workshopLayout == 2 && _workshopMaximizedPane == null;
            maximizeUv.IsVisible = maximize3d.IsVisible = _workshopLayout == 2 && _workshopMaximizedPane == null;
            restore.IsVisible = _workshopLayout == 2 && _workshopMaximizedPane != null;
        };
        _refreshWorkshopViewButtons();
        var fitUv = WorkshopButton("Cadrer les UV", () =>
        {
            if (_workshopLayout == 1) SetWorkshopLayout(2);
            if (_workshopMaximizedPane == 1) Maximize(null);
            FrameVisibleWorkshopUv();
        });
        return LiveryRow(uv, mixed, showroom, direction, reverse, maximizeUv, maximize3d, restore, fitUv, inspector);

        void Maximize(int? pane)
        {
            _workshopMaximizedPane = pane;
            UpdateWorkshopLayout();
            FrameVisibleWorkshopUv();
        }
    }

    private void ApplyWorkshopSplit(int mode)
    {
        var grid = _workshopViews!;
        var splitter = _workshopSplitter!;
        var preview = _workshopPreviewHost!;
        var split = mode == 2;
        var horizontal = split && WorkshopSideBySide(WorkspaceGrid.Bounds.Width);
        _workshopAppliedSideBySide = horizontal;
        var reversed = split && DockShell.Layout.WorkshopViewsReversed;
        var share = horizontal ? DockShell.Layout.WorkshopSideBySideShare : DockShell.Layout.WorkshopStackedShare;
        Grid.SetRow(preview, reversed && !horizontal ? 2 : 0);
        Grid.SetColumn(preview, reversed && horizontal ? 2 : 0);
        Grid.SetRow(splitter, horizontal ? 0 : 1);
        Grid.SetColumn(splitter, horizontal ? 1 : 0);
        Grid.SetRow(CanvasViewport, horizontal || reversed ? 0 : 2);
        Grid.SetColumn(CanvasViewport, horizontal && !reversed ? 2 : 0);
        splitter.ResizeDirection = horizontal ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        splitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        splitter.IsVisible = split;
        grid.ColumnDefinitions[0].Width = Star(horizontal ? share : 1);
        grid.ColumnDefinitions[1].Width = new GridLength(horizontal ? 6 : 0);
        grid.ColumnDefinitions[2].Width = Star(horizontal ? 1 - share : 0);
        grid.ColumnDefinitions[0].MinWidth = grid.ColumnDefinitions[2].MinWidth = horizontal ? 88 : 0;
        grid.RowDefinitions[0].Height = Star(horizontal || mode == 1 ? 1 : mode == 0 ? 0 : share);
        grid.RowDefinitions[1].Height = new GridLength(split && !horizontal ? 6 : 0);
        grid.RowDefinitions[2].Height = Star(horizontal || mode == 1 ? 0 : mode == 0 ? 1 : 1 - share);
        grid.RowDefinitions[0].MinHeight = grid.RowDefinitions[2].MinHeight = split && !horizontal ? 72 : 0;
        static GridLength Star(double share) => share > 0 ? new(share, GridUnitType.Star) : new(0);
    }

    private void SaveWorkshopSplit()
    {
        if (_workshopSplitter?.IsVisible != true) return;
        var grid = _workshopViews!;
        var side = _workshopAppliedSideBySide;
        var first = side ? grid.ColumnDefinitions[0].ActualWidth : grid.RowDefinitions[0].ActualHeight;
        var second = side ? grid.ColumnDefinitions[2].ActualWidth : grid.RowDefinitions[2].ActualHeight;
        if (first + second <= 0) return;
        var proportion = Math.Clamp(first / (first + second), .08, .92);
        if (side) DockShell.Layout.WorkshopSideBySideShare = proportion;
        else DockShell.Layout.WorkshopStackedShare = proportion;
        SaveWorkshopViewPreferences();
        FrameVisibleWorkshopUv();
    }

    private bool WorkshopSideBySide(double width) => DockShell.Layout.WorkshopSplitManual
        ? DockShell.Layout.WorkshopViewsSideBySide : (width > 0 ? width : Width) >= 1220;

    private void FrameVisibleWorkshopUv()
    {
        if (CanvasViewport.IsVisible && _viewModel?.Document is Core.Document { Livery: not null } document)
            FitWorkshopPage(document);
    }

    private void SaveWorkshopViewPreferences()
    {
        if (_freeWorkshopLayout is { } saved)
        {
            saved.WorkshopViewsSideBySide = DockShell.Layout.WorkshopViewsSideBySide;
            saved.WorkshopSplitManual = DockShell.Layout.WorkshopSplitManual;
            saved.WorkshopViewsReversed = DockShell.Layout.WorkshopViewsReversed;
            saved.WorkshopSideBySideShare = DockShell.Layout.WorkshopSideBySideShare;
            saved.WorkshopStackedShare = DockShell.Layout.WorkshopStackedShare;
        }
        _layoutSaveTimer.Stop();
        _layoutSaveTimer.Start();
    }
}
