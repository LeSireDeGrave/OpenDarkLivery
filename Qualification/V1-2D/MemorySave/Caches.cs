// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
namespace OpenDarkLivery.Candidate.Tests;

internal static partial class Q1 {
 static (int Count,long Bytes) Bitmaps(Type owner){
   var map=(ConditionalWeakTable<ImagePixels,SKBitmap>)owner.GetField("Bitmaps",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
   int count=0;long bytes=0;
   foreach(var pair in map){count++;bytes+=(long)pair.Value.RowBytes*pair.Value.Height;}
   return (count,bytes);
 }
 static void Measure(string stage){
   using var proc=Process.GetCurrentProcess();
   var image=Bitmaps(typeof(DocumentImageControl));
   var paint=Bitmaps(typeof(RasterPaintLayerControl));
   Log($"{stage};{GC.GetTotalMemory(false)};{GC.GetGCMemoryInfo().TotalCommittedBytes};{proc.PrivateMemorySize64};{proc.WorkingSet64};{image.Count};{image.Bytes};{paint.Count};{paint.Bytes};{SKGraphics.GetResourceCacheTotalBytesUsed()};{SKGraphics.GetFontCacheUsed()}");
 }
 static async Task ProbeCaches(string source,string other){
   File.Copy(other,FileAt("other.odl"));
   File.Copy(source,FileAt("test.odl"));
   w.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
   await (Task)InvokeWindow(w,"OpenOdlProjectAsync",FileAt("other.odl"));
   await Task.Delay(750);
   Log("stage;managed;gcCommitted;private;working;images;imageBytes;paints;paintBytes;skResources;skFonts");
   Measure("main");
   var weak=await ProbeTab();
   await Task.Delay(1200);
   await Task.Run(()=>{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();});
   Measure("closed");
   Check(!weak.IsAlive,"object retained");
   Log("PASS Caches");
 }
 static async Task<WeakReference> ProbeTab(){
   await (Task)InvokeWindow(w,"OpenOdlProjectAsync",FileAt("test.odl"));
   var page=ActiveTab();Check(w!=page,"second tab");
   await Task.Delay(1000);
   var d=Current(page);
   var hash=Render(d);
   Measure("rendered");
   InvokeWindow(page,"TrimRasterCaches");
   Measure("purged");
   Check(Render(d)==hash,"purge changed rendering");
   Measure("rebuilt");
   page.Close();
   return new WeakReference(d);
 }
}
