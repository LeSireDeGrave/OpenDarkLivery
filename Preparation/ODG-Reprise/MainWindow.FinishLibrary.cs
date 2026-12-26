// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private Control FinishShelf(Func<CarFinish> current,Action<CarFinish?> apply)
    {
        var shelf=new StackPanel{Spacing=6};
        string[] groups=["Peintures","Vernis","Métaux","Carbone","Autocollants","Matériaux personnalisés"];
        var name=new TextBox{PlaceholderText="Nom du matériau",Text=current().Title};
        var group=new ComboBox{ItemsSource=groups,SelectedIndex=5};
        var star=new CheckBox{Content="Favori"};
        var search=new TextBox{PlaceholderText="Nom ou catégorie"};
        var favorites=new CheckBox{Content="Favoris uniquement"};
        var entries=new StackPanel{Spacing=4};
        var sample=new Image{Height=66,Stretch=Stretch.Uniform};
        shelf.DetachedFromVisualTree+=(_,_)=>{var old=sample.Source as IDisposable;sample.Source=null;old?.Dispose();};
        var type=new FilePickerFileType("Matériaux ODL"){Patterns=["*.odlmat"]};
        Guid? selected=null;
        var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};
        FinishPreset[] items;
        try{items=FinishLibrary.Load();}
        catch(Exception ex){return WorkshopSecondary(ex.Message);}
        void List()
        {
            entries.Children.Clear();
            foreach(var item in items.Where(i=>(favorites.IsChecked!=true||i.Favorite)&&(i.Name+" "+i.Category)
                .Contains(search.Text??"",StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(i=>i.Favorite).ThenBy(i=>i.Name))
            {
                var b=WorkshopButton((item.Favorite?"★ ":"")+item.Name,()=>{
                    selected=item.Id;
                    var old=sample.Source as IDisposable;
                    sample.Source=FinishSample.Render(item.Material,"#BE5235",220,66);
                    old?.Dispose();
                    name.Text=item.Name;group.SelectedIndex=Math.Max(0,Array.IndexOf(groups,item.Category));star.IsChecked=item.Favorite;
                    apply(item.Material);List();
                },item.Id==selected);
                entries.Children.Add(b);
                entries.Children.Add(WorkshopSecondary(item.Category+" · "+item.Material.Title));
            }
        }
        void Store(Func<FinishPreset[],FinishPreset[]> update)
        {
            try
            {
                var next=update(FinishLibrary.Load());
                FinishLibrary.Save(next);
                items=next;List();feedback.Text="Bibliothèque enregistrée.";
            }
            catch(Exception e){feedback.Text=e.Message;}
        }
        FinishPreset Edit(Guid id)=>new(id,string.IsNullOrWhiteSpace(name.Text)?current().Title:name.Text.Trim(),
            (string)group.SelectedItem!,star.IsChecked==true,current());
        void Add(bool copy)
        {
            var id=Guid.NewGuid();
            var value=Edit(id);
            if(copy)value=value with{Name=value.Name+" · copie"};
            selected=id;name.Text=value.Name;Store(all=>[..all,value]);
        }
        search.TextChanged+=(_,_)=>List();favorites.IsCheckedChanged+=(_,_)=>List();
        shelf.Children.Add(search);shelf.Children.Add(favorites);shelf.Children.Add(sample);shelf.Children.Add(entries);
        shelf.Children.Add(WorkshopSecondary("Enregistrer une copie de la finition active"));
        shelf.Children.Add(name);shelf.Children.Add(group);shelf.Children.Add(star);
        shelf.Children.Add(WorkshopButton("Renommer, classer ou marquer",()=>{
            if(selected is {} id)Store(all=>all.Select(i=>i.Id==id?Edit(id) with {Material=i.Material}:i).ToArray());
        }));
        shelf.Children.Add(LiveryRow(WorkshopButton("Créer",()=>Add(false)),WorkshopButton("Dupliquer",()=>Add(true))));
        shelf.Children.Add(LiveryRow(WorkshopButton("Mettre à jour",()=>{
            if(selected is {} id)Store(all=>all.Select(i=>i.Id==id?Edit(id):i).ToArray());
            else feedback.Text="Cliquez sur un matériau enregistré.";
        }),WorkshopButton("Supprimer",async ()=>{
            if(selected is not {} id||items.FirstOrDefault(i=>i.Id==id) is not {} item)return;
            if(!await ConfirmAsync("Supprimer la finition", $"Supprimer « {item.Name} » de la bibliothèque de finitions ?"))return;
            Store(all=>all.Where(i=>i.Id!=id).ToArray());
            if(!items.Any(i=>i.Id==id))selected=null;
        })));
        shelf.Children.Add(LiveryRow(WorkshopButton("Importer…",async ()=>await FinishTask(async ()=>{
            var input=await StorageProvider.OpenFilePickerAsync(new(){Title="Matériaux ODL",FileTypeFilter=[type]});
            if(input.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
            var imported=await Task.Run(()=>FinishLibrary.Load(path));
            Store(all=>[..all,..imported.Select(i=>i with{Id=Guid.NewGuid()})]);
        })),WorkshopButton("Exporter…",async ()=>await FinishTask(async ()=>{
            var value=Edit(Guid.NewGuid());
            if(await FinishPath("materiau.odlmat",type) is {} output)await Task.Run(()=>FinishLibrary.Save([value],output.Path,output.Replace));
        }))));
        shelf.Children.Add(feedback);List();
        return shelf;
    }

    private async Task<(string Path,bool Replace)?> FinishPath(string file,FilePickerFileType type)
    {
        var ext=Path.GetExtension(file);
        var selected=await StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName=file,DefaultExtension=ext[1..],FileTypeChoices=[type],ShowOverwritePrompt=false});
        if(selected?.TryGetLocalPath() is not {} path)return null;
        if(!path.EndsWith(ext,StringComparison.OrdinalIgnoreCase))path+=ext;
        bool replace=File.Exists(path);
        if(replace&&!await ConfirmOdlOverwrite(path))return null;
        return (path,replace);
    }

    private Control FinishMapPanel()
    {
        var names=FinishMaps.Channels.ToList();
        if(_viewModel?.Document is Document {Livery:{Game:"lmu",RegionLayer:not null}})
            names.AddRange(["Régions · importées","Régions · générées"]);
        int revision=0;
        var choices=new ComboBox{ItemsSource=names,SelectedIndex=0};
        var result=new Image{Height=158,Stretch=Stretch.Uniform};
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var body=new StackPanel{Spacing=6};
        async Task Map(bool save)
        {
            if(_viewModel?.Document is not Document doc)return;
            var index=choices.SelectedIndex;
            if(index<0)return;
            var request=++revision;
            var (w,h)=TextureDimensions(doc);
            bool regions=index>=FinishMaps.Channels.Length;
            if(!save&&!regions)
            {
                var ratio=Math.Min(1,512d/Math.Max(w,h));
                w=Math.Max(1,(int)Math.Round(w*ratio));h=Math.Max(1,(int)Math.Round(h*ratio));
            }
            byte[] pixels;
            if(regions&&doc.Livery is {Game:"lmu"} p)
            {
                var input=LiveryTextures.TechnicalImage(doc,p.RegionLayer,p.RegionHash)??throw new InvalidDataException("Régions introuvables.");
                var selected=index==FinishMaps.Channels.Length||doc.Finishes==null?input:
                    (await FinishOutput(doc,p,null,input,null)).Regions!;
                pixels=selected.CopyRgba();
            }
            else
            {
                var maps=await GenerateFinishes(doc,w,h);
                pixels=await Task.Run(()=>maps.Channel(index));
            }
            if(request!=revision)return;
            if(save)
            {
                if(regions&&doc.Livery is {} profile)
                {
                    if(await FinishPath(LeMansUltimateProfile.Region,new("TGA"){Patterns=["*.tga"]}) is {} target)
                    {
                        var bytes=await Task.Run(()=>LiveryTextures.Tga(w,h,pixels,rle:false,topOrigin:!profile.LmuShowroomFormat));
                        var tmp=target.Path+"."+Guid.NewGuid().ToString("N")+".tmp";
                        try{await File.WriteAllBytesAsync(tmp,bytes);File.Move(tmp,target.Path,target.Replace);}
                        finally{File.Delete(tmp);}
                    }
                }
                else if(await FinishPath(names[index]+".dds",DdsFiles) is {} output)
                    await Task.Run(()=>DdsTexture.Export(output.Path,w,h,pixels,"R8G8B8A8_UNORM",false,output.Replace));
            }
            else
            {
                using var stream=new MemoryStream(await Task.Run(()=>LiveryTextures.EncodePng(w,h,pixels)));
                if(request!=revision)return;
                (result.Source as Bitmap)?.Dispose();result.Source=Bitmap.DecodeToWidth(stream,Math.Min(512,w));
            }
            info.Text=(regions?"":"Générée · ")+names[index]+" · "+w+" × "+h+(regions?"":" · données linéaires");
        }
        body.Children.Add(choices);body.Children.Add(result);body.Children.Add(info);
        body.Children.Add(LiveryRow(WorkshopButton("Aperçu",async ()=>await FinishTask(()=>Map(false))),
            WorkshopButton("Exporter…",async ()=>await FinishTask(()=>Map(true)))));
        choices.SelectionChanged+=async (_,_)=>await FinishTask(()=>Map(false));
        if(_viewModel?.Document is Document doc&&doc.Livery is {} project)
        {
            if(project.RegionLayer!=null)body.Children.Add(WorkshopSecondary("Source importée · régions conservées"));
            if(project.Game!="studio3d")body.Children.Add(WorkshopButton("Exporter la livrée…",()=>OpenLiveryDelivery(LiveryDeliveryIntent.Preflight)));
        }
        return body;
    }
}
