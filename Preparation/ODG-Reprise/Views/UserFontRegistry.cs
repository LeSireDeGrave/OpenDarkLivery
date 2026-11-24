// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

public interface IUserFontRegistry
{
    IReadOnlyList<UserFontEntry> Fonts { get; }
    bool TryResolve(string familyName, out FontFamily family);
}

/// <summary>Validation avec le même chargeur de glyphes qu'utilise le rendu Avalonia.</summary>
public sealed class AvaloniaUserFontInspector : IUserFontInspector
{
    public bool TryInspect(string path, out string familyName, out string diagnostic)
    {
        familyName = ""; diagnostic = "Avalonia ne reconnaît aucune face utilisable.";
        try
        {
            using var stream = File.OpenRead(path);
            var probe = new ProbeFontCollection();
            if (!probe.TryLoad(stream, out var glyph) || string.IsNullOrWhiteSpace(glyph?.FamilyName)) return false;
            familyName = glyph.FamilyName;
            diagnostic = "";
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { diagnostic = exception.Message; return false; }
    }

    private sealed class ProbeFontCollection : FontCollectionBase
    {
        public override Uri Key { get; } = new("fonts:OpenDarkLivery.CandidateProbe", UriKind.Absolute);
        public bool TryLoad(Stream stream, out GlyphTypeface? glyph) => TryAddGlyphTypeface(stream, out glyph);
    }
}

/// <summary>Adaptateur à chaud entre la bibliothèque persistante et FontManager.</summary>
public sealed class UserFontRegistry : IUserFontRegistry, IDisposable
{
    public static readonly Uri CollectionKey = new("fonts:OpenDarkLivery.CandidateUser", UriKind.Absolute);
    private readonly UserFontLibraryService _library;
    private UserDirectoryFontCollection? _collection;

    public UserFontRegistry(UserFontLibraryService library)
    {
        _library = library;
        _library.Changed += OnLibraryChanged;
        Reload();
    }

    public IReadOnlyList<UserFontEntry> Fonts => _library.Fonts;

    public bool TryResolve(string familyName, out FontFamily family)
    {
        var entry = _library.Fonts.FirstOrDefault(item =>
            string.Equals(item.FamilyName, familyName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) { family = null!; return false; }
        family = new FontFamily(CollectionKey, entry.FamilyName);
        return true;
    }

    public void Reload()
    {
        FontManager.Current.RemoveFontCollection(CollectionKey);
        _collection = new UserDirectoryFontCollection(CollectionKey, _library.Fonts.Select(_library.PathFor));
        _collection.Load();
        FontManager.Current.AddFontCollection(_collection);
    }

    public void Dispose()
    {
        _library.Changed -= OnLibraryChanged;
        FontManager.Current.RemoveFontCollection(CollectionKey);
    }

    private void OnLibraryChanged(object? sender, EventArgs e) => Reload();

    private sealed class UserDirectoryFontCollection : FontCollectionBase
    {
        private readonly IReadOnlyList<string> _paths;
        public UserDirectoryFontCollection(Uri key, IEnumerable<string> paths)
        { Key = key; _paths = paths.ToArray(); }
        public override Uri Key { get; }
        public void Load()
        {
            foreach (var path in _paths)
            {
                try { using var stream = File.OpenRead(path); TryAddGlyphTypeface(stream, out _); }
                catch (Exception exception) when (exception is not OutOfMemoryException) { }
            }
        }
    }
}
