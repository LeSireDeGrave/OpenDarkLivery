// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed partial class FirstRunWindow
    {
        private Window? activeHelp;

        private async void ShowStepHelp()
        {
            if (activeHelp is { } existing) { existing.Activate(); return; }
            var help = new Window
            {
                Title = T("HelpTip"), Icon = Icon, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                RequestedThemeVariant = RequestedThemeVariant, Width = Math.Min(740, Bounds.Width),
                Height = Math.Min(520, Bounds.Height), CanResize = true
            };
            help.Bind(BackgroundProperty,new DynamicResourceExtension("PanelBackground"));
            var glossary = host.BuildCreatorGlossary("",out var openTerm);
            var article = new StackPanel { Spacing = 16, Margin = new Thickness(18) };
            article.Children.Add(WorkshopHeading(T(stages[step]),24));
            foreach (var paragraph in T("Guide"+stages[step]).Split('|'))
                article.Children.Add(LiveryLabel(paragraph));
            var tabs = new TabControl { Items =
            {
                new TabItem { Header = T("StepHelp"), Content = new ScrollViewer { Content = article } },
                new TabItem { Header = T("Glossary"), Content = glossary }
            }, SelectedIndex = 0 };
            string[] terms = step switch
            {
                0 => ["Créer une livrée","Calque","Modèle personnel"],
                1 => ["Simulateur","Véhicule local","Catalogue"],
                2 => ["Gabarit UV","Gabarit officiel","Compatibilité UV","PSD"],
                _ => ["Bibliothèque personnelle","Créer une livrée","Préflight"]
            };
            var links = new WrapPanel();
            foreach (var term in terms)
            {
                var link=WorkshopButton(term,()=>{ tabs.SelectedIndex=1; openTerm(term); });
                link.Margin=new Thickness(0,0,8,6);
                links.Children.Add(link);
            }
            article.Children.Add(links);
            help.Content = tabs;
            help.KeyDown += (_,e)=>{ if(e.Key==Key.Escape){e.Handled=true;help.Close();} };
            activeHelp=help;
            try { await help.ShowDialog(this); }
            finally { activeHelp=null; }
        }
    }
}
