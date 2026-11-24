// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class VectorizationPaletteControl
{
    internal Window? DetailsWindow=>null;
    private void InitializeDetails()
    {
        var title=new TextBlock{Name="VectorizeInformationHeading",FontWeight=Avalonia.Media.FontWeight.SemiBold,
            TextWrapping=Avalonia.Media.TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        title.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize.InformationDetails"));
        var header=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};
        header.Children.Add(title);header.Children.Add(AutoApply);header.Children.Add(AutoCancel);
        Grid.SetColumn(AutoApply,1);Grid.SetColumn(AutoCancel,2);
        Diagnostics.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        Diagnostics.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        Diagnostics.BringIntoViewOnFocusChange=false;
        ScrollViewer.SetIsScrollChainingEnabled(Diagnostics,false);
        FeedbackArea.Children.Add(header);FeedbackArea.Children.Add(Diagnostics);Grid.SetRow(Diagnostics,1);
        DetailsButton.Bind(ContentControl.ContentProperty,new DynamicResourceExtension("Vectorize.TechnicalDetails"));
        DetailsButton.Click+=(_,_)=>ShowDetails();
        foreach(var button in new[]{AutoApply,AutoCancel})
        {
            button.ContentTemplate=new FuncDataTemplate<string>((value,_)=>new TextBlock{Text=value,MaxLines=1,TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis});
            button.Bind(ToolTip.TipProperty,button.GetObservable(ContentControl.ContentProperty));
        }
    }
    internal void ShowDetails()=>TechnicalDetails.IsExpanded=true;
    private void CloseDetails(){ }
}
