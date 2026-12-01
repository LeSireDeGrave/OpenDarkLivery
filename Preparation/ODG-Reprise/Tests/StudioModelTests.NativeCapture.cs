// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static bool CaptureNativeClient(Window window, string output)
    {
        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero || !ClientRect(handle, out var rect) || rect.Right <= 0 || rect.Bottom <= 0) return false;
        using var bitmap = new SKBitmap(new SKImageInfo(rect.Right, rect.Bottom, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var description = new NativeBitmapInfo { Size = 40, Width = rect.Right, Height = -rect.Bottom, Planes = 1, Bits = 32 };
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return false;
        var dib = CreateDIBSection(dc, ref description, 0, out var pixels, IntPtr.Zero, 0);
        var original = dib == IntPtr.Zero ? IntPtr.Zero : SelectObject(dc, dib);
        try
        {
            if (original == IntPtr.Zero || original == new IntPtr(-1) || !PrintWindow(handle, dc, 3)) return false;
            var bytes = new byte[bitmap.RowBytes * bitmap.Height];
            Marshal.Copy(pixels, bytes, 0, bytes.Length);
            var min = 255;
            var max = 0;
            for (var i = 0; i < bytes.Length; i += 4)
            {
                min = Math.Min(min, bytes[i]);
                max = Math.Max(max, bytes[i]);
                bytes[i + 3] = 255;
            }
            if (max - min < 32) return false;
            Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(output);
            png.SaveTo(file);
            return true;
        }
        finally
        {
            if (original != IntPtr.Zero && original != new IntPtr(-1)) SelectObject(dc, original);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, Horizontal, Vertical, Colors, Important, FirstColor;
    }
    [DllImport("user32.dll", EntryPoint = "GetClientRect")] private static extern bool ClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint options);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref NativeBitmapInfo info, uint colors,
        out IntPtr pixels, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
