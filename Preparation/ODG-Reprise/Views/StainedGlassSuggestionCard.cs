// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Presentation-only vector tile. Hosts provide geometry and explicitly enable an existing action.
/// No generator, SVG import, document reference or editing command lives here.</summary>
public sealed class StainedGlassSuggestionCard : Button
{
    protected override Type StyleKeyOverride=>typeof(Button);
    private readonly Avalonia.Controls.Shapes.Path _preview=new(){Stretch=Stretch.Uniform,StrokeThickness=1.5};
    private readonly TextBlock _label=new(){TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    private readonly TextBlock _selected=new(){Text="✓",IsVisible=false};
    public Geometry? Preview { get=>_preview.Data;set=>_preview.Data=value; }
    public string? Title { get=>_label.Text;set=>_label.Text=value; }
    public bool IsSelected
    {
        get=>Classes.Contains("selected");
        set{Classes.Set("selected",value);_selected.IsVisible=value;}
    }
    public StainedGlassSuggestionCard()
    {
        Width=104;MinHeight=100;IsEnabled=false;
        Classes.Add("od-vitrail-tile");
        Bind(MarginProperty,new DynamicResourceExtension("OdSpacing"));
        _preview.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty,new DynamicResourceExtension("PrimaryTextBrush"));
        var drawing=new Grid{Width=68,Height=60,Children={_preview,_selected}};
        _selected.HorizontalAlignment=HorizontalAlignment.Right;
        var body=new StackPanel{Children={drawing,_label}};
        body.Bind(StackPanel.SpacingProperty,new DynamicResourceExtension("OdRelatedGap"));Content=body;
        ToolTip.SetTip(this,"Aperçu de présentation — aucune action disponible");
    }
}
