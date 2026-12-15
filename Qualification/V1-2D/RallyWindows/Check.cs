// SPDX-License-Identifier: GPL-3.0-or-later
using OpenDarkLivery.Candidate.Core;
using System.Security.Cryptography;
using SkiaSharp;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Reflection;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.Services;
class Probe {
 static void Main(string[] args){
 AssemblyLoadContext.Default.Resolving+=(ctx,n)=>File.Exists(Path.Combine(args[0],n.Name+".dll"))?ctx.LoadFromAssemblyPath(Path.Combine(args[0],n.Name+".dll")):null;
 Run(args);
 }

 const string Window=RallyMaterialFiles.WindowAlbedo;
 static void Check(bool success,string label){if(!success)throw new InvalidDataException(label);}
 static void Transparent(byte[] dds){
   RallyMaterialFiles.Prepare(Window,dds,false);
   Check(dds.Length==128+4096*4096 && dds.AsSpan(84,4).SequenceEqual("DXT5"u8),"BC3");
   for(int offset=128;offset<dds.Length;offset+=16)
     Check(BitConverter.ToUInt64(dds,offset)==0,"alpha");
 }
 static void Run(string[] args){
   var templates=args[1];
   var work=Directory.CreateDirectory(args[2]).FullName;
   var profile=new AssettoCorsaRallyProfile();
   var vehicles=AssettoCorsaRallyProfile.Vehicles;
   Check(Directory.GetDirectories(templates).Where(p=>File.Exists(Path.Combine(p,Path.GetFileName(p)+"_Body.png"))).Count()==vehicles.Length,"catalogue");
   var paint=new byte[4096*4096*4];
   var body=Path.Combine(work,RallyReceivedLivery.Body);
   using(var stream=new FileStream(body,FileMode.CreateNew))stream.Write(LiveryDds.EncodeTransparentBc3(4096,4096));
   var package=RallyReceivedLivery.TryRead(body,ReceivedLiveryFiles.Read(body))!;
   var choice=package.Choices.Single();
   var supplied=AssettoCorsaRallyProfile.EncodeNeutralWindow();
   // Non-zero witness on one BC3 block to detect loss, flip or replacement.
   supplied[128+16*(213*1024+781)]=255;
   var maps=new Dictionary<string,byte[]>{{Window,supplied}};
   Console.WriteLine("car;template;sha256;export;received;custom;installRestore");
   foreach(var car in vehicles){
     var id=Guid.NewGuid();
     var project=new LiveryProject("acr",car,"",car+"_Body",4096,4096,Guid.NewGuid(),null,null,true,[],null,[],"",null,null);
     var path=Path.Combine(templates,car,car+"_Windows.png");
     bool has=File.Exists(path);
     var hash="-";
     Check(File.Exists(Path.Combine(templates,car,car+"_Body.png")),"Body "+car);
     Check(AssettoCorsaRallyProfile.SupportsBanner(car)==has,car);
     if(has){
       using var codec=SKCodec.Create(path);
       Check(codec.Info.Width==4096&&codec.Info.Height==4096,car);
       hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
     }
     var files=profile.Encode(project,paint,null);
     var received=package.Prepare(choice,car);
     Check(profile.TextureNames(project).ToHashSet().SetEquals(files.Keys)&&files.ContainsKey(Window)==has&&received.ContainsKey(Window)==has,car);
     if(has){Transparent(files[Window]);Transparent(received[Window]);}
     var dir=Directory.CreateDirectory(Path.Combine(work,car)).FullName;
     var initial=RallyDelivery.Inspect(dir,id,car);
     if(has){
       var custom=profile.EncodeWithMaterials(project,paint,maps);
       Check(custom[Window]==supplied,"supplied");
       choice.Files[Window]=supplied;
       Check(package.Prepare(choice,car)[Window].SequenceEqual(supplied),"package");
       choice.Files.Remove(Window);
       RallyDelivery.Install(dir,initial,custom);
       var target=RallyDelivery.Inspect(dir,id,car);
       RallyDelivery.PreserveWindow(target,files,false);
       Check(files[Window].SequenceEqual(supplied),"installed");
       RallyDelivery.PreserveWindow(target,received,true);
       Transparent(received[Window]);
       var backup=RallyDelivery.Install(dir,target,received)!;
       RallyDelivery.Restore(target,backup);
       LiveryDelivery.VerifyExport(target.Path,custom);
     }else{
       try{profile.EncodeWithMaterials(project,paint,maps);throw new Exception("unsupported");}
       catch(InvalidDataException){}
       LiveryGuideTransfer.VerifyRally(id,car,files);
     }
     Console.WriteLine($"{car};{has};{hash};ok;ok;{(has?"kept":"rejected")};ok");
   }
   Console.WriteLine("PASS "+vehicles.Length);
 }
}
