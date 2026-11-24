// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class VectorizationPaletteControl
{
    internal readonly ComboBox AutoProfile=new(){Name="VectorizeAutoProfile",SelectedIndex=1,
        ItemsSource=new[]{"Fidélité aux détails","Équilibré","Contours simplifiés"},HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly Button AutoOptimize=new(){Name="VectorizeAutoOptimize",Content="Optimiser automatiquement",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly Button AutoApply=new(){Name="VectorizeAutoApply",Content="Appliquer les réglages",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly Button AutoCancel=new(){Name="VectorizeAutoCancel",Content="Annuler",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly TextBlock AutoSummary=new SelectableTextBlock{Name="VectorizeAutoSummary",TextWrapping=TextWrapping.Wrap,IsVisible=false};
    internal Expander AutoSection { get; private set; }=null!;
    internal void AddAutoAssistant(StackPanel body)
    {
        var content=new StackPanel{Spacing=6};content.Children.Add(AutoProfile);content.Children.Add(AutoOptimize);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap};
        void Hint()=>hint.Text=AutoProfile.SelectedIndex switch
        {
            0=>"Filtrage prudent : priorité aux petits détails.",
            2=>"Contours plus simples : pertes possibles de textures et de petites régions.",
            _=>"Compromis entre détails conservés et complexité des chemins."
        };
        AutoProfile.SelectionChanged+=(_,_)=>Hint();Hint();content.Children.Add(hint);
        // Live proposal text and actions live outside the settings flow.
        AutoApply.IsVisible=AutoCancel.IsVisible=false;
        AutoSection=new(){Name="VectorizeAutoSection",Header="Assistance automatique",Content=content,IsExpanded=true,
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        AutoSection.Classes.Add("od-panel-section");body.Children.Add(AutoSection);
    }
}
