// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Per-calculation counters. No pixels, document references or global state are retained.</summary>
internal sealed class VectorizationMetrics
{
    internal int Width, Height, VisiblePixels, ForegroundPixels, PaletteColors, QuantizationBins;
    internal int SourceWidth,SourceHeight,WorkPercent=100,FilteredPixelVisits,DetectedComponents,GroupingUnions;
    internal bool GroupingWorkLimited;
    internal long GroupingSortComparisons;
    internal double GroupingMaximumColorDistance;
    internal int ReassignedColorBins,EffectiveColors;
    internal bool AlphaAwareQuantization;
    internal double QuantizationMeanSquaredBefore,QuantizationMeanSquaredAfter;
    internal int Components, RetainedRegions, RemovedRegions, RemovedPixels;
    internal int SmallRegions;
    internal long RawEdges;
    internal int GraphEdges, Contours, ExactVertices, SimplifiedVertices, Nodes;
    internal int CubicSegments;
    internal int TopologyValidationPasses,TopologyRestoredChains;
    internal string? SimplificationRejection;
    internal int MinimumLuminance = 255, MaximumLuminance;
    internal string Stage = "pixels";
    internal List<(string Stage, double Milliseconds)> Stages = new();
    internal Action<string>? StageChanged;
    private Stopwatch _clock = Stopwatch.StartNew();
    internal VectorizationMetrics ReuseAnalysis()
    {
        var copy=(VectorizationMetrics)MemberwiseClone();
        copy.Stages=new();copy._clock=Stopwatch.StartNew();copy.Stage="analysis cache";
        return copy;
    }
    internal void Next(string stage)
    {
        Stages.Add((Stage, _clock.Elapsed.TotalMilliseconds));
        _clock.Restart(); Stage = stage;
        StageChanged?.Invoke(stage);
    }
    internal VectorizationMetrics Finish()
    {
        Stages.Add((Stage, _clock.Elapsed.TotalMilliseconds));_clock.Stop();return this;
    }
    public override string ToString() =>
        $"source={SourceWidth}×{SourceHeight}; work={Width}×{Height}/{WorkPercent}%; filteredVisits={FilteredPixelVisits}; detected={DetectedComponents}; unions={GroupingUnions}; groupingColorError={GroupingMaximumColorDistance:F2}; groupingLimited={GroupingWorkLimited}; visible={VisiblePixels}; foreground={ForegroundPixels}; bins={QuantizationBins}; palette={PaletteColors}; effective={EffectiveColors}; alphaAware={AlphaAwareQuantization}; remappedBins={ReassignedColorBins}; colorMSE={QuantizationMeanSquaredBefore:F2}/{QuantizationMeanSquaredAfter:F2}; " +
        $"components={Components}; retained={RetainedRegions}; small={SmallRegions}; removed={RemovedRegions}/{RemovedPixels}px; " +
        $"rawEdges={RawEdges}; graphEdges={GraphEdges}; contours={Contours}; exact={ExactVertices}; " +
        $"simplified={SimplifiedVertices}; nodes={Nodes}; cubics={CubicSegments}; veto={SimplificationRejection ?? "none"}; topologyPasses={TopologyValidationPasses}; restoredChains={TopologyRestoredChains}; stage={Stage}";
}
