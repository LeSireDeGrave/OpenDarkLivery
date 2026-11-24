// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>
/// Keeps inputs intact in narrow inspector panels by moving an input
/// below its label when its original columns cannot accommodate it.
/// The original rows and columns are restored when space becomes available.
/// </summary>
public sealed class PanelInputLayout : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<PanelInputLayout, ScrollViewer, bool>("Enabled");
    public static bool GetEnabled(ScrollViewer panel) => panel.GetValue(EnabledProperty);
    public static void SetEnabled(ScrollViewer panel, bool value) => panel.SetValue(EnabledProperty, value);
    private static readonly ConditionalWeakTable<ScrollViewer, PanelState> Panels = new();

    static PanelInputLayout()
    {
        EnabledProperty.Changed.AddClassHandler<ScrollViewer>((panel, _) =>
        {
            var state = Panels.GetValue(panel, p => new PanelState(p));
            state.UpdateSubscription();
        });
    }

    private sealed class PanelState
    {
        private readonly ScrollViewer _panel;
        private readonly Dictionary<Grid, InputRows> _rows = new();
        public PanelState(ScrollViewer panel)
        {
            _panel = panel;
            panel.AttachedToVisualTree += (_, _) => UpdateSubscription();
            panel.DetachedFromVisualTree += (_, _) => panel.LayoutUpdated -= Update;
        }
        public void UpdateSubscription()
        {
            _panel.LayoutUpdated -= Update;
            if (GetEnabled(_panel) && _panel.IsAttachedToVisualTree())
                _panel.LayoutUpdated += Update;
        }
        private void Update(object? sender, EventArgs args)
        {
            foreach (var grid in _panel.GetVisualDescendants().OfType<Grid>()
                         .Where(g => g.IsEffectivelyVisible && g.Children.Any(IsInput)
                             && !g.GetVisualAncestors().OfType<NumericStepperControl>().Any()))
            {
                if (!_rows.TryGetValue(grid, out var rows))
                    _rows.Add(grid, rows = new InputRows(grid));
                var parentWidth = (grid.Parent as Control)?.Bounds.Width ?? grid.Bounds.Width;
                rows.Update(Math.Min(grid.Bounds.Width, parentWidth - grid.Margin.Left - grid.Margin.Right));
            }
        }
    }

    private static bool IsInput(Control control) => control is NumericStepperControl or TextBox;

    internal sealed class InputRows
    {
        private sealed record Placement(Control Control, int Row, int Column, int Span,
            double MaxWidth, HorizontalAlignment Alignment, Thickness Margin);
        private readonly Grid _grid;
        private readonly RowDefinitions _originalRows;
        private readonly Placement[] _children;
        private double _availableWidth;
        private int[] _wrappedRows = Array.Empty<int>();
        public InputRows(Grid grid)
        {
            _grid = grid;
            _originalRows = grid.RowDefinitions;
            _children = grid.Children.Select(c => new Placement(c, Grid.GetRow(c), Grid.GetColumn(c), Grid.GetColumnSpan(c),
                c.MaxWidth, c.HorizontalAlignment, c.Margin)).ToArray();
            // Long values may use the row's available width rather than the
            // stepper's usual toolbar-sized cap. Buttons and units retain their size.
            foreach (var input in grid.Children.OfType<NumericStepperControl>())
                input.SetCurrentValue(Control.MaxWidthProperty, double.PositiveInfinity);
        }

        public void Update(double availableWidth)
        {
            if (availableWidth <= 0 || _grid.ColumnDefinitions.Count == 0) return;
            _availableWidth = availableWidth;
            var wrapped = _children.Where(p => IsInput(p.Control) && p.Control.IsVisible)
                .Where(p => AvailableWidth(p) + 0.001 < MinimumWidth(p.Control))
                .Select(p => p.Row).Distinct().Order().ToArray();
            if (_wrappedRows.SequenceEqual(wrapped)) return;
            _wrappedRows = wrapped;

            if (wrapped.Length == 0) _grid.RowDefinitions = _originalRows;
            else
            {
                var rows = new RowDefinitions();
                var count = Math.Max(_originalRows.Count, _children.Max(p => p.Row) + 1);
                for (var row = 0; row < count; row++)
                {
                    var original = row < _originalRows.Count ? _originalRows[row] : null;
                    rows.Add(new RowDefinition(original?.Height ?? GridLength.Auto)
                    {
                        MinHeight = original?.MinHeight ?? 0,
                        MaxHeight = original?.MaxHeight ?? double.PositiveInfinity
                    });
                    if (wrapped.Contains(row)) rows.Add(new RowDefinition(GridLength.Auto));
                }
                _grid.RowDefinitions = rows;
            }
            foreach (var child in _children)
            {
                var below = IsInput(child.Control) && wrapped.Contains(child.Row);
                Grid.SetRow(child.Control, child.Row + wrapped.Count(r => r < child.Row) + (below ? 1 : 0));
                Grid.SetColumn(child.Control, below ? 0 : child.Column);
                Grid.SetColumnSpan(child.Control, below ? _grid.ColumnDefinitions.Count : child.Span);
                if (IsInput(child.Control))
                {
                    child.Control.SetCurrentValue(Control.MaxWidthProperty,
                        below || child.Control is NumericStepperControl ? double.PositiveInfinity : child.MaxWidth);
                    child.Control.SetCurrentValue(Control.HorizontalAlignmentProperty, below ? HorizontalAlignment.Stretch : child.Alignment);
                    child.Control.SetCurrentValue(Control.MarginProperty, below
                        ? new Thickness(child.Margin.Left, child.Margin.Top + 4, child.Margin.Right, child.Margin.Bottom)
                        : child.Margin);
                }
            }
        }

        // A star column can itself overflow when a child's MinWidth is larger
        // than its budget. Subtract the other columns from the parent's budget
        // instead of trusting the overflowing column's ActualWidth.
        private double AvailableWidth(Placement placement) => _availableWidth
            - _grid.ColumnDefinitions.Where((_, i) => i < placement.Column || i >= placement.Column + placement.Span).Sum(c => c.ActualWidth)
            - _grid.ColumnSpacing * (_grid.ColumnDefinitions.Count - placement.Span);

        private static double MinimumWidth(Control control)
        {
            if (control is not NumericStepperControl input)
                return control.MinWidth + control.Margin.Left + control.Margin.Right;
            var editor = input.FindControl<TextBox>("ValueEditor")!;
            var minus = input.FindControl<Button>("DecrementButton")!;
            var plus = input.FindControl<Button>("IncrementButton")!;
            var unit = input.FindControl<TextBlock>("UnitLabel")!;
            return editor.MinWidth + editor.Margin.Left + editor.Margin.Right + minus.MinWidth + plus.MinWidth
                + Math.Max(unit.MinWidth + unit.Margin.Left + unit.Margin.Right, unit.DesiredSize.Width)
                + input.Margin.Left + input.Margin.Right;
        }
    }
}
