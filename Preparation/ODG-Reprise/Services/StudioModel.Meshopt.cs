// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    private const string MeshoptExtension = "EXT_meshopt_compression";

    private void DecodeMeshoptViews(JsonObject root)
    {
        var compressed = Array(root, "bufferViews").OfType<JsonObject>()
            .Where(view => (view["extensions"] as JsonObject)?[MeshoptExtension] != null).ToArray();
        if (compressed.Length == 0) return;
        using var budget = RasterMemoryBudget.Reserve(compressed.Sum(view => Math.Max(0L, I(view["byteLength"], -1))) * 2);
        var buffers = _buffers.ToList();
        foreach (var view in compressed)
        {
            var extensions = view["extensions"]!.AsObject();
            var codec = extensions[MeshoptExtension]!.AsObject();
            var count = I(codec["count"], -1);
            var stride = I(codec["byteStride"], -1);
            var buffer = I(codec["buffer"], -1);
            var offset = I(codec["byteOffset"]);
            var size = I(codec["byteLength"], -1);
            var length = I(view["byteLength"], -1);
            var mode = S(codec["mode"]) switch { "ATTRIBUTES" => 0, "TRIANGLES" => 1, "INDICES" => 2, _ => -1 };
            var filter = S(codec["filter"], "NONE") switch
            {
                "NONE" => 0, "OCTAHEDRAL" when stride is 4 or 8 => 1, "QUATERNION" when stride == 8 => 2,
                "EXPONENTIAL" when stride % 4 == 0 => 3, _ => -1
            };
            if (count < 1 || size < 1 || length < 1 || (long)count * stride != length || length > System.Array.MaxLength
                || (uint)buffer >= _buffers.Length || offset < 0 || offset > _buffers[buffer].Length - size
                || mode < 0 || filter < 0 || (mode == 0 ? stride % 4 != 0 || stride is < 4 or > 256
                    : stride is not (2 or 4) || filter != 0 || mode == 1 && count % 3 != 0))
                throw new InvalidDataException("Bloc glTF meshopt invalide.");
            var output = new byte[length];
            var data = _buffers[buffer].AsSpan(offset, size);
            unsafe
            {
                fixed (byte* destination = output, source = data)
                    if (MeshoptNative.Decode(destination, count, stride, source, size, mode, filter) != 0)
                        throw new InvalidDataException("Le bloc meshopt glTF n’a pas pu être décodé.");
            }
            view["buffer"] = buffers.Count;
            view["byteOffset"] = 0;
            extensions.Remove(MeshoptExtension);
            if (extensions.Count == 0) view.Remove("extensions");
            buffers.Add(output);
        }
        _buffers = buffers.ToArray();
        var definitions = EnsureArray(root, "buffers");
        definitions.Clear();
        foreach (var buffer in _buffers)
            definitions.Add(new JsonObject { ["byteLength"] = buffer.Length });
        foreach (var key in new[] { "extensionsUsed", "extensionsRequired" })
            if (root[key] is JsonArray keys)
                for (var i = keys.Count - 1; i >= 0; i--)
                    if (S(keys[i]) == MeshoptExtension) keys.RemoveAt(i);
    }
}

internal static partial class MeshoptNative
{
    [LibraryImport("runtimes/win-x64/native/OdlMeshNative.dll", EntryPoint = "OdlDecodeMeshopt")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static unsafe partial int Decode(byte* output, int count, int stride, byte* input, int length, int mode, int filter);
}
