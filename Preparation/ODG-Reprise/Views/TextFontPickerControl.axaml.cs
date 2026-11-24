// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public partial class TextFontPickerControl : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<TextFontChoice>?> ItemsSourceProperty =
        AvaloniaProperty.Register<TextFontPickerControl, IReadOnlyList<TextFontChoice>?>(nameof(ItemsSource));
    public static readonly StyledProperty<TextFontChoice?> SelectedFontProperty =
        AvaloniaProperty.Register<TextFontPickerControl, TextFontChoice?>(nameof(SelectedFont), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string> PreviewTextProperty =
        AvaloniaProperty.Register<TextFontPickerControl,string>(nameof(PreviewText),"AaBbCc 0123");
    public static readonly StyledProperty<bool> PreviewBoldProperty = AvaloniaProperty.Register<TextFontPickerControl,bool>(nameof(PreviewBold));
    public static readonly StyledProperty<bool> PreviewItalicProperty = AvaloniaProperty.Register<TextFontPickerControl,bool>(nameof(PreviewItalic));
    private readonly FontPreviewCache _previews=new();

    private readonly Button _openButton;
    private readonly Flyout _flyout;
    private readonly TextBox _search;
    private readonly ListBox _results;
    private readonly TextBlock _empty;
    private readonly TextBlock _variant;
    private TextFontSearchSession _session = new(Array.Empty<TextFontChoice>());
    private bool _updatingText;
    private bool _isSearchOpen;

    static TextFontPickerControl()
    {
        ItemsSourceProperty.Changed.AddClassHandler<TextFontPickerControl>((control, _) => control.ReplaceSource());
        SelectedFontProperty.Changed.AddClassHandler<TextFontPickerControl>((control, _) => {control.ShowSelection();control.ReplaceSource();});
        PreviewTextProperty.Changed.AddClassHandler<TextFontPickerControl>((control,_)=>control.RefreshPreviews());
        PreviewBoldProperty.Changed.AddClassHandler<TextFontPickerControl>((control,_)=>control.RefreshPreviews());
        PreviewItalicProperty.Changed.AddClassHandler<TextFontPickerControl>((control,_)=>control.RefreshPreviews());
    }

    public TextFontPickerControl()
    {
        AvaloniaXamlLoader.Load(this);
        _openButton = this.FindControl<Button>("OpenButton")!;
        _flyout = (Flyout)_openButton.Flyout!;
        _search = this.FindControl<TextBox>("SearchBox")!;
        _results = this.FindControl<ListBox>("ResultsList")!;
        _empty = this.FindControl<TextBlock>("EmptyMessage")!;
        _variant=this.FindControl<TextBlock>("PreviewVariant")!;
        _results.ItemTemplate=new FuncDataTemplate<TextFontChoice>((choice,_)=>new FontPreviewRow(_previews,()=>new(PreviewText,PreviewBold,PreviewItalic)),supportsRecycling:true);
        _results.ItemsSource = _session.Results;
        ShowSelection(); UpdateResultsState();RefreshPreviews();
    }

    public IReadOnlyList<TextFontChoice>? ItemsSource { get => GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public TextFontChoice? SelectedFont { get => GetValue(SelectedFontProperty); set => SetValue(SelectedFontProperty, value); }
    public IReadOnlyList<TextFontChoice> FilteredResults => _session.Results;
    public bool IsSearchOpen => _isSearchOpen;
    public string PreviewText {get=>GetValue(PreviewTextProperty);set=>SetValue(PreviewTextProperty,value);}
    public bool PreviewBold {get=>GetValue(PreviewBoldProperty);set=>SetValue(PreviewBoldProperty,value);}
    public bool PreviewItalic {get=>GetValue(PreviewItalicProperty);set=>SetValue(PreviewItalicProperty,value);}
    internal FontPreviewCache Previews=>_previews;

    public void OpenSearch() => _flyout.ShowAt(_openButton);

    public void Search(string text)
    { SetSearchText(text); _session.Search(text); SyncActive(); UpdateResultsState(); }

    public void MoveActiveSelection(int delta)
    { _session.MoveActive(delta); SyncActive(); }

    public bool ApplyActiveSelection()
    {
        var choice = _session.CommitActive();
        return choice != null && ApplyChoice(choice);
    }

    public bool ApplyChoice(TextFontChoice choice)
    {
        SetCurrentValue(SelectedFontProperty, _session.Commit(choice));
        CloseSearch();
        return true;
    }

    public void CancelSearch() => CloseSearch();

    private void CloseSearch()
    {
        // Flyout conserve l'ownership exclusif de son contenu. Ne modifier ni le
        // TextBox ni Results pendant que le framework détache son PopupRoot.
        _isSearchOpen = false;
        _flyout.Hide();
    }

    private void ReplaceSource()
    {
        _previews.Clear();
        var source=ItemsSource ?? Array.Empty<TextFontChoice>();
        // Keep an unavailable document family discoverable, without inventing or
        // installing a font. Its preview explicitly identifies the resolver fallback.
        if(SelectedFont is { } selected && !source.Any(c=>string.Equals(c.FamilyName,selected.FamilyName,StringComparison.OrdinalIgnoreCase)))
            source=source.Concat(new[]{selected}).ToArray();
        _session.ReplaceSource(source);
        SyncActive(); UpdateResultsState();
    }

    private void ShowSelection() => _openButton.Content = SelectedFont?.DisplayName ?? "Choisir une police…";
    private void ResetSearch() { SetSearchText(""); _session.Search(""); SyncActive(); UpdateResultsState(); }
    private void SetSearchText(string text) { _updatingText = true; _search.Text = text; _updatingText = false; }
    private void SyncActive()
    {
        _results.SelectedIndex = _session.ActiveIndex;
        if(_isSearchOpen && _session.ActiveIndex>=0)_results.ScrollIntoView(_session.ActiveIndex);
    }
    private void RefreshPreviews()
    {
        if(_results==null || _variant==null)return;
        var key=PreviewBold ? PreviewItalic ? "BoldItalic" : "Bold" : PreviewItalic ? "Italic" : "Regular";
        _variant.Text=this.TryFindResource("FontPreview."+key,out var label) ? label?.ToString() : key;
        foreach(var row in _results.GetRealizedContainers().SelectMany(c=>c.GetVisualDescendants().OfType<FontPreviewRow>()))row.Refresh();
    }
    private void UpdateResultsState() { _results.IsVisible = _session.HasResults; _empty.IsVisible = !_session.HasResults; }

    private void OnFlyoutOpened(object? sender, EventArgs e)
    { SetSearchOpenState(true); _search.Focus(); }
    private void OnFlyoutClosed(object? sender, EventArgs e) => _isSearchOpen = false;
    internal void SetSearchOpenState(bool isOpen)
    { _isSearchOpen = isOpen; if (isOpen) { _previews.Clear();ResetSearch();RefreshPreviews(); } }
    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    { if (!_updatingText) { _session.Search(_search.Text); SyncActive(); UpdateResultsState(); } }
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down) { MoveActiveSelection(1); e.Handled = true; }
        else if (e.Key == Key.Up) { MoveActiveSelection(-1); e.Handled = true; }
        else if (e.Key == Key.Enter) { ApplyActiveSelection(); e.Handled = true; }
        else if (e.Key == Key.Escape) { CancelSearch(); e.Handled = true; }
    }
    private void OnResultPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Scrolling the popup must not apply its previously selected row.
        if(e.Pointer.Type==PointerType.Mouse && e.InitialPressMouseButton!=MouseButton.Left)return;
        if(e.Source is not Control source)return;
        var row=source as ListBoxItem ?? source.FindAncestorOfType<ListBoxItem>();
        if(row?.DataContext is TextFontChoice choice)ApplyChoice(choice);
    }
}
