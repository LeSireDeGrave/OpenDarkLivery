// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Linq;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
namespace OpenDarkLivery.Candidate.Tests;
internal static partial class Q1 {
 static object FieldOf(object obj,string name)=>obj.GetType().GetField(name,F)!.GetValue(obj)!;
 static object InvokeWindow(MainWindow win,string name,params object[] args)=>typeof(MainWindow).GetMethod(name,F)!.Invoke(win,args)!;
 static MainWindow ActiveTab()=>(MainWindow)FieldOf(FieldOf(w,"_workshops"),"Active");
 static Document Current(MainWindow win){
   var vm=FieldOf(win,"_viewModel");
   return (Document)vm.GetType().GetProperty("Document",F)!.GetValue(vm)!;
 }
 static async Task Tabs(string source,string other){
   var main=FileAt("main.odl");
   var test=FileAt("test.odl");
   File.Copy(other,main);File.Copy(source,test);
   w.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
   await (Task)InvokeWindow(w,"OpenOdlProjectAsync",main);
   var master=Render(Current(w));
   var refs=new System.Collections.Generic.List<WeakReference>();
   for(int i=1;i<=20;i++){
     refs.Add(await TabCycle(test,i));
     await Task.Delay(350);
     if(i%5==0){
       await Task.Run(()=>{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();});
       using var p=Process.GetCurrentProcess();
       Log($"retention;{i};{refs.Count(r=>r.IsAlive)};{GC.GetTotalMemory(false)};{p.PrivateMemorySize64};{GC.GetGCMemoryInfo().TotalCommittedBytes}");
     }
   }
   Check(Render(Current(w))==master,"other tab");
   Log("PASS Tabs");
 }
 static async Task<WeakReference> TabCycle(string test,int i){
   await (Task)InvokeWindow(w,"OpenOdlProjectAsync",test);
   var page=ActiveTab();Check(page!=w,"new tab");
   page.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
   await Task.Delay(350);
   var d=Current(page);
   var alive=new WeakReference(d);
   var layer=new Layer("T"+i);
   d.AddLayer(layer);
   var c=d.PageBounds;
   layer.AddShape(new RectangleShape(new OpenDarkLivery.Candidate.Core.Point(c.CenterX+i,c.CenterY),6,6));
   var hash=Render(d);
   var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
   var elapsed=Stopwatch.StartNew();
   long gap=0,prev=0;int ticks=0;
   timer.Tick+=(_,_)=>{long t=elapsed.ElapsedMilliseconds;gap=Math.Max(gap,t-prev);prev=t;ticks++;};
   timer.Start();
   try{
     using(RasterMemoryBudget.UseBudget(()=>(long)(269.6*1048576)))
       Check(await (Task<bool>)InvokeWindow(page,"SaveDocumentAsync",false),"save");
   }finally{timer.Stop();}
   var ms=elapsed.ElapsedMilliseconds;gap=Math.Max(gap,ms-prev);
   Check(!d.IsModified,"modified");
   page.Close();
   await Task.Delay(250);
   Check(ActiveTab()==w,"tab closed");
   var reopened=await store.LoadAsync(test);
   Check(reopened.Project.SchemaVersion==6&&reopened.Project.Document.Layers.Any(l=>l.Name=="T"+i)&&Render(reopened.Project.Document)==hash,"V6");
   Log($"{i};{ms};{ticks};{gap};{hash}");
   return alive;
 }
}
