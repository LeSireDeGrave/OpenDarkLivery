// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
namespace OpenDarkLivery.Candidate.Tests;

internal static partial class Q1 {
 static async Task Retry(string source){
   var file=FileAt("protected.odl");
   File.Copy(source,file);
   var old=await store.GetFingerprintAsync(file);
   w.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
   await (Task)InvokeWindow(w,"OpenOdlProjectAsync",file);
   var doc=Current(w);
   doc.Title="Prior";
   doc.NotifyModified();
   InvokeWindow(w,"TrackProjectRecovery",doc);
   await (Task)InvokeWindow(w,"WriteProjectRecoveryAsync");
   var cp=(OdlRecoveryCheckpoint)FieldOf(w,"_recoveryCheckpoint");
   var prior=await store.GetFingerprintAsync(cp.Path);
   Check(prior!=null,"missing first checkpoint");
   doc.Title="Retry";
   doc.NotifyModified();
   InvokeWindow(w,"TrackProjectRecovery",doc);
   using(RasterMemoryBudget.UseBudget(()=>1))await (Task)InvokeWindow(w,"WriteProjectRecoveryAsync");
   var timer=(Avalonia.Threading.DispatcherTimer)FieldOf(w,"_recoveryTimer");
   Check(timer.IsEnabled&&timer.Interval==TimeSpan.FromSeconds(30)&&FieldOf(w,"_recoveryError")!=null,"timer");
   Check(await store.GetFingerprintAsync(cp.Path)==prior,"prior changed");
   Log("PASS timer and previous checkpoint");
   var start=System.Diagnostics.Stopwatch.StartNew();
   while(start.Elapsed<TimeSpan.FromSeconds(75)&&FieldOf(w,"_recoveryError")!=null)await Task.Delay(250);
   var recovered=await store.LoadAsync(cp.Path);
   Check(recovered.Project.Document.Title==doc.Title&&Render(recovered.Project.Document)==Render(doc),"retry failed");
   Check(await store.GetFingerprintAsync(file)==old,"source changed");
   Log("PASS automatic checkpoint ms "+start.ElapsedMilliseconds);
   InvokeWindow(w,"RetireProjectRecovery");
   Log("PASS Retry");
 }
 static async Task Guards(string source){
   var file=FileAt("protected.odl");
   File.Copy(source,file);
   var input=await store.LoadAsync(file);
   var d=input.Project.Document;
   var session=new OdlProjectSession(d);
   d.Title="Checkpoint";
   d.NotifyModified();
   var snapshot=OdlGraphMapper.CaptureForSave(d);
   using var cp=OdlRecoveryCheckpoint.Create(FileAt("cp"));
   await cp.WriteAsync(snapshot);
   var copy=await store.LoadAsync(cp.Path);
   Check(copy.Project.Document.Title==d.Title&&Render(copy.Project.Document)==Render(d),"checkpoint");
   var refused=false;
   using(RasterMemoryBudget.UseBudget(()=>1)){
     try{await session.SaveAsync(file,input.Fingerprint);}
     catch(RasterImportException e) when(e.Kind==RasterImportFailure.Limit){refused=true;}
   }
   Check(refused&&!session.Busy&&d.IsModified&&await session.FingerprintAsync(file)==input.Fingerprint,"limit");
   Check(await session.FingerprintAsync(cp.Path)==copy.Fingerprint,"checkpoint preserved");
   Log("PASS guard and recovery");
   using(RasterMemoryBudget.UseBudget(()=>(long)(269.6*1048576)))await session.SaveAsync(file,input.Fingerprint);
   Check((await store.LoadAsync(file)).Project.Document.Title==d.Title,"retry");
   Log("PASS retry");
   cp.Retire();
   // Modify a single byte with valid ZIP metadata. Both readers must detect it.
   using(var zip=ZipFile.Open(file,ZipArchiveMode.Update)){
     var block=zip.Entries.First(e=>e.FullName.EndsWith(".rgba",StringComparison.Ordinal));
     using var data=block.Open();
     var value=data.ReadByte();
     data.Position=0;data.WriteByte((byte)(value^1));
   }
   foreach(var frozen in new OdlRawBlocks?[]{null,snapshot.Raw}){
     using var stream=File.OpenRead(file);
     try{OdlArchive.Read(stream,frozen:frozen);throw new Exception("alteration accepted");}
     catch(InvalidDataException e){Log("PASS rejection "+e.Message);}
   }
   Log("PASS Guards");
 }
}
