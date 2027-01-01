// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Buffers.Binary;
using System.Linq;
using System.Text.Json;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record UvFile(string Path,long Stamp,long Length,string Hash,int Width,int Height);
internal sealed record UvLibrary(string[] Sources,UvFile[] Items,string[] Favorites)
{
    private static readonly object Gate=new();
    internal static readonly IEqualityComparer<string> PathIdentity=new UvPathComparer();

    // Exact paths need no I/O. For a case collision, consult the directory that
    // owns each differing component (including case-sensitive Windows directories).
    private sealed class UvPathComparer : IEqualityComparer<string>
    {
        public int GetHashCode(string path)=>StringComparer.OrdinalIgnoreCase.GetHashCode(Path.GetFullPath(path));
        public bool Equals(string? left,string? right)
        {
            if(left==null||right==null)return left==right;
            left=Path.GetFullPath(left);
            right=Path.GetFullPath(right);
            if(left==right)return true;
            if(!StringComparer.OrdinalIgnoreCase.Equals(left,right))return false;
            if(!Path.Exists(left)||!Path.Exists(right))return false;
            var parent=Path.GetPathRoot(left)!;
            var otherRoot=Path.GetPathRoot(right)!;
            if(parent!=otherRoot && !(OperatingSystem.IsWindows()&&parent.Length==3&&parent[1]==':'))return false;
            var first=left[parent.Length..].Split(Path.DirectorySeparatorChar);
            var second=right[otherRoot.Length..].Split(Path.DirectorySeparatorChar);
            try{
                for(int i=0;i<first.Length;i++){
                    if(first[i]!=second[i]){
                        var matches=Directory.EnumerateFileSystemEntries(parent)
                            .Count(p=>StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(p),first[i]));
                        if(matches!=1)return false;
                    }
                    parent=Path.Combine(parent,first[i]);
                }
                return true;
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
        }
    }
    private static string Store=>Path.Combine(CandidatePaths.DataDirectory,"uv-library-v1.json");
    private static UvLibrary Read()=>File.Exists(Store)
        ?JsonSerializer.Deserialize<UvLibrary>(File.ReadAllBytes(Store))??throw new InvalidDataException("Index UV invalide.")
        :new([],[],[]);
    private void Save()
    {
        Directory.CreateDirectory(CandidatePaths.DataDirectory);
        var temp=Store+"."+Guid.NewGuid().ToString("N");
        try{File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));File.Move(temp,Store,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Star(string hash,bool on)
    {
        lock(Gate)
        {
            var data=Read();
            var favorites=data.Favorites.ToHashSet();
            if(on)favorites.Add(hash);else favorites.Remove(hash);
            (data with{Favorites=favorites.ToArray()}).Save();
        }
    }
    internal static string[] AvailablePng()
    {
        lock(Gate)return Read().Items.Where(i=>i.Width==i.Height && i.Width>0 &&
            i.Path.EndsWith(".png",StringComparison.OrdinalIgnoreCase) && File.Exists(i.Path))
            .DistinctBy(i=>i.Hash).Select(i=>i.Path).ToArray();
    }
    internal static string[] KnownPaths()
    {
        lock(Gate)
        {
            var data=Read();
            return data.Sources.Concat(data.Items.Select(item=>item.Path)).Distinct(PathIdentity).ToArray();
        }
    }
    internal static (int Width, int Height) Dimensions(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24];
        stream.ReadExactly(header);
        if (header[..4].SequenceEqual("8BPS"u8))
            return (BinaryPrimitives.ReadInt32BigEndian(header[18..]), BinaryPrimitives.ReadInt32BigEndian(header[14..]));
        if (header[..9].SequenceEqual("gimp xcf "u8))
            return (BinaryPrimitives.ReadInt32BigEndian(header[14..]), BinaryPrimitives.ReadInt32BigEndian(header[18..]));
        return WorkshopCatalog.PngDimensions(path);
    }
    internal static UvLibrary Scan(IEnumerable<string> paths,IEnumerable<string> known,
        System.Threading.CancellationToken cancel = default, bool importsOnly = false)
    {
        lock(Gate)
        {
            var data=Read();
            var comparer=PathIdentity;
            var sources=data.Sources.Concat(paths).Distinct(comparer).ToArray();
            var items=new Dictionary<string,UvFile>(comparer);
            foreach(var item in data.Items)items.TryAdd(item.Path,item);
            var seen=new HashSet<string>(comparer);
            void Add(string path)
            {
                cancel.ThrowIfCancellationRequested();
                if(!seen.Add(path)||Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".psd" or ".xcf"))return;
                try
                {
                    var file=new FileInfo(path);
                    if(!file.Exists)return;
                    var stamp=file.LastWriteTimeUtc.Ticks;
                    if(!importsOnly && items.TryGetValue(path,out var old)&&old.Stamp==stamp&&old.Length==file.Length&&old.Width>0&&old.Height>0)return;
                    var asset=WorkshopAsset.Read(path,"Personnel");
                    var size=Dimensions(path);
                    items[path]=new(path,stamp,file.Length,asset.Sha256,size.Width,size.Height);
                }
                catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {System.Diagnostics.Trace.TraceWarning("Gabarit inaccessible. {0}",e.Message);}
            }
            foreach(var path in importsOnly ? paths : known.Concat(sources))
            {
                if(!Directory.Exists(path)){Add(path);continue;}
                foreach(var file in Directory.EnumerateFiles(path,"*",new EnumerationOptions{RecurseSubdirectories=true,
                    IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}))Add(file);
            }
            var result=new UvLibrary(sources,items.Values.ToArray(),data.Favorites);
            cancel.ThrowIfCancellationRequested();
            if(!data.Sources.SequenceEqual(sources)||!data.Items.SequenceEqual(result.Items))result.Save();
            return result;
        }
    }
}
