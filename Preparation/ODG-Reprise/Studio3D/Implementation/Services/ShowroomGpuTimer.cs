// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;
using static OpenDarkLivery.Candidate.Services.ShowroomGpuGl;

namespace OpenDarkLivery.Candidate.Services;

internal sealed unsafe class ShowroomGpuTimer : IDisposable
{
    private const int TimeElapsed = 0x88BF, Available = 0x8867, Result = 0x8866, Disjoint = 0x8FBB;
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Objects(int n, int* ids);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Result64(int id, int pname, ulong* result);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Result32(int id, int pname, uint* result);
    private readonly I2 _begin;
    private readonly I1 _end;
    private readonly Result32 _ready;
    private readonly Result64 _result;
    private readonly I2P? _integer;
    private readonly Objects _delete;
    private int _id;
    private bool _pending, _recording;
    internal double? Milliseconds { get; private set; }

    private ShowroomGpuTimer(Objects generate, Objects delete, I2 begin, I1 end, Result32 ready, Result64 result, I2P? integer)
    {
        (_delete, _begin, _end, _ready, _result, _integer) = (delete, begin, end, ready, result, integer);
        var id = 0;
        generate(1, &id);
        _id = id;
    }

    internal static ShowroomGpuTimer? TryCreate(GlInterface gl, bool gles)
    {
        if (gles && !gl.ContextInfo.Extensions.Contains("GL_EXT_disjoint_timer_query")) return null;
        var suffix = gles ? "EXT" : "";
        var integer = gles ? TryBind<I2P>(gl, "glGetIntegerv") : null;
        return TryBind<Objects>(gl, "glGenQueries" + suffix) is { } generate
            && TryBind<Objects>(gl, "glDeleteQueries" + suffix) is { } delete
            && TryBind<I2>(gl, "glBeginQuery" + suffix) is { } begin
            && TryBind<I1>(gl, "glEndQuery" + suffix) is { } end
            && TryBind<Result32>(gl, "glGetQueryObjectuiv" + suffix) is { } ready
            && TryBind<Result64>(gl, "glGetQueryObjectui64v" + suffix) is { } result
            ? new(generate, delete, begin, end, ready, result, integer) : null;
    }

    internal void Start()
    {
        if (_id == 0) return;
        if (_pending)
        {
            uint ready = 0;
            _ready(_id, Available, &ready);
            if (ready == 0) return;
            ulong time = 0;
            var disjoint = 0;
            _result(_id, Result, &time);
            _integer?.Invoke(Disjoint, &disjoint);
            Milliseconds = disjoint == 0 ? time / 1e6 : null;
            _pending = false;
        }
        _begin(TimeElapsed, _id);
        _recording = true;
    }

    internal void Stop()
    {
        if (!_recording) return;
        _end(TimeElapsed);
        _recording = false;
        _pending = true;
    }

    public void Dispose()
    {
        Stop();
        var id = _id;
        if (id != 0) _delete(1, &id);
        _id = 0;
    }
}
