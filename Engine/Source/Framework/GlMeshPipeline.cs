using System.Runtime.InteropServices;

namespace Virgo.Framework;

/// <summary>Manages OpenGL VAO/VBO/EBO meshes and a Shadow Map FBO for GLSL 450 3D rendering.</summary>
public sealed unsafe class GlMeshPipeline : IDisposable
{
    private const uint GlArrayBuffer = 0x8892;
    private const uint GlElementArrayBuffer = 0x8893;
    private const uint GlStaticDraw = 0x88E4;
    private const uint GlFloat = 0x1406;
    private const uint GlTriangles = 0x0004;
    private const uint GlUnsignedInt = 0x1405;
    private const uint GlTexture2D = 0x0DE1;
    private const uint GlTexture0 = 0x84C0;
    private const uint GlDepthComponent = 0x1902;
    private const uint GlDepthComponent24 = 0x81A6;
    private const uint GlFramebuffer = 0x8D40;
    private const uint GlDepthAttachment = 0x8D00;
    private const uint GlDepthBufferBit = 0x00000100;
    private const uint GlTextureMinFilter = 0x2801;
    private const uint GlTextureMagFilter = 0x2800;
    private const uint GlTextureWrapS = 0x2802;
    private const uint GlTextureWrapT = 0x2803;
    private const int GlLinear = 0x2601;
    private const int GlClampToEdge = 0x812F;
    private const uint GlFramebufferBinding = 0x8CA6;
    private const uint GlViewport = 0x0BA2;
    private const uint GlNone = 0;

    private readonly GlMeshFunctions _gl;
    private readonly List<GpuMesh> _meshes = [];
    private uint _shadowFbo;
    private uint _shadowDepthTex;
    private int _shadowSize;
    private int _prevFbo;
    private readonly int[] _prevViewport = new int[4];
    private bool _disposed;

    public int ShadowMapSize => _shadowSize;
    public uint ShadowDepthTextureId => _shadowDepthTex;

    public GlMeshPipeline(int shadowMapSize = 2048)
    {
        if (shadowMapSize < 256 || shadowMapSize > 8192)
            throw new ArgumentOutOfRangeException(nameof(shadowMapSize));

        _gl = GlMeshFunctions.Load();
        _shadowSize = shadowMapSize;
        InitializeShadowMap(shadowMapSize);
    }

    public GpuMesh UploadMesh(ReadOnlySpan<float> interleavedVertices, ReadOnlySpan<int> indices, bool hasSkinning)
    {
        ThrowIfDisposed();
        int floatsPerVertex = hasSkinning ? 16 : 8;
        if (interleavedVertices.Length == 0 || interleavedVertices.Length % floatsPerVertex != 0)
            throw new ArgumentException($"Vertex data must be a multiple of {floatsPerVertex} floats.");
        if (indices.Length == 0 || indices.Length % 3 != 0)
            throw new ArgumentException("Indices must be a non-empty multiple of 3.");

        uint vao = 0, vbo = 0, ebo = 0;
        _gl.GenVertexArrays(1, &vao);
        _gl.GenBuffers(1, &vbo);
        _gl.GenBuffers(1, &ebo);

        _gl.BindVertexArray(vao);

        _gl.BindBuffer(GlArrayBuffer, vbo);
        fixed (float* vPtr = interleavedVertices)
            _gl.BufferData(GlArrayBuffer, (nint)(interleavedVertices.Length * sizeof(float)), vPtr, GlStaticDraw);

        _gl.BindBuffer(GlElementArrayBuffer, ebo);
        fixed (int* iPtr = indices)
            _gl.BufferData(GlElementArrayBuffer, (nint)(indices.Length * sizeof(int)), iPtr, GlStaticDraw);

        int stride = floatsPerVertex * sizeof(float);
        // 0: Position (vec3)
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, GlFloat, 0, stride, (void*)0);
        // 1: Normal (vec3)
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, GlFloat, 0, stride, (void*)(3 * sizeof(float)));
        // 2: TexCoord (vec2)
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 2, GlFloat, 0, stride, (void*)(6 * sizeof(float)));

        if (hasSkinning)
        {
            // 3: BoneIndices (vec4)
            _gl.EnableVertexAttribArray(3);
            _gl.VertexAttribPointer(3, 4, GlFloat, 0, stride, (void*)(8 * sizeof(float)));
            // 4: BoneWeights (vec4)
            _gl.EnableVertexAttribArray(4);
            _gl.VertexAttribPointer(4, 4, GlFloat, 0, stride, (void*)(12 * sizeof(float)));
        }

        _gl.BindVertexArray(0);
        var mesh = new GpuMesh(vao, vbo, ebo, indices.Length, hasSkinning);
        _meshes.Add(mesh);
        return mesh;
    }

    public void BeginShadowPass()
    {
        ThrowIfDisposed();
        int prevFbo = 0;
        _gl.GetIntegerv(GlFramebufferBinding, &prevFbo);
        _prevFbo = prevFbo;

        fixed (int* vp = _prevViewport)
            _gl.GetIntegerv(GlViewport, vp);

        _gl.BindFramebuffer(GlFramebuffer, _shadowFbo);
        _gl.Viewport(0, 0, _shadowSize, _shadowSize);
        _gl.Clear(GlDepthBufferBit);
    }

    public void EndShadowPass()
    {
        ThrowIfDisposed();
        _gl.BindFramebuffer(GlFramebuffer, (uint)_prevFbo);
        _gl.Viewport(_prevViewport[0], _prevViewport[1], _prevViewport[2], _prevViewport[3]);
    }

    public void BindShadowTexture(int textureUnit = 1)
    {
        ThrowIfDisposed();
        _gl.ActiveTexture(GlTexture0 + (uint)textureUnit);
        _gl.BindTexture(GlTexture2D, _shadowDepthTex);
    }

    public void DrawMesh(GpuMesh mesh)
    {
        ThrowIfDisposed();
        _gl.BindVertexArray(mesh.Vao);
        _gl.DrawElements(GlTriangles, mesh.IndexCount, GlUnsignedInt, null);
        _gl.BindVertexArray(0);
    }

    public void ResetState()
    {
        if (_disposed) return;
        _gl.UseProgram(0);
        _gl.BindVertexArray(0);
        _gl.ActiveTexture(GlTexture0);
    }

    private void InitializeShadowMap(int size)
    {
        uint fbo = 0, tex = 0;
        _gl.GenFramebuffers(1, &fbo);
        _gl.GenTextures(1, &tex);

        _gl.BindTexture(GlTexture2D, tex);
        _gl.TexImage2D(GlTexture2D, 0, (int)GlDepthComponent24, size, size, 0, GlDepthComponent, GlFloat, null);
        _gl.TexParameteri(GlTexture2D, GlTextureMinFilter, GlLinear);
        _gl.TexParameteri(GlTexture2D, GlTextureMagFilter, GlLinear);
        _gl.TexParameteri(GlTexture2D, GlTextureWrapS, GlClampToEdge);
        _gl.TexParameteri(GlTexture2D, GlTextureWrapT, GlClampToEdge);

        _gl.BindFramebuffer(GlFramebuffer, fbo);
        _gl.FramebufferTexture2D(GlFramebuffer, GlDepthAttachment, GlTexture2D, tex, 0);
        _gl.DrawBuffer(GlNone);
        _gl.ReadBuffer(GlNone);
        _gl.BindFramebuffer(GlFramebuffer, 0);

        _shadowFbo = fbo;
        _shadowDepthTex = tex;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GlMeshPipeline));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var m in _meshes)
        {
            uint vao = m.Vao, vbo = m.Vbo, ebo = m.Ebo;
            _gl.DeleteVertexArrays(1, &vao);
            _gl.DeleteBuffers(1, &vbo);
            _gl.DeleteBuffers(1, &ebo);
        }
        _meshes.Clear();
        if (_shadowDepthTex != 0)
        {
            uint t = _shadowDepthTex;
            _gl.DeleteTextures(1, &t);
            _shadowDepthTex = 0;
        }
        if (_shadowFbo != 0)
        {
            uint f = _shadowFbo;
            _gl.DeleteFramebuffers(1, &f);
            _shadowFbo = 0;
        }
    }

    public sealed record GpuMesh(uint Vao, uint Vbo, uint Ebo, int IndexCount, bool HasSkinning);

    private sealed class GlMeshFunctions
    {
        private static GlMeshFunctions? _cached;

        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenVertexArrays;
        public readonly delegate* unmanaged[Stdcall]<uint, void> BindVertexArray;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteVertexArrays;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenBuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindBuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void> BufferData;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteBuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, void> EnableVertexAttribArray;
        public readonly delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void> VertexAttribPointer;
        public readonly delegate* unmanaged[Stdcall]<uint, int, uint, void*, void> DrawElements;
        public readonly delegate* unmanaged[Stdcall]<int, void> UseProgram;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenFramebuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindFramebuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void> FramebufferTexture2D;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteFramebuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, void> DrawBuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, void> ReadBuffer;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenTextures;
        public readonly delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, int, void> TexParameteri;
        public readonly delegate* unmanaged[Stdcall]<uint, void> ActiveTexture;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindTexture;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteTextures;
        public readonly delegate* unmanaged[Stdcall]<int, int, int, int, void> Viewport;
        public readonly delegate* unmanaged[Stdcall]<uint, void> Clear;
        public readonly delegate* unmanaged[Stdcall]<uint, int*, void> GetIntegerv;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate nint SdlGlGetProcAddressDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string proc);

        private GlMeshFunctions()
        {
            var resolver = ResolveLoader();
            GenVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenVertexArrays");
            BindVertexArray = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glBindVertexArray");
            DeleteVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteVertexArrays");
            GenBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenBuffers");
            BindBuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindBuffer");
            BufferData = (delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void>)LoadProc(resolver, "glBufferData");
            DeleteBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteBuffers");
            EnableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glEnableVertexAttribArray");
            VertexAttribPointer = (delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void>)LoadProc(resolver, "glVertexAttribPointer");
            DrawElements = (delegate* unmanaged[Stdcall]<uint, int, uint, void*, void>)LoadProc(resolver, "glDrawElements");
            UseProgram = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glUseProgram");
            GenFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenFramebuffers");
            BindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindFramebuffer");
            FramebufferTexture2D = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void>)LoadProc(resolver, "glFramebufferTexture2D");
            DeleteFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteFramebuffers");
            DrawBuffer = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glDrawBuffer");
            ReadBuffer = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glReadBuffer");
            GenTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenTextures");
            TexImage2D = (delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void>)LoadProc(resolver, "glTexImage2D");
            TexParameteri = (delegate* unmanaged[Stdcall]<uint, uint, int, void>)LoadProc(resolver, "glTexParameteri");
            ActiveTexture = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glActiveTexture");
            BindTexture = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindTexture");
            DeleteTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteTextures");
            Viewport = (delegate* unmanaged[Stdcall]<int, int, int, int, void>)LoadProc(resolver, "glViewport");
            Clear = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glClear");
            GetIntegerv = (delegate* unmanaged[Stdcall]<uint, int*, void>)LoadProc(resolver, "glGetIntegerv");
        }

        public static GlMeshFunctions Load() => _cached ??= new GlMeshFunctions();

        private static Func<string, nint> ResolveLoader()
        {
            string[] sdlNames = OperatingSystem.IsWindows() ? ["SDL2.dll"] :
                OperatingSystem.IsMacOS() ? ["libSDL2.dylib", "libSDL2-2.0.0.dylib"] :
                ["libSDL2-2.0.so.0", "libSDL2.so"];

            foreach (var name in sdlNames)
            {
                if (DynamicLibrary.TryLoad(name, out var lib) && lib is not null)
                {
                    if (lib.TryGetFunction<SdlGlGetProcAddressDelegate>("SDL_GL_GetProcAddress", out var getProc) && getProc is not null)
                        return sym => getProc(sym);
                    lib.Dispose();
                }
            }
            throw new InvalidOperationException("Unable to locate SDL_GL_GetProcAddress for OpenGL mesh pipeline.");
        }

        private static nint LoadProc(Func<string, nint> resolver, string symbol)
        {
            nint ptr = resolver(symbol);
            if (ptr == 0)
                throw new InvalidOperationException($"OpenGL symbol '{symbol}' is unavailable.");
            return ptr;
        }
    }
}
