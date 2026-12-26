using System.Runtime.InteropServices;

namespace Virgo.Framework;

/// <summary>Manages an HDR OpenGL offscreen FBO (RGBA16F + Depth24Stencil8) and fullscreen quad for post-processing.</summary>
public sealed unsafe class GLPostProcessTarget : IDisposable
{
    private const uint GLFramebuffer = 0x8D40;
    private const uint GLRenderbuffer = 0x8D41;
    private const uint GLColorAttachment0 = 0x8CE0;
    private const uint GLDepthStencilAttachment = 0x821A;
    private const uint GLDepth24Stencil8 = 0x88F0;
    private const uint GLTexture2D = 0x0DE1;
    private const uint GLTexture0 = 0x84C0;
    private const uint GLRgba = 0x1908;
    private const uint GLRgba16f = 0x881A;
    private const uint GLFloat = 0x1406;
    private const uint GLArrayBuffer = 0x8892;
    private const uint GLStaticDraw = 0x88E4;
    private const uint GLTriangles = 0x0004;
    private const uint GLDepthTest = 0x0B71;
    private const uint GLCullFace = 0x0B44;
    private const uint GLBlend = 0x0BE2;
    private const uint GLTextureMinFilter = 0x2801;
    private const uint GLTextureMagFilter = 0x2800;
    private const uint GLTextureWrapS = 0x2802;
    private const uint GLTextureWrapT = 0x2803;
    private const int GLLinear = 0x2601;
    private const int GLClampToEdge = 0x812F;
    private const uint GLFramebufferBinding = 0x8CA6;
    private const uint GLFramebufferComplete = 0x8CD5;
    private const uint GLViewport = 0x0BA2;
    private const uint GLActiveTextureId = 0x84E0;
    private const uint GLTextureBinding2D = 0x8069;
    private const uint GLColorBufferBit = 0x00004000;
    private const uint GLDepthBufferBit = 0x00000100;

    private readonly GLPostFunctions _gl;
    private uint _fbo;
    private uint _colorTex;
    private uint _rbo;
    private uint _quadVao;
    private uint _quadVbo;
    private int _width;
    private int _height;
    private int _prevFbo;
    private readonly int[] _prevViewport = new int[4];
    private bool _disposed;

    public int Width => _width;
    public int Height => _height;

    public GLPostProcessTarget(int width, int height)
    {
        _gl = GLPostFunctions.Load();
        CreateQuad();
        Resize(Math.Max(1, width), Math.Max(1, height));
    }

    public void Resize(int width, int height)
    {
        ThrowIfDisposed();
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (_fbo != 0 && _width == width && _height == height)
            return;

        ReleaseTargetResources();
        _width = width;
        _height = height;

        uint fbo = 0, tex = 0, rbo = 0;
        _gl.GenFramebuffers(1, &fbo);
        _gl.GenTextures(1, &tex);
        _gl.GenRenderbuffers(1, &rbo);

        _gl.BindTexture(GLTexture2D, tex);
        _gl.TexImage2D(GLTexture2D, 0, (int)GLRgba16f, width, height, 0, GLRgba, GLFloat, null);
        _gl.TexParameteri(GLTexture2D, GLTextureMinFilter, GLLinear);
        _gl.TexParameteri(GLTexture2D, GLTextureMagFilter, GLLinear);
        _gl.TexParameteri(GLTexture2D, GLTextureWrapS, GLClampToEdge);
        _gl.TexParameteri(GLTexture2D, GLTextureWrapT, GLClampToEdge);

        _gl.BindRenderbuffer(GLRenderbuffer, rbo);
        _gl.RenderbufferStorage(GLRenderbuffer, GLDepth24Stencil8, width, height);

        _gl.BindFramebuffer(GLFramebuffer, fbo);
        _gl.FramebufferTexture2D(GLFramebuffer, GLColorAttachment0, GLTexture2D, tex, 0);
        _gl.FramebufferRenderbuffer(GLFramebuffer, GLDepthStencilAttachment, GLRenderbuffer, rbo);
        uint fbStatus = _gl.CheckFramebufferStatus(GLFramebuffer);
        _gl.BindFramebuffer(GLFramebuffer, 0);
        if (fbStatus != GLFramebufferComplete)
        {
            _gl.DeleteTextures(1, &tex);
            _gl.DeleteRenderbuffers(1, &rbo);
            _gl.DeleteFramebuffers(1, &fbo);
            throw new InvalidOperationException($"Post-process HDR framebuffer incomplete: 0x{fbStatus:X}.");
        }

        _fbo = fbo;
        _colorTex = tex;
        _rbo = rbo;
    }

    public void BeginScene(int width, int height)
    {
        ThrowIfDisposed();
        Resize(width, height);

        int prevFbo = 0;
        _gl.GetIntegerv(GLFramebufferBinding, &prevFbo);
        _prevFbo = prevFbo;
        fixed (int* vp = _prevViewport)
            _gl.GetIntegerv(GLViewport, vp);

        _gl.BindFramebuffer(GLFramebuffer, _fbo);
        _gl.Viewport(0, 0, _width, _height);
        _gl.Clear(GLColorBufferBit | GLDepthBufferBit);
    }

    public void Present(glslShaderProgram postShader)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(postShader);

        _gl.BindFramebuffer(GLFramebuffer, (uint)_prevFbo);
        _gl.Viewport(_prevViewport[0], _prevViewport[1], _prevViewport[2], _prevViewport[3]);

        byte prevDepth = _gl.IsEnabled(GLDepthTest);
        byte prevCull = _gl.IsEnabled(GLCullFace);
        byte prevBlend = _gl.IsEnabled(GLBlend);
        int prevActiveTex = 0, prevBoundTex = 0;
        _gl.GetIntegerv(GLActiveTextureId, &prevActiveTex);
        _gl.ActiveTexture(GLTexture0);
        _gl.GetIntegerv(GLTextureBinding2D, &prevBoundTex);

        _gl.Disable(GLDepthTest);
        _gl.Disable(GLCullFace);
        _gl.Disable(GLBlend);

        postShader.Use();
        _gl.BindTexture(GLTexture2D, _colorTex);
        postShader.SetInt("uSceneTex", 0);

        _gl.BindVertexArray(_quadVao);
        _gl.DrawArrays(GLTriangles, 0, 6);
        _gl.BindVertexArray(0);
        _gl.UseProgram(0);

        _gl.BindTexture(GLTexture2D, (uint)prevBoundTex);
        _gl.ActiveTexture((uint)prevActiveTex);
        if (prevDepth != 0) _gl.Enable(GLDepthTest);
        if (prevCull != 0) _gl.Enable(GLCullFace);
        if (prevBlend != 0) _gl.Enable(GLBlend);
    }

    private void CreateQuad()
    {
        ReadOnlySpan<float> quad =
        [
            -1f, -1f, 0f, 0f,
             1f, -1f, 1f, 0f,
             1f,  1f, 1f, 1f,
            -1f, -1f, 0f, 0f,
             1f,  1f, 1f, 1f,
            -1f,  1f, 0f, 1f
        ];

        uint vao = 0, vbo = 0;
        _gl.GenVertexArrays(1, &vao);
        _gl.GenBuffers(1, &vbo);
        _gl.BindVertexArray(vao);
        _gl.BindBuffer(GLArrayBuffer, vbo);
        fixed (float* ptr = quad)
            _gl.BufferData(GLArrayBuffer, (nint)(quad.Length * sizeof(float)), ptr, GLStaticDraw);

        int stride = 4 * sizeof(float);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 2, GLFloat, 0, stride, (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 2, GLFloat, 0, stride, (void*)(2 * sizeof(float)));
        _gl.BindVertexArray(0);

        _quadVao = vao;
        _quadVbo = vbo;
    }

    private void ReleaseTargetResources()
    {
        if (_colorTex != 0) { uint t = _colorTex; _gl.DeleteTextures(1, &t); _colorTex = 0; }
        if (_rbo != 0) { uint r = _rbo; _gl.DeleteRenderbuffers(1, &r); _rbo = 0; }
        if (_fbo != 0) { uint f = _fbo; _gl.DeleteFramebuffers(1, &f); _fbo = 0; }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GLPostProcessTarget));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseTargetResources();
        if (_quadVao != 0) { uint v = _quadVao; _gl.DeleteVertexArrays(1, &v); _quadVao = 0; }
        if (_quadVbo != 0) { uint b = _quadVbo; _gl.DeleteBuffers(1, &b); _quadVbo = 0; }
    }

    private sealed class GLPostFunctions
    {
        private static GLPostFunctions? _cached;

        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenFramebuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindFramebuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void> FramebufferTexture2D;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, uint, uint, void> FramebufferRenderbuffer;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteFramebuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint> CheckFramebufferStatus;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenRenderbuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindRenderbuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, int, int, void> RenderbufferStorage;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteRenderbuffers;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenTextures;
        public readonly delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, int, void> TexParameteri;
        public readonly delegate* unmanaged[Stdcall]<uint, void> ActiveTexture;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindTexture;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteTextures;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenVertexArrays;
        public readonly delegate* unmanaged[Stdcall]<uint, void> BindVertexArray;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteVertexArrays;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenBuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindBuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void> BufferData;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteBuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, void> EnableVertexAttribArray;
        public readonly delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void> VertexAttribPointer;
        public readonly delegate* unmanaged[Stdcall]<uint, int, int, void> DrawArrays;
        public readonly delegate* unmanaged[Stdcall]<int, void> UseProgram;
        public readonly delegate* unmanaged[Stdcall]<int, int, int, int, void> Viewport;
        public readonly delegate* unmanaged[Stdcall]<uint, void> Clear;
        public readonly delegate* unmanaged[Stdcall]<uint, void> Enable;
        public readonly delegate* unmanaged[Stdcall]<uint, void> Disable;
        public readonly delegate* unmanaged[Stdcall]<uint, byte> IsEnabled;
        public readonly delegate* unmanaged[Stdcall]<uint, int*, void> GetIntegerv;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate nint SdlGLGetProcAddressDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string proc);

        private GLPostFunctions()
        {
            var resolver = ResolveLoader();
            GenFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenFramebuffers");
            BindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindFramebuffer");
            FramebufferTexture2D = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void>)LoadProc(resolver, "glFramebufferTexture2D");
            FramebufferRenderbuffer = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, void>)LoadProc(resolver, "glFramebufferRenderbuffer");
            DeleteFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteFramebuffers");
            CheckFramebufferStatus = (delegate* unmanaged[Stdcall]<uint, uint>)LoadProc(resolver, "glCheckFramebufferStatus");
            GenRenderbuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenRenderbuffers");
            BindRenderbuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindRenderbuffer");
            RenderbufferStorage = (delegate* unmanaged[Stdcall]<uint, uint, int, int, void>)LoadProc(resolver, "glRenderbufferStorage");
            DeleteRenderbuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteRenderbuffers");
            GenTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenTextures");
            TexImage2D = (delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void>)LoadProc(resolver, "glTexImage2D");
            TexParameteri = (delegate* unmanaged[Stdcall]<uint, uint, int, void>)LoadProc(resolver, "glTexParameteri");
            ActiveTexture = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glActiveTexture");
            BindTexture = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindTexture");
            DeleteTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteTextures");
            GenVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenVertexArrays");
            BindVertexArray = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glBindVertexArray");
            DeleteVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteVertexArrays");
            GenBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glGenBuffers");
            BindBuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)LoadProc(resolver, "glBindBuffer");
            BufferData = (delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void>)LoadProc(resolver, "glBufferData");
            DeleteBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)LoadProc(resolver, "glDeleteBuffers");
            EnableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glEnableVertexAttribArray");
            VertexAttribPointer = (delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void>)LoadProc(resolver, "glVertexAttribPointer");
            DrawArrays = (delegate* unmanaged[Stdcall]<uint, int, int, void>)LoadProc(resolver, "glDrawArrays");
            UseProgram = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glUseProgram");
            Viewport = (delegate* unmanaged[Stdcall]<int, int, int, int, void>)LoadProc(resolver, "glViewport");
            Clear = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glClear");
            Enable = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glEnable");
            Disable = (delegate* unmanaged[Stdcall]<uint, void>)LoadProc(resolver, "glDisable");
            IsEnabled = (delegate* unmanaged[Stdcall]<uint, byte>)LoadProc(resolver, "glIsEnabled");
            GetIntegerv = (delegate* unmanaged[Stdcall]<uint, int*, void>)LoadProc(resolver, "glGetIntegerv");
        }

        public static GLPostFunctions Load() => _cached ??= new GLPostFunctions();

        private static Func<string, nint> ResolveLoader()
        {
            string[] sdlNames = OperatingSystem.IsWindows() ? ["SDL2.dll"] :
                OperatingSystem.IsMacOS() ? ["libSDL2.dylib", "libSDL2-2.0.0.dylib"] :
                ["libSDL2-2.0.so.0", "libSDL2.so"];

            foreach (var name in sdlNames)
            {
                if (DynamicLibrary.TryLoad(name, out var lib) && lib is not null)
                {
                    if (lib.TryGetFunction<SdlGLGetProcAddressDelegate>("SDL_GL_GetProcAddress", out var getProc) && getProc is not null)
                        return sym => getProc(sym);
                    lib.Dispose();
                }
            }
            throw new InvalidOperationException("Unable to locate SDL_GL_GetProcAddress for OpenGL post-processing.");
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
