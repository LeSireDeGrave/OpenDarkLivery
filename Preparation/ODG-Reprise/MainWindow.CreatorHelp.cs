// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void OnProductAbout(object? sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        var dialog = new Window
        {
            Title = "À propos d'OpenDarkLivery", Icon = Icon, Width = 610, MinWidth = 420, MinHeight = 340,
            SizeToContent = Avalonia.Controls.SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel
        };
        panel.Children.Add(T9("OpenDarkLivery"));
        panel.Children.Add(WorkshopSecondary("Éditeur : Le Sire de Grave"));
        panel.Children.Add(WorkshopSecondary(Core.BuildIdentity.Current.DisplayText));
        panel.Children.Add(WorkshopSecondary("Logiciel libre — GPL-3.0-or-later. Sans garantie.\nDéveloppement avec l'assistance de ChatGPT.\nLes composants tiers conservent leurs licences et crédits dans Notices."));
        var section = WorkshopHeading(WindowUx.Text("About.Also"), 17);
        section.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(section);

        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("ODL.CmAcr.ico")!;
        var bitmap = new Avalonia.Media.Imaging.Bitmap(stream);
        dialog.Closed += (_, _) => bitmap.Dispose();
        var logo = new Image { Source = bitmap, Width = 64, Height = 64, Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Top };
        var details = new StackPanel { Spacing = 5 };
        details.Children.Add(WorkshopHeading("CM-ACR", 20));
        details.Children.Add(LiveryLabel(WindowUx.Text("About.CmAcrTitle")));
        details.Children.Add(LiveryLabel(WindowUx.Text("About.CmAcrDescription")));
        details.Children.Add(WorkshopSecondary(WindowUx.Text("About.CmAcrAuthor")));

        var release = new Uri("https://github.com/LeSireDeGrave/CM-ACR/releases/latest");
        var discover = WindowUx.Action("About.CmAcrDiscover", "DiscoverCmAcr");
        discover.Margin = new Thickness(0, 6, 0, 0);
        ToolTip.SetTip(discover, release.AbsoluteUri);
        var fallback = new SelectableTextBlock { Text = release.AbsoluteUri, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        discover.Click += async (_, _) =>
        {
            try { fallback.IsVisible = !await dialog.Launcher.LaunchUriAsync(release); }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or NotSupportedException)
            {
                fallback.IsVisible = true;
            }
        };
        details.Children.Add(discover);
        details.Children.Add(fallback);
        var card = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16 };
        card.Children.Add(logo);
        Grid.SetColumn(details, 1);
        card.Children.Add(details);
        var surface = WorkshopPanel(card, 14);
        surface.Bind(Border.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ButtonBackground"));
        panel.Children.Add(surface);
        panel.Children.Add(B9(WindowUx.Text("Action.Close"), () => dialog.Close()));
        WindowUx.Prepare(dialog);
        _ = dialog.ShowDialog(this);
    }

    private void OnCreatorHelp(object? sender,RoutedEventArgs e)=>ShowCreatorHelp();

    private void ShowCreatorHelp(string term="")
    {
        var page=BuildCreatorGlossary(term,out _);
        var dialog=new Window{Title="Centre d'aide et glossaire",Width=Math.Min(760,Math.Max(400,Bounds.Width)),
            Height=Math.Min(535,Math.Max(300,Bounds.Height)),Content=page,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        _=dialog.ShowDialog(this);
    }

    private Control BuildCreatorGlossary(string term,out Action<string> openTerm)
    {
        using var reader=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("ODL.CreatorHelp")!);
        var entries=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.TrimEnd('\r').Split('\t')).ToArray();
        var categories=new[]{"Toutes les rubriques"}.Concat(entries.Select(row=>row[0]).Distinct()).ToArray();
        var category=new ComboBox{ItemsSource=categories,SelectedIndex=0};
        var search=new TextBox{PlaceholderText="Rechercher dans le glossaire",MinWidth=185};
        LibraryFilterActions.AttachClear(search,"HelpClear","Effacer la recherche");
        var count=new TextBlock();
        var index=new ListBox();
        var article=new StackPanel{Spacing=10};
        var body=new Grid{ColumnDefinitions=new("2*,3*"),ColumnSpacing=12};
        body.Children.Add(index);
        var scroll=new ScrollViewer{Content=article};Grid.SetColumn(scroll,1);body.Children.Add(scroll);
        var reset=LibraryFilterActions.Reset("HelpReset",()=>{category.SelectedIndex=0;search.Clear();});
        var filters=Row9(search,category,reset,count);
        var page=new DockPanel{Margin=new Thickness(14)};
        DockPanel.SetDock(filters,Dock.Top);page.Children.Add(filters);page.Children.Add(body);
        void Open(string name)
        {
            search.Clear();category.SelectedIndex=0;index.SelectedItem=name;index.ScrollIntoView(name);
        }
        void Filter()
        {
            var names=entries.Where(r=>(category.SelectedIndex<=0||r[0]==category.SelectedItem as string)
                && SearchContains(string.Join(" ",r),search.Text??"")).Select(r=>r[1]).Order().ToArray();
            var previous=index.SelectedItem as string;
            index.ItemsSource=names;index.SelectedItem=names.Contains(previous)?previous:names.FirstOrDefault();
            count.Text=$"{names.Length} termes";
            if(names.Length==0){article.Children.Clear();article.Children.Add(WorkshopSecondary("Aucun terme trouvé. Effacez la recherche ou réinitialisez les filtres."));}
        }
        index.SelectionChanged+=(_,_)=>{
            if(index.SelectedItem is not string title)return;
            var r=entries.First(row=>row[1]==title);
            article.Children.Clear();article.Children.Add(T9(title));article.Children.Add(WorkshopSecondary(r[0]+" · "+r[2]));
            article.Children.Add(new TextBlock{Text=r[3],TextWrapping=TextWrapping.Wrap});
            if(r[0]=="Fusion")
            {
                var mode=(RasterBlend)Array.IndexOf(entries.Where(row=>row[0]=="Fusion").ToArray(),r);
                var bottom=new SKColor(40,100,170);var top=new SKColor(216,135,58);
                using var sample=new SKBitmap(1,1);
                using var canvas=new SKCanvas(sample);
                canvas.Clear(bottom);
                using var paint=new SKPaint{Color=top,BlendMode=RasterPaintLayers.SkiaBlend(mode)};
                if(RasterPaintLayers.Blender(mode) is {} blender)paint.Blender=blender;
                canvas.DrawRect(0,0,1,1,paint);
                Control Chip(string label,SKColor color)=>new StackPanel{Margin=new Thickness(3),Children={
                    new Border{Background=new SolidColorBrush(Color.FromRgb(color.Red,color.Green,color.Blue)),Height=28,Width=65},new TextBlock{Text=label}}};
                article.Children.Add(Row9(Chip("Fond",bottom),Chip("Dessus",top),Chip("Résultat",sample.GetPixel(0,0))));
            }
            if(title=="Masque de calque")article.Children.Add(WorkshopSecondary("□ Blanc · visible     ▨ Gris · partiel     ■ Noir · caché"));
            article.Children.Add(B9("Voir aussi · "+r[4],()=>Open(r[4])));
        };
        category.SelectionChanged+=(_,_)=>Filter();search.TextChanged+=(_,_)=>Filter();
        Filter();if(term.Length>0)Open(term);
        openTerm=Open;
        return page;
    }
}
