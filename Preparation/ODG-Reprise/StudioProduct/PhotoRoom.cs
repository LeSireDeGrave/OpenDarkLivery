// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Styling;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // Library previews do not create a StudioProfile, an atlas or a document.
    private void OpenPhotoRoom(StudioVehicle vehicle,NativeSession? native=null)
    {
        var window = new Window { Title = "Showroom  •  " + vehicle.Label, WindowState = WindowState.Maximized,
            MinWidth = 820, MinHeight = 570, Icon = DesktopFrame.Icon };
        var status = new TextBlock { Text = vehicle.Label + " …", Margin = new Thickness(30), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        PhotoSession? session = null;
        void Fail(string message)
        {
            status.Text = message;
            window.Content = status;
        }
        var host = RenderProvider.Create(vehicle.Key, q =>
        {
            switch(q.GetProperty("type").GetString())
            {
                case "ready": session!.Start(vehicle.Label); break;
                case "error": Fail(q.GetProperty("message").GetString() ?? vehicle.Label); break;
                default: session?.Receive(q); break;
            }
        }, Fail);
        if(host is StudioHost viewer){viewer.PhotoOnly=true;viewer.Native=native;}
        if(native!=null)window.Closed+=(_,_)=>native.Dispose();
        session = new PhotoSession(host, window, vehicle.Key, _workshopCatalog.ProjectDirectory, window.Close, true);
        window.Content = new Grid { Children = { status, host } };
        _ = window.ShowDialog(DesktopFrame);
    }

    private sealed partial class StudioPane
    {
        private PhotoSession? photos;
        private void OpenPhotos()
        {
            if(!Ready || photos != null) return;
            Showroom(true);
            photos = new PhotoSession(Host, owner.DesktopFrame, Car.Key,
                Path.GetDirectoryName(Doc.FilePath) ?? owner._workshopCatalog.ProjectDirectory, () => Showroom(false), false);
            photos.Start(Car.Label);
        }
    }

    private sealed class PhotoSession(StudioRenderer host, Window window, string key, string? project,
        Action close, bool library)
    {
        internal static string Thumbnail(string key,string original)
        {
            var preview=Path.Combine(Cache,key+".png");
            return !File.Exists(original) && File.Exists(preview) ? preview : original;
        }

        private static string Cache => Path.Combine(Studio007Start.State, "Showroom");
        private static string Preference => Path.Combine(Cache, "folder.txt");
        private readonly string defaultFolder = Directory.Exists(project) ? project :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "OpenDarkLivery");
        private string folder = "";
        private int version;

        internal void Start(string label)
        {
            folder = defaultFolder;
            string? warning = null;
            try
            {
                if(File.Exists(Preference) && File.ReadAllText(Preference) is { Length: > 0 } saved && Directory.Exists(saved))
                    folder = saved;
            }
            catch(Exception ex) { warning = ex.Message; }
            var variant = window.ActualThemeVariant;
            host.Post(new { op="photoOpen", label, lang=App.CurrentLanguage, folder, warning,
                theme=variant==ThemeVariant.Light ? "light" : variant==App.SportTheme ? "sport" : "dark" });
            _ = Gallery();
        }

        internal bool Receive(JsonElement q)
        {
            switch(q.GetProperty("type").GetString())
            {
                case "photoExit": close(); break;
                case "photoFull":
                    if(library)window.WindowState=q.GetProperty("full").GetBoolean()?WindowState.FullScreen:WindowState.Maximized;
                    break;
                case "photoFolder": _ = SelectFolder(q.GetProperty("reset").GetBoolean()); break;
                case "photoSave": _ = Save(q); break;
                case "photoView": _ = View(q.GetProperty("name").GetString()!); break;
                default: return false;
            }
            return true;
        }

        private void Error(Exception ex) => host.Post(new {op="photoError",message=ex.Message});

        private async Task SelectFolder(bool reset)
        {
            try
            {
                var path = reset ? defaultFolder :
                    (await window.StorageProvider.OpenFolderPickerAsync(new(){AllowMultiple=false})).FirstOrDefault()?.TryGetLocalPath();
                if(path == null)return;
                Directory.CreateDirectory(Cache);
                File.WriteAllText(Preference, reset ? "" : path);
                folder=path;
                host.Post(new {op="photoFolder",folder});
                await Gallery();
            }
            catch(Exception ex){Error(ex);}
        }

        private static bool IsShot(string name) =>
            System.Text.RegularExpressions.Regex.IsMatch(name, @"\AODL-Photo-[0-9-]+-[a-z0-9-]+\.(png|jpg)\z");

        private async Task Gallery()
        {
            var id=++version;
            var path=folder;
            try
            {
                var shots=await Task.Run(() =>
                {
                    if(!Directory.Exists(path))return Array.Empty<string>();
                    return Directory.EnumerateFiles(path,"ODL-Photo-*").Where(f=>IsShot(Path.GetFileName(f)))
                        .OrderDescending(StringComparer.Ordinal).Take(24).ToArray();
                });
                foreach(var file in shots)
                {
                    if(id!=version)return;
                    var thumb=await Task.Run(()=>{
                        if(new FileInfo(file).LinkTarget!=null)throw new InvalidDataException(Path.GetFileName(file));
                        using var stream=File.OpenRead(file);
                        using var image=Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream,280);
                        using var data=new MemoryStream();
                        image.Save(data,Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                        return Convert.ToBase64String(data.ToArray());
                    });
                    if(id==version)host.Post(new {op="photoThumb",name=Path.GetFileName(file),thumb});
                }
            }
            catch(Exception ex){Error(ex);}
        }

        private async Task View(string name)
        {
            try
            {
                if(!IsShot(name))return;
                var file=new FileInfo(Path.Combine(folder,name));
                if(file.Length>100_000_000 || file.LinkTarget!=null)throw new InvalidDataException(name);
                var data=Convert.ToBase64String(await File.ReadAllBytesAsync(file.FullName));
                host.Post(new {op="photoImage",name,data});
            }
            catch(Exception ex){Error(ex);}
        }

        private async Task Save(JsonElement q)
        {
            try
            {
                var png=q.GetProperty("png").GetBoolean();
                var data=q.GetProperty("data").GetBytesFromBase64();
                var thumb=q.GetProperty("thumb").GetBytesFromBase64();
                if(data.Length is 0 or >100_000_000 || thumb.Length is 0 or >1_000_000 ||
                    data[0]!=(png?137:255) || thumb[0]!=137 || !StudioRegistry.IsKey(key))
                    throw new InvalidDataException("PNG / JPEG");
                var name=$"ODL-Photo-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{key}."+(png?"png":"jpg");
                Directory.CreateDirectory(folder);
                var file=Path.Combine(folder,name);
                await using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                    await stream.WriteAsync(data);
                host.Post(new {op="photoSaved",name,thumb=Convert.ToBase64String(thumb)});
                Directory.CreateDirectory(Cache);
                await File.WriteAllBytesAsync(Path.Combine(Cache,key+".png"),thumb);
            }
            catch(Exception ex){Error(ex);}
        }
    }
}
