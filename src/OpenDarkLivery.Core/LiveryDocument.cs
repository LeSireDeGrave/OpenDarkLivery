// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Immutable;

namespace OpenDarkLivery.Core;

public enum ItemKind { Rectangle, Ellipse, Text, Image }
public sealed record ImageAsset(ImmutableArray<byte> Bytes, int PixelWidth, int PixelHeight);
public sealed record LiveryItem(Guid Id, ItemKind Kind, double Width, double Height,
    DocumentAffine Transform, string Text = "", ImageAsset? Image = null, ItemAppearance? Appearance = null)
{
    public ItemAppearance VisualStyle => Appearance ?? ItemAppearance.For(Kind);
    public bool Contains(Point world)
    {
        var p = Transform.Inverse().Apply(world);
        if (Kind == ItemKind.Ellipse)
            return Math.Pow((p.X - Width / 2) / (Width / 2), 2) + Math.Pow((p.Y - Height / 2) / (Height / 2), 2) <= 1;
        return p.X >= 0 && p.Y >= 0 && p.X <= Width && p.Y <= Height;
    }
    public ShapeBounds Bounds
    {
        get
        {
            var p = new[] { new Point(0, 0), new Point(Width, 0), new Point(Width, Height), new Point(0, Height) }.Select(Transform.Apply).ToArray();
            return new(p.Min(p => p.X), p.Min(p => p.Y), p.Max(p => p.X), p.Max(p => p.Y));
        }
    }
}

public sealed class LiveryDocument
{
    private sealed record State(ImmutableArray<LiveryItem> Items, ImmutableHashSet<Guid> Selection);
    private State _state = new([], []);
    private readonly HashSet<ImageAsset> _retainedImages = [];
    private long _retainedImageBytes, _retainedImagePixels;
    public IReadOnlyList<LiveryItem> Items => _state.Items;
    public IReadOnlySet<Guid> Selection => _state.Selection;
    public History History { get; } = new();
    public Guid Id { get; private set; } = Guid.NewGuid();
    public double PageWidth { get; private set; } = 800;
    public double PageHeight { get; private set; } = 500;
    public event EventHandler? Changed;
    public LiveryDocument() => History.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    public ProjectSnapshot CaptureSnapshot() => new(Id, PageWidth, PageHeight, _state.Items);
    public static LiveryDocument FromSnapshot(ProjectSnapshot snapshot)
    {
        snapshot.Validate();
        var document = new LiveryDocument { Id = snapshot.Id, PageWidth = snapshot.PageWidth, PageHeight = snapshot.PageHeight };
        document._state = new(snapshot.Items, []);
        foreach (var image in snapshot.Items.Select(i => i.Image).OfType<ImageAsset>().Distinct())
        {
            document._retainedImages.Add(image);
            document._retainedImageBytes += image.Bytes.Length;
            document._retainedImagePixels += (long)image.PixelWidth * image.PixelHeight;
        }
        return document;
    }
    public void Select(IEnumerable<Guid> ids)
    {
        _state = _state with { Selection = ids.Where(id => Items.Any(i => i.Id == id)).ToImmutableHashSet() };
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public LiveryItem Add(ItemKind kind, string text = "OpenDarkLivery", ImageAsset? image = null, double width = 110, double height = 65)
    {
        if (!Enum.IsDefined(kind) || !double.IsFinite(width + height) || width <= 0 || height <= 0 || width > 10000 || height > 10000)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (kind == ItemKind.Image)
        {
            if (image == null || image.Bytes.IsDefaultOrEmpty || image.PixelWidth <= 0 || image.PixelHeight <= 0) throw new ArgumentException("Image vide.");
            if (!_retainedImages.Contains(image))
            {
                var pixels = (long)image.PixelWidth * image.PixelHeight;
                if (_retainedImageBytes + image.Bytes.Length > 64 * 1024 * 1024 || _retainedImagePixels + pixels > 16_000_000)
                    throw new ArgumentException("Budget images de la session atteint (64 Mio / 16 millions de pixels, historique inclus).");
                _retainedImages.Add(image); _retainedImageBytes += image.Bytes.Length; _retainedImagePixels += pixels;
            }
        }
        var item = new LiveryItem(Guid.NewGuid(), kind, width, height,
            DocumentAffine.Translation(50 + Items.Count % 8 * 12, 50 + Items.Count % 8 * 12),
            kind == ItemKind.Text ? text : "", image, ItemAppearance.For(kind));
        Commit("Ajouter", new(_state.Items.Add(item), ImmutableHashSet.Create(item.Id)));
        return item;
    }
    public void TransformSelection(DocumentAffine transform)
    {
        if (Selection.Count == 0 || transform.IsIdentity) return;
        transform.Validate();
        var items = _state.Items.Select(i => Selection.Contains(i.Id) ? i with { Transform = transform * i.Transform } : i).ToImmutableArray();
        foreach (var item in items) item.Transform.Validate();
        Commit("Transformer", _state with { Items = items });
    }
    public void TransformAroundSelection(double degrees, double scale)
    {
        if (Selection.Count == 0) return;
        if (!double.IsFinite(degrees) || !double.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        var b = Items.Where(i => Selection.Contains(i.Id)).Select(i => i.Bounds).ToArray();
        var center = new Point((b.Min(i => i.MinX) + b.Max(i => i.MaxX)) / 2, (b.Min(i => i.MinY) + b.Max(i => i.MaxY)) / 2);
        TransformSelection(DocumentAffine.Around(center, DocumentAffine.Rotation(degrees) * DocumentAffine.Scale(scale, scale)));
    }
    public void DeleteSelection()
    {
        if (Selection.Count > 0) Commit("Supprimer", new(_state.Items.Where(i => !Selection.Contains(i.Id)).ToImmutableArray(), []));
    }
    public void SetText(string text)
    {
        if (text.Length > 10000) throw new ArgumentOutOfRangeException(nameof(text));
        var next = _state.Items.Select(i => Selection.Contains(i.Id) && i.Kind == ItemKind.Text ? i with { Text = text } : i).ToImmutableArray();
        if (!next.SequenceEqual(_state.Items)) Commit("Modifier le texte", _state with { Items = next });
    }
    private void Commit(string label, State next)
    {
        var before = _state;
        History.Push(new UndoableAction(label, () => _state = before, () => _state = next));
    }
}
