// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

internal sealed record VehicleBinding(string? Key,string Label,string Category,int Width,int Height,
    string Codec,string Output,string Channel,string? MeshHash,string? TextureHash);

internal sealed record VehicleChoice(string Game,string Id,string Label,string Category,StudioVehicle? Entry)
{
    internal static VehicleChoice[] Options(string game){
        var choices=new Dictionary<string,VehicleChoice>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in VehicleCatalog.For(game).Classes)
            foreach(var car in group.Cars){
                var id=string.IsNullOrWhiteSpace(car.NativeId)?car.Id:car.NativeId;
                choices.TryAdd(id,new(game,id,car.Name,group.Name,null));
            }
        foreach(var e in StudioRegistry.Entries.Where(x=>x.Game==game&&!x.Standalone)){
            var prior=choices.GetValueOrDefault(e.NativeId);
            choices[e.NativeId]=new(game,e.NativeId,prior?.Label??e.Label,prior?.Category??e.Manufacturer,e);
        }
        return choices.Values.OrderBy(x=>x.Label).ToArray();
    }

    internal ModelTarget Apply(ModelTarget source){
        var result=source with {Game=Game,Profile=Game,NativeId=Id,Template="",Materials="",Textures="",Format="",
            Enabled=true,Evidence=null,Fingerprint=null};
        if(Entry==null){
            var info=CatalogOutput.Describe(Game,Id);
            return result with {Format=info.Format,NativeId=info.NativeId,Binding=new(null,Label,Category,
                info.Width,info.Height,info.Template,info.Files,"",null,null)};
        }
        var entry=StudioRegistry.Find(Entry.Key);
        if(entry==null||entry.Standalone||entry.NativeId!=Id||entry.Game!=Game)
            throw new InvalidDataException("Le profil du catalogue a changé.");
        var p=StudioRegistry.ReadProfile(entry);
        string Field(string name)=>p.GetProperty(name).GetString()!;
        int n=p.GetProperty("size").GetInt32();
        return result with {Template=StudioRegistry.ImagePath(entry,"guide"),Materials=Field("material"),
            Format=Path.GetExtension(Field("filename")).TrimStart('.').ToUpperInvariant(),
            Binding=new(entry.Key,Label,Category,n,n,Field("export"),Field("filename"),Field("channel"),Field("sha"),Field("atlas"))};
    }

    internal static StudioProfile Verify(ModelTarget link,PersonalModel model){
        var profile=Validate(link,model);
        Compare(model,profile,null);
        return profile;
    }

    internal static StudioProfile Validate(ModelTarget link,PersonalModel model){
        if(link.Binding?.Key is not string key)
            throw new InvalidDataException("Vérifiez le tracé du gabarit dans la fiche ou utilisez le profil natif du simulateur.");
        var entry=StudioRegistry.Find(key);
        if(entry==null||entry.Standalone||entry.Game!=link.Game||entry.NativeId!=link.NativeId||
            !LiveryGames.Profiles.Any(x=>x.Id==link.Game&&x.Id!="iracing"))
            throw new InvalidDataException("Aucun profil technique correspondant dans ce simulateur.");
        var expected=new VehicleChoice(entry.Game,entry.NativeId,link.Binding.Label,link.Binding.Category,entry).Apply(link);
        if(link.Binding!=expected.Binding||
            link.Format!=expected.Format||link.Profile!=entry.Game||!StudioRegistry.IsFileName(link.Binding.Output))
            throw new InvalidDataException("Réappliquez les données du catalogue. Profil ou gabarit modifié.");
        if(link.Template!=expected.Template){
            var guide=LiveryTextures.ReadPng(File.ReadAllBytes(StudioArtwork.View(link.Template,link,true)),8192);
            var expectedGuide=LiveryTextures.ReadPng(File.ReadAllBytes(expected.Template),8192);
            if(!guide.ContentEquals(expectedGuide))throw new InvalidDataException("Guide différent du profil officiel · aperçu expérimental uniquement.");
        }
        var atlas=model.Atlas;
        if((model.Owner??model.Key)!=link.ModelKey||atlas?.Ready!=true||atlas.Current.Name!=link.Materials||
            atlas.Current.Protected||atlas.Current.Missing!=0||atlas.Slots.Count(s=>s.Name==link.Materials)!=1)
            throw new InvalidDataException("Ouvrez le modèle et le matériau du profil avec son canal UV complet.");
        if(PersonalModel.Digest(model.Mesh)!=model.Hash)throw new InvalidDataException("Maillage personnel modifié.");
        return new StudioProfile(key);
    }

    internal static ImagePixels? Compare(PersonalModel model,StudioProfile profile,byte[]? paint){
        var atlas=model.Atlas!;
        var info=new ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
            ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"vehicle_uv.py"),model.Mesh,
                Path.Combine(Studio007Start.Pack,profile.Mesh),paint==null?"compare":"transfer",atlas.Index.ToString(),
                profile.Material,atlas.Current.Channel.ToString(),profile.Size.ToString()},
            RedirectStandardInput=paint!=null,RedirectStandardOutput=paint!=null};
        using var process=Process.Start(info)!;
        var error=process.StandardError.ReadToEndAsync();
        using var buffer=new MemoryStream();
        var output=paint==null?Task.CompletedTask:process.StandardOutput.BaseStream.CopyToAsync(buffer);
        if(paint!=null){
            try{process.StandardInput.BaseStream.Write(paint);}finally{process.StandardInput.Close();}
        }
        if(!process.WaitForExit(paint==null?30000:120000)){process.Kill();throw new TimeoutException("Vérification UV interrompue.");}
        if(process.ExitCode!=0)throw new InvalidDataException(error.GetAwaiter().GetResult().Trim().Split('\n').Last());
        output.GetAwaiter().GetResult();
        if(buffer.Length==0)return null;
        var image=LiveryTextures.ReadPng(buffer.ToArray(),8192);
        if(image.Width!=profile.Size||image.Height!=profile.Height)throw new InvalidDataException("Transfert UV incomplet.");
        return image;
    }

    internal static bool MatchesWire(PersonalModel source,ImagePixels reference){
        var atlas=source.Atlas!;
        if(!atlas.Ready||atlas.Current.Missing!=0||atlas.Current.Protected||atlas.Outside||PersonalModel.Digest(source.Mesh)!=source.Hash)return false;
        // Never compare the resized simulator guide copied into the workspace to itself.
        var wire=LiveryTextures.ReadPng(File.ReadAllBytes(source.Data("triangles.png")),8192);
        var left=RasterUvCoverage.WireInk(wire);
        var right=RasterUvCoverage.WireInk(reference);
        static bool Covered(byte[] a,int w,int h,byte[] b,int tw,int th){
            int marks=0;
            for(int i=0;i<a.Length;i++){
                if(a[i]<64)continue;
                marks++;
                int x=(int)Math.Round((i%w)*(tw-1.0)/(w-1)),y=(int)Math.Round((i/w)*(th-1.0)/(h-1));
                bool found=false;
                for(int v=Math.Max(0,y-1);v<=Math.Min(th-1,y+1)&&!found;v++)
                    for(int u=Math.Max(0,x-1);u<=Math.Min(tw-1,x+1);u++)if(b[v*tw+u]>=64){found=true;break;}
                if(!found)return false;
            }
            return marks>256&&marks<a.Length/3;
        }
        return wire.Width>1&&wire.Height>1&&reference.Width>1&&reference.Height>1&&
            Covered(left,wire.Width,wire.Height,right,reference.Width,reference.Height)&&
            Covered(right,reference.Width,reference.Height,left,wire.Width,wire.Height);
    }

    internal static async Task<string> Export(ModelTarget link,PersonalModel model,byte[] pixels){
        var profile=await Task.Run(()=>Verify(link,model));
        if(!link.Enabled||!Directory.Exists(link.Destination)||pixels.Length!=checked(profile.Size*profile.Height*4))
            throw new InvalidDataException("Destination ou dimensions invalides.");
        var data=(byte[])pixels.Clone();
        profile.Protect(data);
        using var worker=new ProjectionWorker();
        var result=await worker.Request(new{op="export",key=profile.Key,
            source=Convert.ToBase64String(LiveryTextures.EncodePng(profile.Size,profile.Height,data))});
        if(result.GetProperty("protectedChanged").GetInt32()!=0)throw new InvalidDataException("Protection de la livrée non respectée.");
        var root=Path.Combine(link.Destination,link.Game+"-"+Guid.NewGuid().ToString("N"));
        var path=Path.Combine(root,profile.FileName);
        Directory.CreateDirectory(root);
        using var file=new FileStream(path,FileMode.CreateNew);
        await file.WriteAsync(result.GetProperty("data").GetBytesFromBase64());
        return path;
    }
}
