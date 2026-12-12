// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>Runs existing additive import operations off-document; publishes their additions once.</summary>
internal sealed class PreparedImportBatch : IDisposable
{
    private readonly IDocument _source;
    private readonly ILayer[] _originalLayers;
    private readonly int[] _counts;
    private readonly Document _staging = new();
    private readonly bool _rasterOnly;
    public MainWindowViewModel Model { get; }

    public PreparedImportBatch(IDocument source, bool rasterOnly = false)
    {
        _source = source;
        _rasterOnly = rasterOnly;
        _originalLayers = source.Layers.ToArray();
        _counts = _originalLayers.Select(l => l.Shapes.Count).ToArray();
        _staging.Clear();
        _staging.PageBounds = source.PageBounds;
        _staging.Livery = (source as Document)?.Livery;
        using var hierarchy = new DocumentHierarchyReadScope();
        using var geometry = new PathGeometryCache.ReadScope();
        var mapper = new Core.Persistence.DocumentNodeMapper(sharedRaster: true, captureRasterBytes: false);
        mapper.ReadRasterAssets = mapper.RasterSources;
        foreach (var layer in _originalLayers)
        {
            var copy = new Layer(layer.Name, layer.Color, layer.Id)
            {
                IsVisible = layer.IsVisible, IsLocked = layer.IsLocked,
            };
            foreach (var shape in layer.Shapes) copy.AddShape(mapper.FromData(mapper.ToData(shape)));
            _staging.AddLayer(copy);
        }
        _staging.ActiveLayerId = source.ActiveLayerId;
        Model = new MainWindowViewModel(_staging);
    }

    public void Commit(string label, Func<IDisposable> beginUpdate)
    {
        // Persistence applies the same cumulative native limits as normal CAD import.
        if (_rasterOnly) _staging.ValidateImageImport();
        else _staging.ValidateDxfImport();
        var additions = _originalLayers.Select((layer, i) =>
            (Layer: layer, Shapes: _staging.Layers.Single(l => l.Id == layer.Id).Shapes.Skip(_counts[i]).ToArray())).ToArray();
        var layers = _staging.Layers.Where(l => !_originalLayers.Any(o => o.Id == l.Id)).ToArray();
        var oldPage = _source.PageBounds;
        var page = _staging.PageBounds;
        var oldActive = _source.ActiveLayerId;
        var active = _staging.ActiveLayerId;
        if (layers.Length == 0 && additions.All(a => a.Shapes.Length == 0)) return;
        _staging.Clear(); // release subscriptions before transferring imported layers
        void Add()
        {
            using var update = beginUpdate();
            foreach (var item in additions) foreach (var shape in item.Shapes) item.Layer.AddShape(shape);
            foreach (var layer in layers) _source.AddLayer(layer);
            _source.PageBounds = page;
            _source.ActiveLayerId = active;
        }
        void Remove()
        {
            using var update = beginUpdate();
            foreach (var layer in layers.Reverse()) _source.RemoveLayer(layer);
            foreach (var item in additions) foreach (var shape in item.Shapes) item.Layer.RemoveShape(shape);
            _source.PageBounds = oldPage;
            _source.ActiveLayerId = oldActive;
        }
        using var update = beginUpdate();
        Add();
        _source.History.Record(new UndoableAction(label, Remove, Add));
    }

    public void Dispose() => _staging.Clear();
}
