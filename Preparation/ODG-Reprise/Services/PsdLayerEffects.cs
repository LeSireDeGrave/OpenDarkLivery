// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OpenDarkLivery.Candidate.Services;

internal readonly record struct ArtworkColorOverlay(byte Red, byte Green, byte Blue, double Opacity)
{
    internal void Apply(Span<byte> rgba, ReadOnlySpan<byte> mask = default)
    {
        for (var i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i + 3] == 0) continue;
            var amount = mask.IsEmpty ? Opacity : Opacity * mask[i / 4] / 255;
            rgba[i] = Mix(rgba[i], Red, amount);
            rgba[i + 1] = Mix(rgba[i + 1], Green, amount);
            rgba[i + 2] = Mix(rgba[i + 2], Blue, amount);
        }
    }

    private static byte Mix(byte source, byte target, double amount) =>
        (byte)Math.Round(source + (target - source) * amount);
}

internal static class PsdLayerEffects
{
    // The lfx2 descriptor has priority over the backward-compatible lrFX copy.
    internal static bool TryRead(byte[] data, out ArtworkColorOverlay? overlay, out bool omitted)
    {
        overlay = null;
        omitted = true;
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var reader = new DescriptorReader(stream);
            if (reader.Int() != 0 || reader.Int() != 16) return false;
            var root = reader.ReadDescriptor(0);
            if (root.GetValueOrDefault("masterFXSwitch") is false) { omitted = false; return true; }
            var solid = root.GetValueOrDefault("SoFi") as Dictionary<string, object>;
            omitted = root.Where(pair => pair.Key != "SoFi").Any(pair => HasEnabledEffect(pair.Value));
            if (solid == null || solid.GetValueOrDefault("enab") is false) return true;
            if (solid.GetValueOrDefault("enab") is not true
                || solid.GetValueOrDefault("Md  ") is not "Nrml"
                || solid.GetValueOrDefault("Clr ") is not Dictionary<string, object> color
                || !Component(color, "Rd  ", out var red) || !Component(color, "Grn ", out var green)
                || !Component(color, "Bl  ", out var blue)
                || solid.GetValueOrDefault("Opct") is not UnitValue { Unit: "#Prc", Value: >= 0 and <= 100 } opacity)
            {
                omitted = true;
                return true;
            }
            overlay = new(red, green, blue, opacity.Value / 100);
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException) { return false; }
    }

    private static bool HasEnabledEffect(object value) => value switch
    {
        Dictionary<string, object> effect => effect.GetValueOrDefault("enab") is true,
        object[] effects => effects.Any(HasEnabledEffect),
        _ => false
    };

    private static bool Component(Dictionary<string, object> color, string name, out byte component)
    {
        component = 0;
        if (color.GetValueOrDefault(name) is not double value || value is not (>= 0 and <= 255)) return false;
        component = (byte)Math.Round(value);
        return true;
    }

    private readonly record struct UnitValue(string Unit, double Value);

    private sealed class DescriptorReader(Stream stream) : BinaryReader(stream)
    {
        private int _remaining = 4096;

        internal int Int()
        {
            Span<byte> bytes = stackalloc byte[4];
            BaseStream.ReadExactly(bytes);
            return BinaryPrimitives.ReadInt32BigEndian(bytes);
        }

        private double Double()
        {
            Span<byte> bytes = stackalloc byte[8];
            BaseStream.ReadExactly(bytes);
            return BinaryPrimitives.ReadDoubleBigEndian(bytes);
        }

        private string Id()
        {
            var length = Int();
            return Encoding.ASCII.GetString(Bytes(length == 0 ? 4 : length));
        }

        private byte[] Bytes(int length)
        {
            if (length is < 0 or > 65536) throw new InvalidDataException();
            var data = new byte[length];
            BaseStream.ReadExactly(data);
            return data;
        }

        private void SkipText()
        {
            var units = Int();
            if (units is < 0 or > 32768) throw new InvalidDataException();
            Bytes(units * 2);
        }

        internal Dictionary<string, object> ReadDescriptor(int depth)
        {
            SkipText();
            Id();
            var count = Count();
            var items = new Dictionary<string, object>(count, StringComparer.Ordinal);
            for (var i = 0; i < count; i++) items[Id()] = ReadValue(depth + 1);
            return items;
        }

        private int Count()
        {
            var count = Int();
            if (count < 0 || count > _remaining) throw new InvalidDataException();
            _remaining -= count;
            return count;
        }

        private object ReadValue(int depth)
        {
            if (depth > 12) throw new InvalidDataException();
            switch (Encoding.ASCII.GetString(Bytes(4)))
            {
                case "Objc": return ReadDescriptor(depth);
                case "VlLs":
                    var list = new object[Count()];
                    for (var i = 0; i < list.Length; i++) list[i] = ReadValue(depth + 1);
                    return list;
                case "bool": return ReadByte() != 0;
                case "long": return Int();
                case "doub": return Double();
                case "UntF": return new UnitValue(Encoding.ASCII.GetString(Bytes(4)), Double());
                case "enum": Id(); return Id();
                case "TEXT": SkipText(); return "";
                default: throw new InvalidDataException();
            }
        }
    }
}
