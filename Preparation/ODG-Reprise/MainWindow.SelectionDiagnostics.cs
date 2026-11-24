// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    protected override Size MeasureOverride(Size availableSize)
    {
        using var performance = InteractionPerformance.Measure("MainWindow.Measure");
        return base.MeasureOverride(availableSize);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        using var performance = InteractionPerformance.Measure("MainWindow.Arrange");
        return base.ArrangeOverride(finalSize);
    }
}
