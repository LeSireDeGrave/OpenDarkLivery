// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Opt-in counters; otherwise behaves exactly like Canvas.</summary>
public sealed class DiagnosticCanvas : Canvas
{
    private int _previousCount;
    public DiagnosticCanvas()
    {
        Children.CollectionChanged += (_, e) =>
        {
            if (InteractionPerformance.Enabled)
            {
                var reset = e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset;
                InteractionPerformance.Count($"{Name}.VisualsAdded", reset ? Children.Count : e.NewItems?.Count ?? 0);
                InteractionPerformance.Count($"{Name}.VisualsRemoved", reset ? _previousCount : e.OldItems?.Count ?? 0);
            }
            _previousCount = Children.Count;
        };
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!InteractionPerformance.Enabled) return base.MeasureOverride(availableSize);
        using var measure = InteractionPerformance.Measure(Name + ".Measure");
        return base.MeasureOverride(availableSize);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!InteractionPerformance.Enabled) return base.ArrangeOverride(finalSize);
        using var measure = InteractionPerformance.Measure(Name + ".Arrange");
        return base.ArrangeOverride(finalSize);
    }
}
