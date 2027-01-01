// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record PmrProfile() : LiveryGameProfile("pmr", "Project Motor Racing", "Paquet local PMR · parcours validés sur Porsche 911 GT3 Cup (992)")
{
    internal override bool CanExport => true;
    internal override bool CanInstall => true;
    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (PmrLivery.TemplateStem(project.Vehicle) == null || project.Width != 4096 || project.Height != 4096)
            errors.Add("Choisissez le guide de carrosserie du véhicule au format natif 4096 × 4096.");
        if (!project.LevelsPrepared) errors.Add("Confirmez la correspondance du guide avec la voiture dans l’atelier.");
    }
}

internal static class PmrLivery
{
    internal const string Ford = "ID_Ford_Falcon_FG_V8Supercar_2013";
    internal const string Holden = "ID_Holden_Commodore_VF_V8Supercar_2013";
    internal const string Porsche = "ID_Porsche_911_GT3_Cup_2022";
    internal const string Bmw = "ID_BMW_M4_GT3";
    private const string TemplateHash = "CF7C06FFB686347AC9E88A9E4C808B5C9DD8B6B573F0DB2D00BE36F45CC699B6";
    private const long MaxZip = 256L << 20;
    internal static string Resources => Path.Combine(CandidatePaths.DataDirectory, "workshop-resources", "PMR");
    internal static readonly Uri AusV8Source = new("https://projectmotorracing.com/mod.php?mod_id=355193");
    private static string ModelPath => Path.Combine(Resources, "PMR1_Ford_Falcon_Livery_Template.zip");

    internal static bool ValidModel(string path)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        return stream.Length <= MaxZip && Convert.ToHexString(SHA256.HashData(stream)) == TemplateHash;
    }

    internal static void ImportModel(string path)
    {
        if (!ValidModel(path)) throw new InvalidDataException("Choisissez le ZIP original AusV8 de Straight4, sans le décompresser.");
        if (ValidModel(ModelPath)) return;
        Directory.CreateDirectory(Resources);
        var temp = ModelPath + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(path, temp);
            if (!ValidModel(temp)) throw new IOException("Copie du modèle AusV8 incomplète.");
            if (File.Exists(ModelPath)) File.Replace(temp, ModelPath, temp + ".bak");
            else File.Move(temp, ModelPath);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static (XDocument Definition, string Arm) StockFiles(string vehicle, string? selectedRoot = null)
    {
        var root = selectedRoot ?? WorkshopCatalog.InstalledRoot(LiveryGames.Get("pmr"))
            ?? throw new IOException("Localisez Project Motor Racing dans l’assistant de configuration.");
        var stem = vehicle[3..];
        var car = Path.Combine(root, "data", "vehicles", stem);
        var definition = XDocument.Load(Path.Combine(car, "data", "liveries", stem + "_livery1.xml"));
        var material = (string?)definition.Root?.Element("parameters")?.Elements("parameter")
            .SingleOrDefault(p => (string?)p.Attribute("name") == "MaterialSwap")?.Attribute("value");
        if (material == null || !Regex.IsMatch(material, @"^[A-Za-z0-9_]+$"))
            throw new InvalidDataException("Matériau d’origine PMR invalide.");
        var arm = Path.Combine(car, "Liveries", material + "_arm.dds");
        using var stream = File.OpenRead(arm);
        Span<byte> header = stackalloc byte[148];
        DdsTexture.Inspect(header[..stream.ReadAtLeast(header, header.Length, false)]);
        return (definition, arm);
    }

    internal static string? MissingRequirement(string vehicle, string? selectedRoot = null)
    {
        try
        {
            using var tool = DdsTexture.OpenTool();
            if (vehicle is Porsche or Bmw) StockFiles(vehicle, selectedRoot);
            else if (!ValidModel(ModelPath)) return "Importez le ZIP AusV8 de Straight4 dans Configuration → Ressources → Project Motor Racing.";
            return null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or InvalidOperationException)
        {
            return e is FileNotFoundException or DirectoryNotFoundException or XmlException or InvalidOperationException
                ? "Vérifiez les fichiers de la voiture et ses matériaux dans l’installation PMR." : e.Message;
        }
    }

    // Empreintes des guides GIANTS 2.4 de référence. Un autre guide reste associable manuellement.
    internal static bool IsReferenceGuide(string vehicle, string path)
    {
        var hash = vehicle switch
        {
            Porsche => "C80A6607FD432C031083B693EEA432FE03FB375D17136A8DBEFF380E8321686B",
            Bmw => "7799AAE7286B6E61E9B422AABD8C1D085E5582077821FA45CF157FB196D04EBA",
            Ford => "DC1132D3BDB5D267F9FE7DBF192D0228EBA0249A9719A21E30FC7DA05919072B",
            Holden => "DDBCB30C88A187BD164B22571028C585DBD3DF6B09041A739AAC87055962D78E",
            _ => null
        };
        return hash != null && new WorkshopAsset(path, hash, "GIANTS 2.4").Matches();
    }

    internal static string Mods => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "ProjectMotorRacing", "mods");
    internal static string? TemplateStem(string vehicle) => vehicle switch
    {
        Ford => "ford_falcon_fg_template",
        Holden => "Holden_Commodore_VF_V8Supercar_2013_termplate",
        Porsche => "Porsche_911_GT3_Cup_2022",
        Bmw => "BMW_M4_GT3",
        _ => null
    };
    internal static void CheckMods(string folder)
    {
        var dir = new DirectoryInfo(folder);
        if (!dir.Exists || !dir.Name.Equals("mods", StringComparison.OrdinalIgnoreCase) || dir.Parent == null ||
            !File.Exists(Path.Combine(dir.Parent.FullName, "gameSettings.xml")) ||
            !dir.Parent.Name.Equals("ProjectMotorRacing", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Sélectionnez le dossier mods du profil utilisateur ProjectMotorRacing.");
        LiveryDelivery.CheckDirectory(folder);
    }

    internal sealed record Skin(string Vehicle, string Name, string Xml, string Body, string Thumbnail);
    internal sealed record Package(string FileName, byte[] Bytes, Skin[] Skins);

    private static XDocument Xml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1024 * 1024 });
        return XDocument.Load(reader);
    }
    private static string SafePath(string path)
    {
        if (path.Length > 240 || path.Split('/').Any(s => s is "" or "." or ".." || s.EndsWith('.') || s.EndsWith(' ') ||
                s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || s.Contains('\\') || s.Contains(':')))
            throw new InvalidDataException("Chemin de ressource PMR invalide.");
        return path;
    }
    private static ZipArchiveEntry Entry(ZipArchive zip, string path) =>
        zip.GetEntry(SafePath(path)) ?? throw new InvalidDataException("Ressource PMR absente : " + path);
    private static void CheckDds(ZipArchive zip,string path)
    {
        using var stream = Entry(zip,path).Open();
        Span<byte> header = stackalloc byte[128];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual("DDS "u8) || BinaryPrimitives.ReadInt32LittleEndian(header[4..]) != 124 ||
            BinaryPrimitives.ReadInt32LittleEndian(header[12..]) is < 1 or > 16384 ||
            BinaryPrimitives.ReadInt32LittleEndian(header[16..]) is < 1 or > 16384)
            throw new InvalidDataException("En-tête DDS invalide : "+path);
    }
    private static byte[] Read(ZipArchiveEntry e)
    {
        using var input = e.Open();
        using var output = new MemoryStream(checked((int)e.Length));
        input.CopyTo(output);
        return output.ToArray();
    }
    internal static Package? Open(string path)
    {
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return null;
        using var file = File.OpenRead(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
        if (zip.GetEntry("modDesc.xml") is not { } descriptor) return null;
        var root = Xml(descriptor).Root;
        if ((string?)root?.Attribute("titleId") != "pmr1") return null;
        if ((string?)root.Element("type") != "Livery") throw new InvalidDataException("Ce mod PMR ne contient pas une livrée.");
        if (file.Length > MaxZip || zip.Entries.Count > 4096 || zip.Entries.Any(e => e.Length > 128L << 20) ||
            zip.Entries.Sum(e => e.Length) > 1024L << 20) throw new InvalidDataException("Paquet PMR trop volumineux.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries)
        {
            var name = SafePath(e.FullName.TrimEnd('/'));
            if (!paths.Add(name) || e.Name.Length != 0 && Path.GetExtension(name).ToLowerInvariant() is not (".xml" or ".dds" or ".png" or ".jpg" or ".psd" or ".txt"))
                throw new InvalidDataException("Seuls les paquets de livrées passifs sans doublons sont pris en charge.");
        }
        if (root.Name != "modDesc" || root.Elements().Any(e => e.Name.LocalName is not ("author" or "version" or "title" or "type" or "description"
                or "manufacturer" or "changelog" or "iconFilename" or "multiplayer" or "storeItems" or "l10n" or "liveries")) ||
            root.Element("storeItems")?.HasElements == true)
            throw new InvalidDataException("Le paquet déclare d’autres contenus qu’une livrée.");
        CheckDds(zip,(string?)root.Element("iconFilename") ?? "");
        var skins = root.Element("liveries")?.Elements("xml").Select(e =>
        {
            var xml = SafePath((string?)e.Attribute("path") ?? "");
            var parameters = Xml(Entry(zip,xml)).Root?.Element("parameters")?.Elements("parameter")
                .ToDictionary(p => (string)p.Attribute("name")!, p => (string)p.Attribute("value")!) ?? throw new InvalidDataException("Paramètres de livrée absents.");
            var marker = xml.LastIndexOf("data/liveries/",StringComparison.Ordinal);
            if (marker < 0 || marker > 0 && xml[marker-1] != '/') throw new InvalidDataException("Arborescence de livrée non reconnue.");
            var prefix = xml[..marker];
            var body = prefix + parameters["MaterialBasePath"].TrimEnd('/') + "/" + parameters["MaterialSwap"];
            CheckDds(zip,body+"_alb.dds");
            CheckDds(zip,body+"_arm.dds");
            foreach (var (swap,basePath) in new[] { ("BannerSwap","BannerBasePath"), ("BannerSwapInterior","BannerBasePath"), ("WheelSwap","WheelSwapBasePath") })
                if (parameters.TryGetValue(swap,out var texture) && texture.Length>0 && parameters.TryGetValue(basePath,out var directory))
                {
                    if (directory.StartsWith("$data/",StringComparison.Ordinal))
                    {
                        // PMR can resolve stock materials from the current vehicle.
                        var stock = "$data/vehicles/" + prefix + "Liveries/";
                        if (!directory.Equals(stock,StringComparison.OrdinalIgnoreCase) ||
                            !Regex.IsMatch(texture, @"^[A-Za-z0-9_]+$"))
                            throw new InvalidDataException("Référence de matériau natif PMR non reconnue.");
                        continue;
                    }
                    var material = prefix + directory.TrimEnd('/') + "/" + texture;
                    CheckDds(zip,material+"_alb.dds");
                    CheckDds(zip,material+"_arm.dds");
                }
            var thumb = prefix+"data/thumbnails/"+parameters["ID"]+".dds";
            CheckDds(zip,thumb);
            return new Skin(parameters["VehicleId"],parameters["Name"],xml,body+"_alb.dds",thumb);
        }).ToArray();
        if (skins == null || skins.Length == 0) throw new InvalidDataException("Aucune livrée déclarée.");
        var filename = Path.GetFileName(path);
        if (!Regex.IsMatch(filename, @"^[A-Za-z][A-Za-z0-9_]*\.[zZ][iI][pP]$")) throw new IOException("Utilisez un nom de ZIP PMR composé de lettres, chiffres et caractères soulignés.");
        file.Position = 0;
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        return new(filename,bytes,skins);
    }

    private enum TextureRole { Body, Thumbnail, Icon, Preview }
    private static byte[] ConvertTexture(byte[] bytes, TextureRole role)
    {
        var decode = role == TextureRole.Preview;
        using var trusted = DdsTexture.OpenTool();
        var exe = trusted.Name;
        var dir = Directory.CreateTempSubdirectory("odl-pmr-");
        try
        {
            var path = Path.Combine(dir.FullName,decode ? "texture.dds" : "texture.png");
            File.WriteAllBytes(path,bytes);
            var start = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=dir.FullName };
            string[] options = role switch
            {
                TextureRole.Preview => ["-ft","png","-w","320","-h","160"],
                TextureRole.Thumbnail => ["-f","BC7_UNORM","-m","0","-w","2048","-h","1024","-nogpu","-bc","q"],
                TextureRole.Icon => ["-f","BC1_UNORM","-m","0","-w","512","-h","512"],
                _ => ["-f","BC7_UNORM","-m","0","-nogpu","-bc","q"]
            };
            foreach (var arg in options) start.ArgumentList.Add(arg);
            start.ArgumentList.Add(path);
            using var process = Process.Start(start) ?? throw new IOException("Conversion DDS indisponible.");
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException("Conversion DDS impossible.");
            return File.ReadAllBytes(Path.Combine(dir.FullName,decode ? "texture.png" : "texture.dds"));
        }
        finally { dir.Delete(true); }
    }
    internal static byte[] Preview(Package package, Skin skin)
    {
        using var zip = new ZipArchive(new MemoryStream(package.Bytes,false));
        return ConvertTexture(Read(Entry(zip,skin.Thumbnail)),TextureRole.Preview);
    }

    internal static Package Create(string vehicle, Guid project, string title, byte[] rgba)
    {
        if (TemplateStem(vehicle) == null || rgba.Length != 4096*4096*4) throw new InvalidDataException("Atlas PMR invalide.");
        var stock = vehicle == Porsche || vehicle == Bmw;
        Package? template = null;
        if (!stock)
        {
            template = Open(ModelPath) ?? throw new IOException("Paquet modèle AusV8 requis.");
            if (Convert.ToHexString(SHA256.HashData(template.Bytes)) != TemplateHash) throw new IOException("Version du modèle AusV8 non reconnue.");
        }
        var skin = template?.Skins.Single(s => s.Vehicle == vehicle);
        var id = "odl_"+project.ToString("N");
        var name = string.IsNullOrWhiteSpace(title) ? "Livrée ODL" : title.Trim();
        var stem = stock ? vehicle[3..] : skin!.Xml[..skin.Xml.IndexOf("/data/",StringComparison.Ordinal)];
        var xmlPath = stem+"/data/liveries/"+id+".xml";
        var thumbPath = stem+"/data/thumbnails/"+id+".dds";
        var material = stem+"/liveries/"+id;
        var png = LiveryTextures.EncodePng(4096,4096,rgba);
        using var src = template == null ? null : new ZipArchive(new MemoryStream(template.Bytes,false));
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output,ZipArchiveMode.Create,true))
        {
            void Put(string path,byte[] data)
            {
                using var stream = zip.CreateEntry(path,CompressionLevel.Fastest).Open();
                stream.Write(data);
            }
            void PutXml(string path,XDocument doc)
            {
                using var stream = zip.CreateEntry(path).Open();
                doc.Save(stream);
            }
            var desc = src != null ? Xml(Entry(src,"modDesc.xml")) : new XDocument(
                new XElement("modDesc",new XAttribute("titleId","pmr1"),new XAttribute("descVersion","0"),
                    new XElement("author"),new XElement("version"),new XElement("title"),new XElement("type","Livery"),
                    new XElement("liveries"),new XElement("description"),new XElement("iconFilename","icon.dds"),
                    new XElement("multiplayer",new XAttribute("supported","true")),new XElement("storeItems"),new XElement("l10n")));
            var root = desc.Root!;
            root.Element("title")!.ReplaceNodes(new XElement("en",name));
            root.Element("description")!.ReplaceNodes(new XElement("en","Mod for Project Motor Racing · "+name+" · Straight4 Studios."));
            root.Element("author")!.Value="ODL";
            root.Element("version")!.Value="1.0.0.0";
            root.Element("liveries")!.ReplaceNodes(new XElement("xml",new XAttribute("path",xmlPath)));
            PutXml("modDesc.xml",desc);
            XDocument definition;
            byte[] armData;
            if (stock)
            {
                var files = StockFiles(vehicle);
                definition = files.Definition;
                var parameters = definition.Root!.Element("parameters")!;
                armData = File.ReadAllBytes(files.Arm);
                foreach (var (key,value) in new[] { ("VehicleId",vehicle), ("MaterialBasePath","liveries/"), ("BannerBasePath","$data/vehicles/"+stem+"/Liveries/") })
                    parameters.AddFirst(new XElement("parameter",new XAttribute("name",key),new XAttribute("type","string"),new XAttribute("value",value)));
            }
            else
            {
                definition = Xml(Entry(src!,skin!.Xml));
                armData = Read(Entry(src!,skin.Body[..^8]+"_arm.dds"));
            }
            foreach (var p in definition.Root!.Element("parameters")!.Elements("parameter"))
            {
                if ((string?)p.Attribute("name") == "ID") p.SetAttributeValue("value",id);
                if ((string?)p.Attribute("name") == "Name") p.SetAttributeValue("value",name);
                if ((string?)p.Attribute("name") == "MaterialSwap") p.SetAttributeValue("value",id);
            }
            PutXml(xmlPath,definition);
            Put(material+"_alb.dds",ConvertTexture(png,TextureRole.Body));
            Put(material+"_arm.dds",armData);
            Put(thumbPath,ConvertTexture(png,TextureRole.Thumbnail));
            Put("icon.dds",ConvertTexture(png,TextureRole.Icon));
            if (skin != null && src != null)
                foreach (var e in src.Entries.Where(e => e.Name.Length > 0 && e.FullName.StartsWith(stem+"/",StringComparison.Ordinal)))
                    if (e.FullName!=skin.Xml && e.FullName!=skin.Body && e.FullName!=skin.Body[..^8]+"_arm.dds" && e.FullName!=skin.Thumbnail) Put(e.FullName,Read(e));
        }
        return new("PMR1_"+id+".zip",output.ToArray(),[new(vehicle,name,xmlPath,material+"_alb.dds",thumbPath)]);
    }
}
