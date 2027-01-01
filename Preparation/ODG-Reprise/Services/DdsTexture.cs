// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Services;

// The editable surface is the first 2D level. Keep the complete source independently of the RGBA view.
internal readonly record struct DdsTexture(int Width,int Height,int Levels,int Format,int Offset)
{
    internal static readonly string[] Outputs = ["R8G8B8A8_UNORM","R8G8B8A8_UNORM_SRGB","BC1_UNORM","BC1_UNORM_SRGB",
        "BC2_UNORM","BC2_UNORM_SRGB","BC3_UNORM","BC3_UNORM_SRGB","BC4_UNORM","BC5_UNORM","BC7_UNORM","BC7_UNORM_SRGB"];
    internal bool Srgb => Format is 29 or 72 or 75 or 78 or 91 or 93 or 99;
    internal string Label => Format switch {
        71 or 72=>"BC1",74 or 75=>"BC2",77 or 78=>"BC3",80 or 81=>"BC4",83 or 84=>"BC5",
        95 or 96=>"BC6H (HDR)",98 or 99=>"BC7",28 or 29=>"RGBA8",87 or 91=>"BGRA8", _=>"DDS"
    };
    internal static DdsTexture Inspect(ReadOnlySpan<byte> b)
    {
        static int At(ReadOnlySpan<byte> data,int pos)=>BinaryPrimitives.ReadInt32LittleEndian(data[pos..]);
        if(b.Length<128 || !b.StartsWith("DDS "u8) || At(b,4)!=124 || At(b,76)!=32)
            throw new InvalidDataException("En-tête DDS incomplet ou invalide.");
        int w=At(b,16),h=At(b,12),levels=At(b,28);
        int four=(At(b,80)&4)!=0?At(b,84):0;
        bool dx=four==0x30315844;
        if(w<=0 || h<=0 || (long)w*h>Array.MaxLength/4 || levels<0 || levels>1+System.Numerics.BitOperations.Log2((uint)Math.Max(w,h)))
            throw new InvalidDataException("Dimensions ou niveaux DDS invalides pour le tampon RGBA.");
        if((At(b,112)&0x20fe00)!=0 || At(b,24)>1 || dx && (b.Length<148 || At(b,132)!=3 || At(b,140)!=1 || (At(b,136)&4)!=0))
            throw new InvalidDataException("Choisissez une texture DDS 2D simple, sans cube, volume ni tableau.");
        int format=dx?At(b,128):four switch {
            0x31545844=>71,0x33545844=>74,0x35545844=>77,0x31495441 or 0x55344342=>80,0x32495441 or 0x55354342=>83,_=>0
        };
        return new(w,h,Math.Max(1,levels),format,dx?148:128);
    }

    internal static FileStream OpenTool()
    {
        var path=Path.Combine(AppContext.BaseDirectory,"DirectXTex","texconv.exe");
        if(!File.Exists(path))throw new IOException("Convertisseur DDS absent. Réinstallez OpenDarkLivery avec DirectXTex.");
        var file=File.OpenRead(path);
        try {
            if(Convert.ToHexString(SHA256.HashData(file))!="DCFDEC10244E02CF5037FBA089C55FB7E1326B1C8181742D77D15FA5CB5EEF06")
                throw new IOException("Version de texconv non reconnue. Utilisez la version Microsoft de mai 2026.");
            return file;
        } catch {file.Dispose();throw;}
    }

    private static void ConvertFile(Action<Stream> write,string format,int levels,Action<FileStream> read,CancellationToken token,
        int previewWidth=0,int previewHeight=0,bool unpremultiply=false)
    {
        using var tool=OpenTool();
        var dir=Directory.CreateTempSubdirectory("odl-dds-");
        try {
            var input=Path.Combine(dir.FullName,"source.dds");
            using(var file=File.Create(input))write(file);
            var output=Directory.CreateDirectory(Path.Combine(dir.FullName,"result"));
            var start=new ProcessStartInfo(tool.Name){WorkingDirectory=dir.FullName,UseShellExecute=false,CreateNoWindow=true};
            foreach(var arg in new[]{"-nologo","-m",levels.ToString(System.Globalization.CultureInfo.InvariantCulture),"-f",format,"-o",output.FullName})
                start.ArgumentList.Add(arg);
            if(format.StartsWith("R8",StringComparison.Ordinal))start.ArgumentList.Add("-dx10");
            if(previewWidth>0)
            {
                start.ArgumentList.Add("-w");start.ArgumentList.Add(previewWidth.ToString());
                start.ArgumentList.Add("-h");start.ArgumentList.Add(previewHeight.ToString());
            }
            if(unpremultiply)start.ArgumentList.Add("-demultiply");
            start.ArgumentList.Add(input);
            token.ThrowIfCancellationRequested();
            using var process=Process.Start(start)??throw new IOException("Décodeur DDS indisponible.");
            while(!process.WaitForExit(100))
                if(token.IsCancellationRequested){process.Kill();process.WaitForExit();token.ThrowIfCancellationRequested();}
            if(process.ExitCode!=0)throw new IOException("Conversion DDS impossible. Vérifiez le format et les données de la texture.");
            using var result=File.OpenRead(Path.Combine(output.FullName,"source.dds"));
            read(result);
        } finally {dir.Delete(true);}
    }

    internal static Document Import(string path,Stream stream,CancellationToken token,int previewWidth=0,int previewHeight=0)
    {
        Span<byte> header=stackalloc byte[148];
        var info=Inspect(header[..stream.ReadAtLeast(header,header.Length,false)]);
        stream.Position=0;
        var length=checked((int)stream.Length);
        bool preview=previewWidth>0 && previewHeight>0;
        var scale=preview?Math.Min(1,Math.Min((double)previewWidth/info.Width,(double)previewHeight/info.Height)):1;
        int w=Math.Max(1,(int)Math.Round(info.Width*scale)),h=Math.Max(1,(int)Math.Round(info.Height*scale));
        int size=checked(w*h*4);
        using var reservation=RasterMemoryBudget.Reserve(checked(2L*length+2L*size+4L*info.Width*info.Height),info.Width,info.Height);
        var source=preview?null:GC.AllocateUninitializedArray<byte>(length);
        if(source!=null)stream.ReadExactly(source);
        var rgba=GC.AllocateUninitializedArray<byte>(size);
        var premultiplied=info.Offset==148 ? (header[144]&7)==2 :
            header.Slice(84,4).SequenceEqual("DXT2"u8)||header.Slice(84,4).SequenceEqual("DXT4"u8);
        if(source!=null && info.Format is 28 or 29 && !premultiplied && info.Levels==1 &&
            length==148L+size && BinaryPrimitives.ReadInt32LittleEndian(header[20..])==w*4)
            source.AsSpan(148).CopyTo(rgba);
        else ConvertFile(s=>{if(source!=null)s.Write(source);else stream.CopyTo(s);},info.Srgb?Outputs[1]:Outputs[0],1,file=>{
            Span<byte> head=stackalloc byte[148];
            file.ReadExactly(head);
            var view=Inspect(head);
            if(view.Width!=w || view.Height!=h || view.Format is not (28 or 29) || file.Length!=148L+size)
                throw new InvalidDataException("Le décodage DDS a changé les dimensions ou le format de la surface.");
            file.ReadExactly(rgba);
        },token,preview?w:0,preview?h:0,premultiplied);
        var pixels=ImagePixels.TakeRgba(w,h,rgba,96,96,ImageDpiOrigin.Fallback,ImageDpiOrigin.Fallback,ImageOrientation.Normal);
        var doc=new Document{Title=Path.GetFileNameWithoutExtension(path),WidthMm=pixels.WidthMm,HeightMm=pixels.HeightMm};
        var shape=new ImageShape(pixels,new(doc.WidthMm/2,doc.HeightMm/2),name:doc.Title+" · "+info.Label)
            {DdsOriginal=source==null?null:new OdlAttachment(source)};
        shape.SetEmbedded(pixels,Path.GetFileName(path),DocumentFormat.Dds);
        doc.ActiveLayer.AddShape(shape);
        doc.ValidateImageImport();
        return doc;
    }

    internal static void Export(string path,int width,int height,byte[] rgba,string format,bool mips,bool replace)
    {
        if(!Array.Exists(Outputs,f=>f==format) || rgba.LongLength!=4L*width*height)throw new ArgumentException("Surface DDS invalide.");
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            void Write(Stream stream)
            {
                var header=new byte[148];
                void Set(int pos,int n)=>BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(pos),n);
                Set(0,0x20534444);Set(4,124);Set(8,0x100f);Set(12,height);Set(16,width);Set(20,width*4);Set(28,1);
                Set(76,32);Set(80,4);Set(84,0x30315844);Set(108,0x1000);
                Set(128,format.EndsWith("_SRGB",StringComparison.Ordinal)?29:28);Set(132,3);Set(140,1);Set(144,1);
                stream.Write(header);stream.Write(rgba);
            }
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                if(!mips && format.StartsWith("R8",StringComparison.Ordinal))Write(output);
                else ConvertFile(Write,format,mips?0:1,file=>{
                    Span<byte> head=stackalloc byte[148];
                    var result=Inspect(head[..file.ReadAtLeast(head,head.Length,false)]);
                    if(result.Width!=width || result.Height!=height)throw new IOException("Le format choisi impose d’autres dimensions. Choisissez RGBA8.");
                    file.Position=0;file.CopyTo(output);
                },default);
                output.Flush(true);
            }
            File.Move(temp,path,replace);
        } finally {File.Delete(temp);}
    }
}
