// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private Control DeliveryDestination(string destination, TextBox? name = null, Func<string,string>? preview = null)
    {
        var target = new StackPanel { Spacing = 4 };
        var path = LiveryLabel(destination);
        target.Children.Add(path);
        if (name != null && preview != null)
            name.TextChanged += (_,_) => path.Text = destination = preview(name.Text?.Trim() ?? "");
        target.Children.Add(WorkshopButton("Ouvrir le dossier", () =>
        {
            var folder = destination;
            while (!Directory.Exists(folder) && Path.GetDirectoryName(folder) is { Length: > 0 } parent)
                folder = parent;
            OpenLiveryFolder(folder);
        }));
        return target;
    }

    private async void OpenLiveryFolder(string folder)
    {
        try
        {
            if(!Directory.Exists(folder))throw new DirectoryNotFoundException(folder);
            Process.Start(new ProcessStartInfo(Path.GetFullPath(folder)){UseShellExecute=true});
        }
        catch(Exception e){await ShowMessage("Dossier indisponible",e.Message);}
    }

    private async void EditLiveryIdentity(Document document)
    {
        if(document.Livery is not { } project)return;
        var old=project.Identity;
        var dialog=new Window{Title="Identité de la livrée",Width=540,Height=670,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new StackPanel{Spacing=7,Margin=new Thickness(18)};
        body.Children.Add(WorkshopHeading(LiveryGames.Get(project).Name,20));
        body.Children.Add(WorkshopSecondary(project.Vehicle+" · Projet "+document.Title));
        TextBox Field(string caption,string? value,int limit=80)
        {
            body.Children.Add(WorkshopSecondary(caption));
            var input=new TextBox{Text=value??"",MaxLength=limit};
            body.Children.Add(input);
            return input;
        }
        var name=Field("Nom de la livrée",document.LiveryName);
        var author=Field("Auteur",old?.Author);
        var team=Field("Équipe",old?.Team);
        var number=Field("Numéro de course",old?.Number,12);
        body.Children.Insert(2,CrewButton("Pilotes et équipes",()=>OpenCrewBook(dialog,
            useTeam:t=>team.Text=t?.Name??"",
            useCar:v=>{team.Text=CrewIdentity.Expand("{equipe}",v);number.Text=v.Number;},
            draft:()=>project with{Identity=new LiveryIdentity(1,name.Text??"",author.Text??"",team.Text??"",number.Text??"","","",null)})));
        if((ActivePilot(document)??project.Variants.FirstOrDefault()) is {} pilot)
        {
            body.Children.Add(WorkshopSecondary("Équipage · "+string.Join(" / ",CrewIdentity.From(pilot).Members.Select(m=>m.Display))));
            body.Children.Add(CrewButton("Reprendre l’équipe et le numéro de "+pilot.Name,()=>{
                team.Text=CrewIdentity.Expand("{equipe}",pilot);
                number.Text=pilot.Number;
            }));
        }
        var description=Field("Description",old?.Description,1024);
        var release=Field("Version de la livrée",old?.Release,32);
        var thumbnail=old?.Thumbnail;
        var thumb=WorkshopSecondary(Path.GetFileName(thumbnail)??"Aucune");
        body.Children.Add(LiveryRow(WorkshopButton("Miniature…",async ()=>{
            var files=await dialog.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("Image"){Patterns=["*.png","*.jpg","*.jpeg"]}]});
            if(files.Count==1 && files[0].TryGetLocalPath() is {} path){thumbnail=path;thumb.Text=Path.GetFileName(path);}
        }),thumb));
        body.Children.Add(WorkshopSecondary("Le projet conserve ces informations. Les champs transmis dépendent du simulateur."));
        var save=WorkshopButton("Appliquer",()=>dialog.Close(true),true);
        save.IsEnabled=!string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged+=(_,_)=>save.IsEnabled=!string.IsNullOrWhiteSpace(name.Text);
        body.Children.Add(LiveryRow(save,WorkshopButton("Annuler",()=>dialog.Close(false))));
        dialog.Content=new ScrollViewer{Content=body};
        if(!await dialog.ShowDialog<bool>(this) || document.Livery!=project)return;
        var identity=new LiveryIdentity(1,name.Text!.Trim(),author.Text??"",team.Text??"",number.Text??"",
            description.Text??"",release.Text??"",thumbnail);
        UpdateLiveryMetadata(document,project with{Identity=identity},"Identité de la livrée");
    }
}
