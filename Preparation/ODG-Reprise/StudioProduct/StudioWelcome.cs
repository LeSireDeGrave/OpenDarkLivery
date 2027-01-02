// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using static OpenDarkLivery.Candidate.AutoMeshJob;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Button ContributionButton()
    {
        var button=WorkshopButton(T("communityJoin"),OpenContribution);
        ToolTip.SetTip(button,T("communityArtists"));
        return button;
    }

    private async void OpenContribution()
    {
        var view=new StackPanel{Spacing=16,Margin=new Thickness(24)};
        var dialog=new Window{Title=T("communityJoin"),Icon=DesktopFrame.Icon,Width=630,Height=395,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer{Content=view}};
        var fallback=new SelectableTextBlock{TextWrapping=TextWrapping.Wrap,IsVisible=false};
        Button Link(string label,string url){
            var action=WorkshopButton(label,async ()=>{
                fallback.Text=url;
                try{fallback.IsVisible=!await dialog.Launcher.LaunchUriAsync(new Uri(url));}
                catch(Exception e) when(e is IOException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception){
                    fallback.IsVisible=true;
                }
            });
            ToolTip.SetTip(action,url);
            return action;
        }
        view.Children.Add(WorkshopHeading(T("communityJoin"),25));
        view.Children.Add(WorkshopSecondary(T("communityCredits")));
        view.Children.Add(WorkshopPanel(WorkshopSecondary(T("previewInfo")),14));
        view.Children.Add(LiveryRow(Link("GitHub","https://github.com/LeSireDeGrave/OpenDarkLivery/issues"),
            Link("Discord","https://discord.com/channels/1542774589791404134/1585640689083875408"),
            WorkshopButton(T("nativeBack"),()=>dialog.Close())));
        view.Children.Add(fallback);
        await dialog.ShowDialog(DesktopFrame);
    }

    private void WelcomeToStudio(StackPanel page)
    {
        var content=new StackPanel{MaxWidth=1250,Spacing=22,HorizontalAlignment=HorizontalAlignment.Stretch};
        var hero=new Grid{ColumnDefinitions=new("3*,2*"),ColumnSpacing=24};
        var title=new StackPanel{Spacing=12,VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(WorkshopHeading(T("communityStudio"),17));
        title.Children.Add(WorkshopHeading(T("communityLibrary"),34));
        title.Children.Add(new TextBlock{Text=T("communityWelcome"),TextWrapping=TextWrapping.Wrap,FontSize=17});
        hero.Children.Add(title);
        // Original side elevation. The drawing follows the active theme.
        var outline=new Avalonia.Controls.Shapes.Path{
            Data=Geometry.Parse("M12 97 L15 78 Q23 65 96 55 L156 23 Q174 14 216 15 Q259 14 306 45 L369 52 L378 63 L375 86 L356 96 L337 96 " +
                "M280 98 L119 98 M61 96 L12 97 M104 54 L291 47 Q250 20 212 21 L192 22 L186 51 M192 22 Q174 22 161 28 L119 53 " +
                "M127 88 Q192 89 260 76 L278 56 M20 76 L54 68 L48 75 L20 79 M342 62 L374 62 M58 95 A32 32 0 0 1 122 95 M276 95 A32 32 0 0 1 340 95 " +
                "M115 94 A25 25 0 1 1 65 94 A25 25 0 1 1 115 94 M333 94 A25 25 0 1 1 283 94 A25 25 0 1 1 333 94 " +
                "M104 94 A14 14 0 1 1 76 94 A14 14 0 1 1 104 94 M322 94 A14 14 0 1 1 294 94 A14 14 0 1 1 322 94"),
            StrokeThickness=2,Width=392,Height=134};
        outline.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty,new DynamicResourceExtension("ShellRacingHeadingInkBrush"));
        var illustration=new Viewbox{Child=outline,MaxHeight=156,Stretch=Stretch.Uniform};
        Grid.SetColumn(illustration,1);
        hero.Children.Add(illustration);
        content.Children.Add(new Border{Classes={"workshop-hero"},Padding=new Thickness(26),Child=hero});
        var actions=new Avalonia.Controls.Primitives.UniformGrid{Columns=3};
        void Card(string name,string label,string detail,string icon,Action click,bool primary=false){
            var card=ActionCard(T(label),detail,icon,click,primary);
            card.Name=name;
            ToolTip.SetTip(card,detail);
            actions.Children.Add(card);
        }
        Card("CommunityModel","communityModel",T("communityFormats"),"cube",ImportPersonalModel,true);
        Card("CommunityCatalog","communityOpen",T("communityTip"),"library",ImportCommunity);
        Card("CommunityJoin","communityJoin",T("communityArtists"),"globe",OpenContribution);
        content.Children.Add(actions);
        var native=WorkshopButton("◈  "+T("nativeTitle"),()=>ShowNativeLibrary());
        ToolTip.SetTip(native,T("nativeHelp"));
        content.Children.Add(LiveryRow(native,WorkshopButton(T("communityFolder"),async ()=>await ImportVehicles(true)),
            WorkshopButton(T("nativeRefresh"),()=>ShowStudioLibrary(true)),PreviewPurpose()));
        content.SizeChanged+=(_,e)=>{
            var wide=e.NewSize.Width>=860;
            illustration.IsVisible=wide;
            hero.ColumnDefinitions[1].Width=wide?new GridLength(2,GridUnitType.Star):new GridLength(0);
            actions.Columns=wide?3:1;
        };
        page.Children.Add(content);
    }
}
