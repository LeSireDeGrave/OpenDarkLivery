// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace OpenDarkLivery.Candidate;

internal static class Studio007Start
{
    internal static readonly string Root = AppContext.BaseDirectory;
    internal static readonly string Engine = Path.Combine(Root, "Engine", "resources", "app");
    internal static readonly string Pack = Path.Combine(Root, "Parc-local");

    internal static readonly string? Proof = null;



    internal static string State => Proof==null ? OpenDarkLivery.Candidate.CandidatePaths.DataDirectory : Path.Combine(Proof,"Profil");

}

// Avalonia détient la fenêtre parente. Le contrôleur ne reçoit que des messages typés et des fichiers locaux.
internal abstract class StudioRenderer : Control
{
    internal bool FullScreen {get;set;}
    internal abstract void Resize();
    internal abstract void Post(object message);
}
internal static class RenderProvider
{
    internal static Func<string,Action<JsonElement>,Action<string>,StudioRenderer> Create =
        (key,receive,fail)=>new StudioHost(key,receive,fail);
}
internal sealed class StudioHost(string key, Action<JsonElement> receive, Action<string> fail) : StudioRenderer
{
    internal bool PhotoOnly {get;set;}
    internal NativeSession? Native {get;set;}
    private const string Origin = "https://studio.odl.local/";
    private CoreWebView2Controller? controller;
    private int generation;
    private IntPtr hwnd;
    private TopLevel? root;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        root=TopLevel.GetTopLevel(this)!;
        hwnd=root.TryGetPlatformHandle()!.Handle;
        LayoutUpdated+=UpdatePosition;
        var id = ++generation;
        Dispatcher.UIThread.Post(() => Initialize(id));
    }
    private async void Initialize(int id)
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Studio007Start.State,"WebView"));
            if (id != generation) return;
            var client = await env.CreateCoreWebView2ControllerAsync(hwnd);
            if (id != generation) { client.Close(); return; }
            controller = client;
            Resize();
            var view = client.CoreWebView2;
            view.Settings.AreDevToolsEnabled = false;
            view.Settings.AreDefaultContextMenusEnabled = false;
            view.Settings.IsZoomControlEnabled = false;
            view.Settings.AreHostObjectsAllowed = false;
            view.Settings.IsStatusBarEnabled = false;
            view.SetVirtualHostNameToFolderMapping("studio.odl.local", Studio007Start.Pack, CoreWebView2HostResourceAccessKind.DenyCors);
            // WebView2 rejects junctions below a virtual host. Map only this vehicle's directory.
            if (StudioRegistry.IsKey(key) && key is not ("formula" or "zhonghua" or "automesh-project"))
            {
                var root = new DirectoryInfo(Path.Combine(Studio007Start.Pack,"vehicles"));
                var folder = Native?.Entry.Key==key?Native.Assets:PersonalModel.IsPersonal(key)?PersonalModel.Read(key).Assets:
                    Path.Combine(root.ResolveLinkTarget(true)?.FullName ?? root.FullName,key);
                view.SetVirtualHostNameToFolderMapping("vehicle.odl.local",folder,CoreWebView2HostResourceAccessKind.Allow);
            }
            string page = Origin+"index.html?car="+key+(PhotoOnly?"&photo=1":"");
            if(PersonalModel.IsPersonal(key))
            {
                var model=PersonalModel.Read(key);
                page+="&asset="+Uri.EscapeDataString(Path.GetFileName(model.Mesh));
                if(!PhotoOnly && model.Atlas is {} atlas)page+="&slot="+atlas.Index+"&uv="+atlas.Current.Channel;
            }
            view.NavigationStarting += (_,e) => e.Cancel = e.Uri != page;
            view.NewWindowRequested += (_,e) => e.Handled = true;
            view.PermissionRequested += (_,e) => e.State = CoreWebView2PermissionState.Deny;
            view.WebMessageReceived += (_,e) =>
            {
                if (id!=generation || e.Source!=page) return;
                try
                {
                    var message=JsonSerializer.Deserialize<JsonElement>(e.WebMessageAsJson);
                    if(Native!=null && message.GetProperty("type").GetString()=="thumbnail" &&
                       message.GetProperty("png").GetString() is {Length:<1000000} png)
                        Native.Source.RememberPreview(Convert.FromBase64String(png));
                    if(message.TryGetProperty("type",out var type)&&type.GetString()=="ready")
                        Post(new {op="previewPurpose",label=AutoMeshJob.T("previewLabel"),info=AutoMeshJob.T("previewInfo")});
                    receive(message);
                }
                catch(Exception ex) { fail(ex.Message); }
            };
            view.NavigationCompleted += (_,e) => { if (!e.IsSuccess) fail(e.WebErrorStatus.ToString()); };
            view.ProcessFailed += (_,e) => fail(e.ProcessFailedKind.ToString());
            view.Navigate(page);
        }
        catch(Exception ex) { if (id==generation) fail(ex.ToString()); }
    }
    private void UpdatePosition(object? sender,EventArgs e)=>Resize();
    internal override void Resize()
    {
        if(controller==null || root==null)return;
        var pos=this.TranslatePoint(default,root);
        var visible=IsEffectivelyVisible && pos.HasValue && Bounds.Width>0 && Bounds.Height>0;
        if(visible){
            var scale=root.RenderScaling;
            int Px(double x)=>(int)Math.Round(x*scale);
            var rect=new System.Drawing.Rectangle(Px(pos!.Value.X),Px(pos.Value.Y),Px(Bounds.Width),Px(Bounds.Height));
            if(FullScreen)rect=new System.Drawing.Rectangle(0,0,Px(root.Bounds.Width),Px(root.Bounds.Height));
            if(controller.Bounds!=rect)controller.Bounds=rect;
        }
        if(controller.IsVisible!=visible)controller.IsVisible=visible;
    }
    internal override void Post(object message) => controller?.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        generation++;
        LayoutUpdated-=UpdatePosition;
        controller?.Close();
        controller=null;
        root=null;
        base.OnDetachedFromVisualTree(e);
    }
}

internal sealed class ProjectionWorker : IDisposable
{
    private Process? process;
    private readonly SemaphoreSlim gate=new(1,1);
    private bool closed;
    private Task<string>? stderr;
    private Process Start()
    {
        var path = Studio007Start.Engine;
        var info = new ProcessStartInfo(Path.Combine(path,"python","python.exe")){
            WorkingDirectory=path,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            UseShellExecute=false,CreateNoWindow=true,ArgumentList={"-I","-B","worker.py","pipe"} };
        var p=Process.Start(info) ?? throw new IOException("Démarrage du moteur impossible");
        stderr=p.StandardError.ReadToEndAsync();
        return p;
    }
    internal async Task<JsonElement> Request(object request)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try {
            ObjectDisposedException.ThrowIf(closed,this);
            if(process==null || process.HasExited) {process?.Dispose();process=Start();}
            var p=process;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(),timeout.Token).ConfigureAwait(false);
            string? line=await p.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if(line==null)throw new IOException(await stderr!.ConfigureAwait(false));
            var response=JsonSerializer.Deserialize<JsonElement>(line);
            if(response.TryGetProperty("error",out var error))throw new InvalidDataException(error.GetString());
            return response;
        }
        catch(OperationCanceledException) { Stop();throw; }
        finally {gate.Release();}
    }
    private void Stop()
    {
        var p=Interlocked.Exchange(ref process,null);
        if(p==null)return;
        try { if(!p.HasExited)p.Kill(); } catch(InvalidOperationException){} finally{p.Dispose();}
    }
    public void Dispose(){closed=true;Stop();}
}
