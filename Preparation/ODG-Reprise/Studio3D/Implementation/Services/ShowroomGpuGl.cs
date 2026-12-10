// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;

namespace OpenDarkLivery.Candidate.Services;

internal sealed unsafe class ShowroomGpuGl(GlInterface gl)
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void I1(int a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void I2(int a, int b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void I2P(int a, int* value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void F2(int at, float a, float b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void F3(int at, float a, float b, float c);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void F4(int at, float a, float b, float c, float d);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void SubTexture(int target, int level, int x, int y,
        int width, int height, int format, int type, void* data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void ReadPixels(int x, int y, int width, int height,
        int format, int type, void* data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void BlendSeparate(int srcRgb, int dstRgb, int srcAlpha, int dstAlpha);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void Multisample(int target, int samples, int format, int width, int height);

    internal readonly I2P GetInteger = Bind<I2P>(gl, "glGetIntegerv");
    internal readonly F2 Uniform2 = Bind<F2>(gl, "glUniform2f");
    internal readonly F3 Uniform3 = Bind<F3>(gl, "glUniform3f");
    internal readonly F4 Uniform4 = Bind<F4>(gl, "glUniform4f");
    internal readonly I2 PixelStore = Bind<I2>(gl, "glPixelStorei");
    internal readonly I1 Mipmap = Bind<I1>(gl, "glGenerateMipmap");
    internal readonly SubTexture UploadRegion = Bind<SubTexture>(gl, "glTexSubImage2D");
    internal readonly ReadPixels Read = Bind<ReadPixels>(gl, "glReadPixels");
    internal readonly BlendSeparate Blend = Bind<BlendSeparate>(gl, "glBlendFuncSeparate");
    internal readonly Multisample? RenderbufferMultisample = TryBind<Multisample>(gl, "glRenderbufferStorageMultisample");

    internal int Integer(int name)
    {
        var value = 0;
        GetInteger(name, &value);
        return value;
    }

    private static T Bind<T>(GlInterface gl, string name) where T : Delegate =>
        TryBind<T>(gl, name) ?? throw new NotSupportedException($"Fonction graphique indisponible · {name}");

    internal static T? TryBind<T>(GlInterface gl, string name) where T : Delegate
    {
        var address = gl.GetProcAddress(name);
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
    }
}
