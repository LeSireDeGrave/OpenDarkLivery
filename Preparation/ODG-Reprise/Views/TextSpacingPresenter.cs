// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media.TextFormatting;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Native caret, hit testing and keyboard navigation share the vector text layout.
/// This presenter is used only by ODG's invisible in-place input backend.</summary>
public sealed class TextSpacingPresenter : TextPresenter
{
    protected override TextLayout CreateTextLayout()
    {
        if(Tag is not ITextShape text || text.WordSpacingEm==0)return base.CreateTextLayout();
        var content=Text ?? "";
        if(!string.IsNullOrEmpty(PreeditText))content=content.Insert(Math.Clamp(CaretIndex,0,content.Length),PreeditText);
        return TextSpacingLayout.Create(text,FontFamily,content);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==Control.TagProperty)InvalidateTextLayout();
    }
}
