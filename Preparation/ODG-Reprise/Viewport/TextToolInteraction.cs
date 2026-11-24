// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>État UI commun et déterministe de l'outil/édition Texte.</summary>
public sealed class TextToolInteraction
{
    public bool IsCreationActive { get; private set; }
    public ITextShape? EditedText { get; private set; }

    public void ActivateCreation()
    {
        EditedText = null;
        IsCreationActive = true;
    }

    public void CompleteCreation(ITextShape text)
    {
        EditedText = text ?? throw new ArgumentNullException(nameof(text));
        IsCreationActive = false;
    }

    public void BeginEditing(ITextShape text)
    {
        EditedText = text ?? throw new ArgumentNullException(nameof(text));
        IsCreationActive = false;
    }

    public bool ApplyContent(string content)
    {
        if (EditedText == null) return false;
        if (string.Equals(EditedText.Content, content, StringComparison.Ordinal)) return false;
        EditedText.Content = content;
        return true;
    }

    public bool ExitForCanvasTarget(IShape? target)
    {
        if (EditedText == null || ReferenceEquals(EditedText, target))
            return false;
        EditedText = null;
        return true;
    }

    public bool Escape()
    {
        if (!IsCreationActive && EditedText == null)
            return false;
        IsCreationActive = false;
        EditedText = null;
        return true;
    }

    public void Reset()
    {
        IsCreationActive = false;
        EditedText = null;
    }
}
