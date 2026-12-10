// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.OpenGL;
using OpenDarkLivery.Candidate.Core;
using static Avalonia.OpenGL.GlConsts;

namespace OpenDarkLivery.Candidate.Services;

internal sealed unsafe class ShowroomGpuBackend : IDisposable
{
    private const int ArrayBuffer = 0x8892, ElementBuffer = 0x8893, StaticDraw = 0x88E4;
    private const int Rgba8 = 0x8058, Srgb8Alpha8 = 0x8C43, R8 = 0x8229, Red = 0x1903, Rgb16f = 0x881B;
    private const int ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9, Depth24 = 0x81A6;
    private const int GL_BLEND = 0x0BE2, GL_RGB = 0x1907, GL_LEQUAL = 0x0203, GL_SRC_ALPHA = 0x0302;
    private const int GL_ONE_MINUS_SRC_ALPHA = 0x0303, GL_ONE = 1, GL_UNSIGNED_INT = 0x1405;
    private readonly GlInterface _gl;
    private readonly ShowroomGpuGl _extra;
    private readonly LiveryObjMesh _mesh;
    private readonly Dictionary<string, int> _uniforms = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Type, int Id), Resident> _textures = [];
    private int _program, _vao, _vbo, _ebo;
    private GpuShowroomMesh? _geometry;
    private readonly Target _draw;
    private readonly Target _resolved;
    private readonly ShowroomGpuTimer? _timer;
    private int _textureUploads, _regionUploads, _meshUploads;

    internal int MaxTexture { get; }
    internal int MaxTarget { get; }
    internal int MaxSamples { get; }
    internal string Renderer => _gl.Renderer ?? "Pilote sans nom de GPU";
    internal string Vendor => _gl.Vendor ?? "";
    internal string Version => _gl.Version ?? "";
    internal long? AvailableVideoBytes => _gl.ContextInfo.Extensions.Contains("GL_NVX_gpu_memory_info")
        ? _extra.Integer(0x9049) is > 0 and var kib ? kib * 1024L : null
        : _gl.ContextInfo.Extensions.Contains("GL_ATI_meminfo") ? AtiFree() : null;
    internal double? GpuMilliseconds => _timer?.Milliseconds;
    internal bool Software => new[] { "swiftshader", "warp", "basic render", "llvmpipe", "softpipe", "software rasterizer", "gdi generic" }
        .Any(name => Renderer.Contains(name, StringComparison.OrdinalIgnoreCase));
    internal (int Mesh, int Full, int Partial) Uploads => (_meshUploads, _textureUploads, _regionUploads);

    internal ShowroomGpuBackend(GlInterface gl, LiveryObjMesh mesh, bool gles)
    {
        _gl = gl;
        _mesh = mesh;
        _extra = new(gl);
        MaxTexture = _extra.Integer(0x0D33);
        var viewport = stackalloc int[2];
        _extra.GetInteger(0x0D3A, viewport);
        MaxTarget = Math.Min(MaxTexture, Math.Min(_extra.Integer(0x84E8), Math.Min(viewport[0], viewport[1])));
        MaxSamples = _extra.RenderbufferMultisample != null ? _extra.Integer(0x8D57) : 1;
        if (MaxTarget <= 0) throw new NotSupportedException("Le pilote ne fournit aucun framebuffer 3D utilisable.");
        _draw = new(this);
        _resolved = new(this);
        var header = gles ? "#version 300 es\nprecision highp float;\nprecision highp int;\n" : "#version 330 core\n";
        try
        {
            _timer = ShowroomGpuTimer.TryCreate(gl, gles);
            _program = CreateProgram(header);
            _vao = gl.GenVertexArray();
            _vbo = gl.GenBuffer();
            _ebo = gl.GenBuffer();
            gl.UseProgram(_program);
            var samplers = new[] { "paintTex", "baseTex", "metalTex", "normalTex", "aoTex", "emissionTex",
                "opacityTex", "hdriTex", "selectionTex", "islandsTex", "coatTex", "coatRoughnessTex" };
            for (var unit = 0; unit < samplers.Length; unit++) I(samplers[unit], unit);
            Check("initialisation OpenGL");
        }
        catch { Dispose(); throw; }
    }

    private long? AtiFree()
    {
        var values = stackalloc int[4];
        _extra.GetInteger(0x87FC, values);
        return values[0] > 0 ? values[0] * 1024L : null;
    }

    private int CreateProgram(string header)
    {
        var vertex = _gl.CreateShader(GL_VERTEX_SHADER);
        var fragment = _gl.CreateShader(GL_FRAGMENT_SHADER);
        var program = _gl.CreateProgram();
        try
        {
            var message = _gl.CompileShaderAndGetError(vertex, header + ShowroomGpuShaders.Vertex)
                ?? _gl.CompileShaderAndGetError(fragment, header + ShowroomGpuShaders.Fragment);
            if (message != null) throw new InvalidOperationException("Compilation GLSL · " + message);
            _gl.AttachShader(program, vertex);
            _gl.AttachShader(program, fragment);
            if (_gl.LinkProgramAndGetError(program) is { } error) throw new InvalidOperationException("Édition des liens GLSL · " + error);
            return program;
        }
        catch { _gl.DeleteProgram(program); throw; }
        finally { _gl.DeleteShader(vertex); _gl.DeleteShader(fragment); }
    }

    internal void Present(GpuShowroomMesh geometry, GpuShowroomFrame frame, int framebuffer, PixelSize destination)
    {
        if (destination.Width > MaxTarget || destination.Height > MaxTarget)
            throw new InvalidOperationException("La surface interactive dépasse les dimensions prises en charge par le pilote.");
        UploadGeometry(geometry);
        _timer?.Start();
        try
        {
            var target = RenderTile(frame, new(0, 0, frame.Size.Width, frame.Size.Height));
            if (frame.PreserveAspect)
            {
                var scale = Math.Min((double)destination.Width / frame.Size.Width, (double)destination.Height / frame.Size.Height);
                var width = Math.Max(1, (int)Math.Round(frame.Size.Width * scale));
                var height = Math.Max(1, (int)Math.Round(frame.Size.Height * scale));
                var x = (destination.Width - width) / 2;
                var y = (destination.Height - height) / 2;
                _gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
                _gl.ClearColor(.18f, .31f, .31f, 1);
                _gl.Clear(GL_COLOR_BUFFER_BIT);
                Blit(target, frame.Size, framebuffer, new PixelRect(x, y, width, height));
            }
            else Blit(target, frame.Size, framebuffer, destination);
            _gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        }
        finally { _timer?.Stop(); }
        Check("présentation du showroom");
    }

    internal byte[] Capture(GpuShowroomMesh geometry, GpuShowroomFrame frame, int framebuffer, System.Threading.CancellationToken token = default)
    {
        UploadGeometry(geometry);
        var pixels = new byte[checked(frame.Size.Width * frame.Size.Height * 4)];
        var available = AvailableVideoBytes;
        var tilePixels = Math.Max(1, (available is > 0 ? Math.Min(RasterMemoryBudget.CurrentBudget(), available.Value)
            : RasterMemoryBudget.CurrentBudget()) / 32);
        var aspect = (double)frame.Size.Width / frame.Size.Height;
        var tileWidth = Math.Min(MaxTarget, Math.Min(frame.Size.Width, (int)Math.Max(1, Math.Min(int.MaxValue, Math.Sqrt(tilePixels * aspect)))));
        var tileHeight = Math.Min(MaxTarget, Math.Min(frame.Size.Height, (int)Math.Max(1, Math.Min(int.MaxValue, tilePixels / tileWidth))));
        var scratch = new byte[checked(tileWidth * tileHeight * 4)];
        try
        {
            for (var y = 0; y < frame.Size.Height; y += tileHeight)
            for (var x = 0; x < frame.Size.Width; x += tileWidth)
            {
                token.ThrowIfCancellationRequested();
                var area = new PixelRect(x, y, Math.Min(tileWidth, frame.Size.Width - x), Math.Min(tileHeight, frame.Size.Height - y));
                var target = RenderTile(frame, area);
                _gl.BindFramebuffer(GL_FRAMEBUFFER, target);
                fixed (byte* data = scratch)
                    _extra.Read(0, 0, area.Width, area.Height, GL_RGBA, GL_UNSIGNED_BYTE, data);
                Check("lecture d’une tuile de capture");
                var stride = area.Width * 4;
                for (var row = 0; row < area.Height; row++)
                    scratch.AsSpan((area.Height - 1 - row) * stride, stride)
                        .CopyTo(pixels.AsSpan(((y + row) * frame.Size.Width + x) * 4, stride));
            }
            return pixels;
        }
        finally { _gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer); }
    }

    private int RenderTile(GpuShowroomFrame frame, PixelRect area)
    {
        var size = new PixelSize(area.Width, area.Height);
        var samples = frame.Antialias ? Math.Min(4, Math.Max(1, MaxSamples)) : 1;
        _draw.Ensure(size, samples);
        _gl.BindFramebuffer(GL_FRAMEBUFFER, _draw.Id);
        _gl.Viewport(0, 0, size.Width, size.Height);
        _gl.Disable(0x0C11); // scissor
        _gl.Disable(0x0B44); // culling
        _gl.DepthMask(1);
        _gl.ClearDepth(1);
        _gl.ClearColor(0, 0, 0, 0);
        _gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
        _gl.UseProgram(_program);
        _gl.BindVertexArray(_vao);

        var sx = frame.Size.Width / (float)area.Width;
        var sy = frame.Size.Height / (float)area.Height;
        V("tile", new Vector4(sx, sy, (frame.Size.Width - 2f * area.X) / area.Width - 1,
            1 - (frame.Size.Height - 2f * area.Y) / area.Height));
        var scene = frame.Scene;
        I("environment", (int)scene.Environment);
        I("floorEnabled", scene.Floor ? 1 : 0);
        I("shadowEnabled", scene.Shadow ? 1 : 0);
        if (_mesh.ContactShadow is { } contact)
        {
            V("contactFootprint", new Vector4(contact.Center.X, contact.Center.Y, contact.Radius.X, contact.Radius.Y));
            F("contactGround", contact.Ground);
        }
        I("reflections", scene.Reflections ? 1 : 0);
        I("mode", (int)frame.Mode);
        V("libreCorsaModelSpace", _mesh.ModelSpace);
        F("exposure", scene.Exposure);
        F("lightAngle", scene.LightAngle);
        V("lights", new Vector2(scene.Key, scene.Fill));
        var camera = frame.Camera;
        var cameraRotation = LiveryPreviewRenderer.Rotation(_mesh, camera);
        V("keyDirection", scene.KeyDirection is { } primary ? Vector3.Transform(primary, cameraRotation) : Vector3.Zero);
        V("fillDirection", scene.FillDirection is { } secondary ? Vector3.Transform(secondary, cameraRotation) : Vector3.Zero);
        V("lightDistances", new Vector2(scene.KeyDistance, scene.FillDistance));
        V("keyColor", scene.KeyColor ?? Vector3.One);
        V("fillColor", scene.FillColor ?? Vector3.One);
        V("whiteGain", scene.WhiteGain ?? Vector3.One);
        _gl.Disable(GL_DEPTH_TEST);
        _gl.Disable(GL_BLEND);
        I("background", 1);
        I("hasBackdrop", 0);
        if (scene.Background is { } image && scene.Environment == ShowroomEnvironment.Image)
        {
            UseImage((9, 0), 0, image);
            var aspect = (float)frame.Size.Width / frame.Size.Height / (image.Width / (float)image.Height);
            V("backgroundAspect", new Vector2(Math.Min(1, aspect), Math.Min(1, 1 / aspect)));
            I("hasBackdrop", 1);
        }
        _gl.DrawArrays(GL_TRIANGLES, 0, (nint)3);
        I("background", 0);

        var rotation = Matrix4x4.CreateFromQuaternion(cameraRotation);
        var rotationUniform = rotation;
        _gl.UniformMatrix4fv(U("rotation"), 1, false, &rotationUniform);
        var focal = LiveryPreviewRenderer.FocalLength(camera, frame.Size.Width, frame.Size.Height);
        V("projectionScale", new Vector2(focal * 2 / frame.Size.Width, focal * 2 / frame.Size.Height));
        V("pan", new Vector2(camera.Pan.X * 2, -camera.Pan.Y * 2));
        F("distanceToCamera", camera.Distance);
        F("focusDepth", camera.FocusDepth);
        V("opticalOffset", camera.OpticalOffset);
        V("cameraTranslation", camera.Translation);
        I("orthographic", camera.Orthographic ? 1 : 0);
        if (scene.Hdri is { } light)
        {
            var lighting = light.Lighting;
            UseEnvironment(lighting);
            for (var coefficient = 0; coefficient < lighting.Harmonics.Length; coefficient++)
                V("hdrSh[" + coefficient + "]", lighting.Harmonics[coefficient]);
            F("hdrMaxLod", lighting.Radiance.Length - 1);
            I("hasHdri", 1);
        }
        else I("hasHdri", 0);
        UploadSelection(frame);
        V("selectionBox", frame.VectorSelection ?? new Vector4(2, 2, -1, -1));

        _gl.Enable(GL_DEPTH_TEST);
        _gl.DepthFunc(GL_LEQUAL);
        var atlases = frame.Other.ToDictionary(texture => texture.Material);
        List<GpuBatch>? transparent = null;
        foreach (var batch in _geometry!.Batches)
        {
            if (frame.Scene.Environment == ShowroomEnvironment.Transparent && _mesh.IsScenery(batch.Material)) continue;
            if (_mesh.Material(batch.Material)?.Alpha == "BLEND"
                || batch.Painted && frame.Scene.Finish == ShowroomFinish.Glass && !atlases.ContainsKey(batch.Material))
                (transparent ??= []).Add(batch);
            else
                DrawBatch(batch, frame, atlases);
        }
        if (transparent != null)
        {
            _gl.Enable(GL_BLEND);
            _extra.Blend(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA, GL_ONE, GL_ONE_MINUS_SRC_ALPHA);
            _gl.DepthMask(0);
            foreach (var batch in transparent.OrderByDescending(batch => Vector3.Transform(batch.Center, rotation).Z))
                DrawBatch(batch, frame, atlases);
            _gl.DepthMask(1);
            _gl.Disable(GL_BLEND);
        }
        _gl.BindVertexArray(0);
        if (samples == 1) return _draw.Id;
        _resolved.Ensure(size, 1);
        Blit(_draw.Id, size, _resolved.Id, size);
        return _resolved.Id;
    }

    private void DrawBatch(GpuBatch batch, GpuShowroomFrame frame, Dictionary<int, StudioAtlasTexture> atlases)
    {
        I("scenery", _mesh.IsScenery(batch.Material) && _mesh.ContactShadow != null ? 1 : 0);
        var material = _mesh.Material(batch.Material)
            ?? new ModelMaterial("", Vector4.One, 0, .6f, "OPAQUE", .5f, null);
        var pbr = material.Pbr;
        var other = atlases.GetValueOrDefault(batch.Material);
        var isActive = batch.Painted && (batch.LibreCorsa || other == null);
        var paint = isActive ? frame.Active : batch.Painted && other != null
            ? new GpuPaint(other.Pixels, other.Width, other.Height, other.Previous, other.Dirty) : null;
        I("painted", batch.Painted ? 1 : 0);
        I("hasPaint", paint == null ? 0 : 1);
        I("libreCorsa", batch.LibreCorsa ? 1 : 0);
        if (paint != null)
            fixed (byte* data = paint.Pixels)
                UseTexture(batch.LibreCorsa ? (10, 0) : (isActive ? 2 : 3, batch.Material), 0, paint.Pixels,
                    paint.Width, paint.Height, batch.LibreCorsa ? Srgb8Alpha8 : Rgba8,
                    GL_RGBA, GL_UNSIGNED_BYTE, data, paint.Previous, paint.Dirty);
        I("hasBase", Image(material.Image, 1) ? 1 : 0);
        I("hasOpacity", Image(material.OpacityImage, 6) ? 1 : 0);
        Placement("base", material.Placement);
        V("baseColor", material.Color);
        I("alphaMode", material.Alpha == "BLEND" ? 2 : material.Alpha == "MASK" ? 1 : 0);
        F("cutoff", material.Cutoff);
        F("metallic", material.Metallic);
        F("roughness", material.Roughness);
        F("normalStrength", pbr?.Normal?.Strength ?? 1);
        F("aoStrength", pbr?.Occlusion?.Strength ?? 1);
        V("emissionFactor", pbr?.Emission ?? Vector3.Zero);
        F("coat", pbr?.Clearcoat ?? 0);
        F("coatRoughness", pbr?.ClearcoatRoughness ?? .15f);
        I("proceduralCarbon", pbr?.ProceduralCarbon == true ? 1 : 0);
        I("unlit", pbr?.Unlit == true ? 1 : 0);
        I("finishMode", isActive ? (int)frame.Scene.Finish : 0);
        I("showHover", frame.Hover is { } hover && hover.Material == batch.Material ? 1 : 0);
        F("hoverIsland", frame.Hover?.Island ?? -1);
        F("hoverSurface", frame.Hover is { Island: < 0 } hit ? _geometry!.Surfaces.GetValueOrDefault(hit.Surface, -1) : -1);
        BindMap("Metal", "metal", pbr?.MetalRoughness, 2);
        BindMap("Normal", "normal", pbr?.Normal, 3);
        BindMap("Ao", "ao", pbr?.Occlusion, 4);
        BindMap("Emission", "emission", pbr?.Emissive, 5);
        BindMap("Coat", "coat", pbr?.Coat, 10);
        BindMap("CoatRoughness", "coatRoughness", pbr?.CoatRoughness, 11);
        _gl.DrawElements(GL_TRIANGLES, batch.Count, GL_UNSIGNED_INT, (nint)(batch.First * sizeof(int)));

        bool Image(int? id, int unit)
        {
            if (id == null || _mesh.Source?.PreviewImage(id.Value) is not { } image) return false;
            UseImage((1, id.Value), unit, image);
            return true;
        }
        void BindMap(string flag, string prefix, ModelPbrMap? map, int unit)
        {
            I("has" + flag, Image(map?.Image, unit) ? 1 : 0);
            Placement(prefix, map?.Placement);
        }
    }

    private void UploadSelection(GpuShowroomFrame frame)
    {
        I("hasSelection", frame.Selection == null ? 0 : 1);
        I("hasIslands", frame.Islands is { Length: > 0 } ? 1 : 0);
        V("islandsSize", Vector2.One);
        if (frame.Islands is { Length: > 0 } islands)
        {
            var max = Math.Max(1, _mesh.Islands.Max() + 1);
            var width = Math.Min(MaxTexture, max);
            var height = (max + width - 1) / width;
            if (!_textures.TryGetValue((5, 0), out var resident) || !ReferenceEquals(resident.Identity, islands))
            {
                var data = new byte[width * height];
                foreach (var i in islands) if ((uint)i < data.Length) data[i] = 255;
                fixed (byte* bytes = data) UseTexture((5, 0), 9, islands, width, height, R8, Red, GL_UNSIGNED_BYTE, bytes);
            }
            else BindTexture(9, resident.Id);
            V("islandsSize", new Vector2(width, height));
        }
        else if (frame.Selection is { } selection)
            fixed (byte* bytes = selection.Coverage)
                UseTexture((4, 0), 8, selection, selection.Width, selection.Height, R8, Red, GL_UNSIGNED_BYTE, bytes);
    }

    private void Placement(string prefix, ModelTexturePlacement? placement)
    {
        var binding = placement ?? ModelTexturePlacement.Default;
        V(prefix + "Placement", new Vector4(binding.Offset.X, binding.Offset.Y, binding.Scale.X, binding.Scale.Y));
        V(prefix + "Sampling", new Vector3(binding.Rotation, binding.WrapS, binding.WrapT));
    }

    private void UseImage((int, int) key, int unit, ImagePixels image)
    {
        fixed (byte* pixels = image.Rgba) UseTexture(key, unit, image, image.Width, image.Height, Rgba8, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
    }

    private void BindTexture(int unit, int id)
    {
        _gl.ActiveTexture(GL_TEXTURE0 + unit);
        _gl.BindTexture(GL_TEXTURE_2D, id);
    }

    private void UseEnvironment(ShowroomEnvironmentLight lighting)
    {
        var source = lighting.Radiance[0];
        if (source.Width > MaxTexture || source.Height > MaxTexture)
            throw new InvalidOperationException($"HDRI native de {source.Width} × {source.Height} incompatible avec le pilote (maximum {MaxTexture} par côté).");
        var key = (8, 0);
        if (!_textures.TryGetValue(key, out var texture)) _textures.Add(key, texture = new(_gl.GenTexture()));
        BindTexture(7, texture.Id);
        if (ReferenceEquals(texture.Identity, lighting)) return;
        _extra.PixelStore(0x0CF5, 1);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, 0x2901); // GL_REPEAT
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, 0x2703); // GL_LINEAR_MIPMAP_LINEAR
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, 0x813D, lighting.Radiance.Length - 1); // GL_TEXTURE_MAX_LEVEL
        for (var level = 0; level < lighting.Radiance.Length; level++)
        {
            var data = lighting.Radiance[level];
            fixed (Vector3* pixels = data.Pixels)
                _gl.TexImage2D(GL_TEXTURE_2D, level, Rgb16f, data.Width, data.Height, 0, GL_RGB, GL_FLOAT, (nint)pixels);
        }
        _textureUploads++;
        Check("chargement de la radiance HDRI");
        texture.Identity = lighting;
    }

    private void UseTexture((int, int) key, int unit, object identity, int width, int height, int storage,
        int format, int type, void* pixels, byte[]? previous = null, PixelRect? patch = null)
    {
        if (width > MaxTexture || height > MaxTexture)
            throw new InvalidOperationException($"Texture native de {width} × {height} incompatible avec le pilote (maximum {MaxTexture} par côté).");
        if (!_textures.TryGetValue(key, out var texture)) _textures.Add(key, texture = new(_gl.GenTexture()));
        BindTexture(unit, texture.Id);
        if (ReferenceEquals(texture.Identity, identity)) return;
        _extra.PixelStore(0x0CF5, 1);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        var mip = storage == Rgba8;
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, mip ? 0x2703 : storage == R8 ? GL_NEAREST : GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, storage == R8 ? GL_NEAREST : GL_LINEAR);
        if (patch is { } region && previous != null && ReferenceEquals(previous, texture.Identity)
            && texture.Width == width && texture.Height == height)
        {
            _extra.PixelStore(0x0CF2, width);
            try
            {
                _extra.UploadRegion(GL_TEXTURE_2D, 0, region.X, region.Y, region.Width, region.Height, format, type,
                    (byte*)pixels + (region.Y * width + region.X) * 4);
                _regionUploads++;
            }
            finally { _extra.PixelStore(0x0CF2, 0); }
        }
        else
        {
            _gl.TexImage2D(GL_TEXTURE_2D, 0, storage, width, height, 0, format, type, (nint)pixels);
            _textureUploads++;
        }
        if (mip) _extra.Mipmap(GL_TEXTURE_2D);
        Check("chargement d’une texture");
        texture.Identity = identity;
        texture.Width = width;
        texture.Height = height;
    }

    private void UploadGeometry(GpuShowroomMesh value)
    {
        if (ReferenceEquals(_geometry, value)) return;
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(ArrayBuffer, _vbo);
        _gl.BindBuffer(ElementBuffer, _ebo);
        var stride = sizeof(GpuShowroomVertex);
        fixed (GpuShowroomVertex* vertices = value.Vertices)
            _gl.BufferData(ArrayBuffer, (nint)(value.Vertices.LongLength * stride), (nint)vertices, StaticDraw);
        fixed (int* indices = value.Indices)
            _gl.BufferData(ElementBuffer, (nint)(value.Indices.LongLength * sizeof(int)), (nint)indices, StaticDraw);
        int[] widths = [3, 3, 2, 2, 2, 2, 2, 2, 3, 1, 1, 2, 2];
        var offset = 0;
        for (var slot = 0; slot < widths.Length; slot++)
        {
            _gl.VertexAttribPointer(slot, widths[slot], GL_FLOAT, 0, stride, offset);
            _gl.EnableVertexAttribArray(slot);
            offset += widths[slot] * sizeof(float);
        }
        Check("chargement des buffers du maillage");
        _geometry = value;
        _meshUploads++;
    }

    private void Blit(int from, PixelSize source, int to, PixelSize destination) =>
        Blit(from, source, to, new PixelRect(0, 0, destination.Width, destination.Height));

    private void Blit(int from, PixelSize source, int to, PixelRect destination)
    {
        _gl.BindFramebuffer(ReadFramebuffer, from);
        _gl.BindFramebuffer(DrawFramebuffer, to);
        _gl.BlitFramebuffer(0, 0, source.Width, source.Height, destination.X, destination.Y, destination.Right, destination.Bottom,
            GL_COLOR_BUFFER_BIT, source.Width == destination.Width && source.Height == destination.Height ? GL_NEAREST : GL_LINEAR);
    }
    private int U(string name)
    {
        if (!_uniforms.TryGetValue(name, out var value)) _uniforms.Add(name, value = _gl.GetUniformLocationString(_program, name));
        return value;
    }
    private void F(string name, float value) => _gl.Uniform1f(U(name), value);
    private void I(string name, int value) => _gl.Uniform1i(U(name), value);
    private void V(string name, Vector2 value) => _extra.Uniform2(U(name), value.X, value.Y);
    private void V(string name, Vector3 value) => _extra.Uniform3(U(name), value.X, value.Y, value.Z);
    private void V(string name, Vector4 value) => _extra.Uniform4(U(name), value.X, value.Y, value.Z, value.W);
    private void Check(string action)
    {
        if (_gl.GetError() is var error && error != 0)
            throw new InvalidOperationException($"OpenGL 0x{error:X4} · {action}.");
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _draw.Dispose();
        _resolved.Dispose();
        foreach (var texture in _textures.Values) _gl.DeleteTexture(texture.Id);
        if (_vao != 0) _gl.DeleteVertexArray(_vao);
        if (_vbo != 0) _gl.DeleteBuffer(_vbo);
        if (_ebo != 0) _gl.DeleteBuffer(_ebo);
        if (_program != 0) _gl.DeleteProgram(_program);
    }

    private sealed class Resident(int id)
    {
        internal int Id { get; } = id;
        internal object? Identity;
        internal int Width, Height;
    }

    private sealed class Target(ShowroomGpuBackend owner) : IDisposable
    {
        internal int Id { get; private set; }
        private int _color, _depth, _samples;
        private PixelSize _size;
        internal void Ensure(PixelSize size, int samples)
        {
            if (Id != 0 && _size == size && _samples == samples) return;
            Dispose();
            var gl = owner._gl;
            Id = gl.GenFramebuffer();
            gl.BindFramebuffer(GL_FRAMEBUFFER, Id);
            _color = Buffer(Rgba8, GL_COLOR_ATTACHMENT0);
            _depth = Buffer(Depth24, GL_DEPTH_ATTACHMENT);
            if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
                throw new InvalidOperationException($"Framebuffer {size.Width} × {size.Height} incomplet.");
            owner.Check("allocation du framebuffer");
            _size = size;
            _samples = samples;

            int Buffer(int format, int target)
            {
                var id = gl.GenRenderbuffer();
                gl.BindRenderbuffer(GL_RENDERBUFFER, id);
                if (samples == 1) gl.RenderbufferStorage(GL_RENDERBUFFER, format, size.Width, size.Height);
                else owner._extra.RenderbufferMultisample!(GL_RENDERBUFFER, samples, format, size.Width, size.Height);
                gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, target, GL_RENDERBUFFER, id);
                return id;
            }
        }
        public void Dispose()
        {
            if (_color != 0) owner._gl.DeleteRenderbuffer(_color);
            if (_depth != 0) owner._gl.DeleteRenderbuffer(_depth);
            if (Id != 0) owner._gl.DeleteFramebuffer(Id);
            Id = _color = _depth = 0;
        }
    }
}
