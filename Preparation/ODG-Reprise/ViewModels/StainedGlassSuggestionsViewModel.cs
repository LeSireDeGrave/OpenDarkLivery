// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed record StainedGlassSuggestionContext(ShapeType Type,int? Sides,int? Branches)
{
    public static StainedGlassSuggestionContext? From(IShape? shape)=>shape==null?null:new(shape.Type,
        shape is IRegularPolygonShape polygon?polygon.SideCount:shape.Type==ShapeType.Triangle?3:null,
        shape is IStarShape star?star.PointCount:null);
}
public sealed record StainedGlassSuggestionParameter(string Id,string Label,double Value,double Minimum,double Maximum,double Step);
/// <summary>Display contract: every future tile must include a visual thumbnail, not only a title.</summary>
public sealed record StainedGlassSuggestionTile(string Id,string Title,string ThumbnailSvg,IReadOnlyList<StainedGlassSuggestionParameter> Parameters);
/// <summary>
/// Future provider contract only. Preview is detached, displayed orange, and never mutates the document.
/// Apply must pass these standard boundaries through the existing Vitrail editing command exactly once
/// (one Undo); Cancel discards the preview. No special or locked automatic boundary type is allowed.
/// </summary>
public sealed record StainedGlassSuggestionPreview(IReadOnlyList<StainedGlassPath> Boundaries);
public interface IStainedGlassSuggestionProvider
{
    IReadOnlyList<StainedGlassSuggestionTile> GetTiles(StainedGlassSuggestionContext context);
    StainedGlassSuggestionPreview Preview(StainedGlassSuggestionContext context,string tileId,
        IReadOnlyList<StainedGlassPath> outline,IReadOnlyDictionary<string,double> parameters);
}
public sealed class StainedGlassSuggestionsViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public StainedGlassSuggestionContext? Context { get; private set; }
    public IReadOnlyList<StainedGlassSuggestionTile> Tiles { get; }=Array.Empty<StainedGlassSuggestionTile>();
    public string EmptyMessage=>"Les suggestions adaptées à cette forme apparaîtront ici.";
    public string Title=>Context?.Type switch
    {
        ShapeType.Rectangle=>"Suggestions pour ce rectangle",
        ShapeType.Circle=>"Suggestions pour ce cercle",
        ShapeType.Ellipse=>"Suggestions pour cette ellipse",
        ShapeType.Triangle=>"Suggestions pour ce triangle",
        ShapeType.Star=>$"Suggestions pour cette étoile · {Context.Branches} branches",
        ShapeType.RegularPolygon=>$"Suggestions pour ce polygone · {Context.Sides} côtés",
        _=>"Suggestions pour cette forme"
    };
    public void Refresh(IShape? shape)
    {
        var next=StainedGlassSuggestionContext.From(shape);if(next==Context)return;Context=next;
        PropertyChanged?.Invoke(this,new(nameof(Context)));
        PropertyChanged?.Invoke(this,new(nameof(Title)));
        PropertyChanged?.Invoke(this,new(nameof(Tiles)));
    }
}
