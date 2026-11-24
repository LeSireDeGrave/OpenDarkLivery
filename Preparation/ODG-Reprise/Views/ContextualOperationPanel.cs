// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>A viewport operation panel whose bounds depend on the viewport, never its messages.</summary>
public sealed class ContextualOperationPanel : Border
{
    public const double PanelWidth = 820;
    public const double PanelHeight = 320;
    public static readonly StyledProperty<double> PreferredWidthProperty=AvaloniaProperty.Register<ContextualOperationPanel,double>(nameof(PreferredWidth),PanelWidth);
    public static readonly StyledProperty<double> PreferredHeightProperty=AvaloniaProperty.Register<ContextualOperationPanel,double>(nameof(PreferredHeight),PanelHeight);
    public double PreferredWidth { get=>GetValue(PreferredWidthProperty);set=>SetValue(PreferredWidthProperty,value); }
    public double PreferredHeight { get=>GetValue(PreferredHeightProperty);set=>SetValue(PreferredHeightProperty,value); }
    public bool IsFloating { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (IsFloating) return base.MeasureOverride(availableSize);
        // MeasureCore has already removed the margin. Fit small viewports while
        // keeping both screen coordinates stable during all content changes.
        var height = Math.Min(PreferredHeight, availableSize.Height);
        if (availableSize.Height < 500) height = Math.Min(height, Math.Max(120, availableSize.Height * .55));
        var size = new Size(Math.Min(PreferredWidth, availableSize.Width), height);
        base.MeasureOverride(size);
        return size;
    }
}
