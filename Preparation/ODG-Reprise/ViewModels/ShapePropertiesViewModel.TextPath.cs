// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private Func<IDocument>? _textPathDocument;
    private Action<IReadOnlyList<IShape>>? _textPathSelect;
    private Action? _beforeTextPathChange;
    public UiCommand? PlaceTextOnPathCommand { get; private set; }
    public UiCommand? RemoveTextFromPathCommand { get; private set; }
    public UiCommand? ReverseTextOnPathCommand { get; private set; }
    public bool ShowsTextPathCommands => ShowsText || _selectionService.GetSelectedShapes().Count == 2 &&
        System.Linq.Enumerable.Any(_selectionService.GetSelectedShapes(), s => s is ITextShape);
    public bool HasTextPath => GetSelectedShape() is ITextShape { PathBinding: not null };
    public bool HasClosedTextPath => GetSelectedShape() is TextShape text &&
        text.TryResolvePathGeometry(out var path) && path.IsClosed;
    public bool TextPathOverflows => GetSelectedShape() is TextShape { PathVisualState.Overflows: true };
    public bool TextPathMissingSupport => GetSelectedShape() is TextShape { PathBinding: not null } text &&
        !text.TryResolvePathGeometry(out _);
    public bool TextPathMultiline => GetSelectedShape() is TextShape { PathBinding: not null } text && TextPathService.HasLineBreak(text.Content);
    public string TextPathPosition
    {
        get => Format((GetSelectedShape() as ITextShape)?.PathBinding?.PositionMm);
        set { if (double.TryParse(value, NumberStyles.Float, _culture, out var number) && double.IsFinite(number))
            ChangeTextPath(b => b with { PositionMm = number }, "Déplacement sur le chemin"); }
    }
    public string TextPathOffset
    {
        get => Format((GetSelectedShape() as ITextShape)?.PathBinding?.OffsetMm);
        set { if (double.TryParse(value, NumberStyles.Float, _culture, out var number) && double.IsFinite(number))
            ChangeTextPath(b => b with { OffsetMm = number }, "Décalage du texte sur chemin"); }
    }
    public int TextPathAlignmentIndex
    {
        get => (int)((GetSelectedShape() as ITextShape)?.PathBinding?.Alignment ?? TextPathAlignment.Start);
        set { if (value is >= 0 and <= 2) ChangeTextPath(b => b with { Alignment = (TextPathAlignment)value }, "Alignement du texte sur chemin"); }
    }
    public int TextPathSideIndex
    {
        get => (int)((GetSelectedShape() as ITextShape)?.PathBinding?.Side ?? TextPathSide.Outside);
        set { if (value is >= 0 and <= 1) ChangeTextPath(b => b with { Side = (TextPathSide)value }, "Côté du texte sur chemin"); }
    }
    internal void ConfigureTextPath(Func<IDocument> document, UiCommand place, UiCommand remove, UiCommand reverse,
        Action<IReadOnlyList<IShape>> select, Action? beforeChange = null)
    {
        _textPathDocument = document; _textPathSelect = select;
        _beforeTextPathChange = beforeChange;
        PlaceTextOnPathCommand = place; RemoveTextFromPathCommand = remove; ReverseTextOnPathCommand = reverse;
        NotifyTextPathProperties();
    }
    private void ChangeTextPath(Func<TextPathBinding, TextPathBinding> update, string history)
    {
        if (_textPathDocument == null || GetSelectedShape() is not ITextShape text) return;
        if (text.PathBinding is not { } current || update(current) == current) return;
        _beforeTextPathChange?.Invoke();
        TextPathService.Change(_textPathDocument(), text, update, history, _textPathSelect, coalesce: true);
        _shapeChanged?.Invoke(text); NotifyTextPathProperties();
    }
    internal void NotifyTextPathProperties()
    {
        foreach (var property in new[] { nameof(PlaceTextOnPathCommand), nameof(RemoveTextFromPathCommand), nameof(ReverseTextOnPathCommand),
                     nameof(ShowsTextPathCommands), nameof(HasTextPath), nameof(HasClosedTextPath), nameof(TextPathPosition), nameof(TextPathOffset),
                     nameof(TextPathAlignmentIndex), nameof(TextPathSideIndex), nameof(TextPathOverflows), nameof(TextPathMissingSupport), nameof(TextPathMultiline) })
            RaisePropertyChanged(property);
    }
}
