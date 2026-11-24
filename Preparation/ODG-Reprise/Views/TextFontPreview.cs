// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal readonly record struct FontPreviewOptions(string Text,bool Bold,bool Italic);
internal sealed record FontPreview(ResolvedTextFont Font,Typeface Typeface,Geometry? Ink,bool IsFallback);

/// <summary>Picker-owned, bounded LRU. No work until a visible row requests an entry.
/// The document's resolver retains ownership of system/private font precedence.</summary>
internal sealed class FontPreviewCache(Func<string,ResolvedTextFont>? resolve=null)
{
    internal const int Capacity=128;
    internal const double FontSize=20;
    private readonly Func<string,ResolvedTextFont> _resolve=resolve ?? TextFontResolver.Resolve;
    private readonly Dictionary<(string,FontPreviewOptions),LinkedListNode<((string,FontPreviewOptions) Key,FontPreview Value)>> _entries=new();
    private readonly LinkedList<((string,FontPreviewOptions) Key,FontPreview Value)> _recent=new();
    internal int Count=>_entries.Count;
    internal void Clear(){_entries.Clear();_recent.Clear();}
    internal bool TryGet(TextFontChoice choice,FontPreviewOptions options,out FontPreview? preview)
    {
        if(_entries.TryGetValue((choice.FamilyName,options),out var existing))
        {_recent.Remove(existing);_recent.AddFirst(existing);preview=existing.Value.Value;return true;}
        preview=null;return false;
    }
    internal FontPreview Get(TextFontChoice choice,FontPreviewOptions options)
    {
        var key=(choice.FamilyName,options);
        if(TryGet(choice,options,out var cached))return cached!;
        FontPreview preview;
        try { preview=Build(_resolve(choice.FamilyName),options); }
        catch(Exception exception) when(exception is not OutOfMemoryException)
        {
            // A broken library entry must leave its name usable in the picker.
            try { preview=Build(new(FontFamily.Default,"Default",false),options); }
            catch(Exception fallbackException) when(fallbackException is not OutOfMemoryException)
            {preview=new(new(FontFamily.Default,"Default",false),Typeface.Default,null,true);}
        }
        var node=_recent.AddFirst((key,preview));_entries.Add(key,node);
        if(_entries.Count>Capacity){_entries.Remove(_recent.Last!.Value.Key);_recent.RemoveLast();}
        return preview;
    }
    private static FontPreview Build(ResolvedTextFont resolved,FontPreviewOptions options)
    {
        var face=new Typeface(resolved.Family,options.Italic?FontStyle.Italic:FontStyle.Normal,options.Bold?FontWeight.Bold:FontWeight.Normal);
        _=face.GlyphTypeface; // Validate before entering the render pass.
        var formatted=new FormattedText(options.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,face,FontSize,Brushes.Black);
        return new(resolved,face,formatted.BuildGeometry(default),!resolved.IsRequestedFamilyAvailable);
    }
}

internal sealed class FontPreviewRow : UserControl
{
    private readonly FontPreviewCache _cache;
    private readonly Func<FontPreviewOptions> _options;
    private readonly TextBlock _name=new(){TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12};
    private readonly TextBlock _source=new(){TextTrimming=TextTrimming.CharacterEllipsis,FontSize=10,Opacity=.7};
    private readonly PreviewInk _sample=new();
    private FontPreview? _preview;
    private bool _pending;
    private int _requestVersion;
    internal FontPreviewRow(FontPreviewCache cache,Func<FontPreviewOptions> options)
    {
        _cache=cache;_options=options;Height=44;HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
        var grid=new Grid {ColumnDefinitions=new ColumnDefinitions("*,170"),ColumnSpacing=8};
        var labels=new StackPanel {VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center,Spacing=2};
        labels.Children.Add(_name);labels.Children.Add(_source);grid.Children.Add(labels);
        Grid.SetColumn(_sample,1);grid.Children.Add(_sample);Content=grid;
        DataContextChanged+=(_,_)=>Refresh();
    }
    internal void Refresh()
    {
        _requestVersion++;_pending=false;_preview=null;_sample.Ink=null;
        if(DataContext is TextFontChoice choice){_name.Text=choice.FamilyName;_source.Text=SourceLabel(choice);ToolTip.SetTip(this,choice.DisplayName);}
        InvalidateMeasure();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {_requestVersion++;_pending=false;base.OnDetachedFromVisualTree(e);}
    protected override Size MeasureOverride(Size availableSize)
    {
        if(_preview==null && !_pending && DataContext is TextFontChoice choice)
        {
            var options=_options();
            if(_cache.TryGet(choice,options,out var cached))ApplyPreview(choice,cached!);
            else
            {
                _pending=true;var version=_requestVersion;
                // Input/layout take priority over cold font loading. Recycled or detached
                // rows cancel their stale request; no font work is queued for the full list.
                Dispatcher.UIThread.Post(()=>
                {
                    if(version!=_requestVersion)return;
                    _pending=false;
                    if(TopLevel.GetTopLevel(this)!=null)ApplyPreview(choice,_cache.Get(choice,options));
                },DispatcherPriority.Background);
            }
        }
        return base.MeasureOverride(availableSize);
    }
    private void ApplyPreview(TextFontChoice choice,FontPreview preview)
    {
        _preview=preview;_sample.Ink=preview.Ink;
        _source.Text=preview.IsFallback ? "⚠ "+Resource("FontPreview.Unavailable","Aperçu de substitution") : SourceLabel(choice);
        ToolTip.SetTip(this,choice.DisplayName+(preview.IsFallback ? " — "+_source.Text : ""));
    }
    private string SourceLabel(TextFontChoice choice)
    {
        var source=choice.Source==TextFontSource.Odg ? "ODG" : Resource("FontPreview.System","Système");
        var category=choice.Classification switch {UserFontClassification.FineStroke=>"Trait fin",UserFontClassification.SingleStroke=>"Single-Stroke",UserFontClassification.Stencil=>"Stencil",_=>""};
        return source+(category.Length>0 ? " · "+category : "");
    }
    private string Resource(string key,string fallback)=>this.TryFindResource(key,out var value) ? value?.ToString() ?? fallback : fallback;
    private sealed class PreviewInk : UserControl
    {
        private Geometry? _ink;
        internal Geometry? Ink {set{_ink=value;InvalidateVisual();}}
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if(_ink?.Bounds is not {Width:>0,Height:>0} ink)return;
            var scale=Math.Min(1,Math.Min(Math.Max(0,Bounds.Width-4)/ink.Width,Math.Max(0,Bounds.Height-4)/ink.Height));
            var transform=Matrix.CreateTranslation(-ink.X,-ink.Y)*Matrix.CreateScale(scale,scale)*
                Matrix.CreateTranslation(2,(Bounds.Height-ink.Height*scale)/2);
            using(context.PushTransform(transform))context.DrawGeometry(Foreground ?? Brushes.Black,null,_ink);
        }
    }
}
