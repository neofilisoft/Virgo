using System.Runtime.InteropServices;

namespace Virgo.Framework;

/// <summary>
/// Shared OpenGL constants and entry points used by the framework helpers
/// (render targets, anti-aliasing passes, texture uploads and render-graph state scopes).
/// </summary>
internal static unsafe partial class GLShared
{
    public const uint Texture2D = 0x0DE1;
    public const uint Texture0 = 0x84C0;
    public const uint Rgba = 0x1908;
    public const uint Rgba8 = 0x8058;
    public const uint Rgba16f = 0x881A;
    public const uint Float = 0x1406;
    public const uint UnsignedByte = 0x1401;

    public const uint Framebuffer = 0x8D40;
    public const uint Renderbuffer = 0x8D41;
    public const uint ColorAttachment0 = 0x8CE0;
    public const uint DepthStencilAttachment = 0x821A;
    public const uint Depth24Stencil8 = 0x88F0;
    public const uint DepthComponent = 0x1902;
    public const uint DepthComponent24 = 0x81A6;
    public const uint FramebufferComplete = 0x8CD5;
    public const uint FramebufferBinding = 0x8CA6;

    public const uint Viewport = 0x0BA2;
    public const uint ActiveTextureId = 0x84E0;
    public const uint TextureBinding2D = 0x8069;
    public const uint TextureMinFilter = 0x2801;
    public const uint TextureMagFilter = 0x2800;
    public const uint TextureWrapS = 0x2802;
    public const uint TextureWrapT = 0x2803;
    public const int Linear = 0x2601;
    public const int Nearest = 0x2600;
    public const int ClampToEdge = 0x812F;
    public const int UnpackAlignment = 0x0CF5;

    public const uint ColorBufferBit = 0x00004000;
    public const uint DepthBufferBit = 0x00000100;

    public const uint DepthTest = 0x0B71;
    public const uint CullFace = 0x0B44;
    public const uint Blend = 0x0BE2;
    public const uint BlendSrcRgb = 0x80C9;
    public const uint BlendDstRgb = 0x80C8;
    public const uint BlendSrcAlpha = 0x80CB;
    public const uint BlendDstAlpha = 0x80CA;
    public const uint BlendEquation = 0x8009;
    public const uint CullFaceMode = 0x0B45;
    public const uint DepthFunc = 0x0B74;
    public const uint DepthWritemask = 0x0B72;

    public const uint Triangles = 0x0004;
    public const uint ArrayBuffer = 0x8892;
    public const uint ElementArrayBuffer = 0x8893;
    public const uint StaticDraw = 0x88E4;
    public const uint DynamicDraw = 0x88E8;
    public const uint Bytes = 0x1401;
    public const uint PixelUnpackBuffer = 0x88EF;
    public const uint BufferBindingTarget = 0x85B5;
    public const uint TextureBindingBuffer = 0x8C2A;
    public const uint NumCompressedTextureFormats = 0x86A2;
    public const uint TextureCompressionS3tc = 0x83F0;
    public const uint TextureCompressionS3tcDxt1 = 0x83F0;
    public const uint TextureCompressionS3tcDxt3 = 0x83F2;
    public const uint TextureCompressionS3tcDxt5 = 0x83F3;

    public static delegate* unmanaged[Stdcall]<int, uint*, void> GenFramebuffers;
    public static delegate* unmanaged[Stdcall]<uint, uint, void> BindFramebuffer;
    public static delegate* unmanaged[Stdcall]<int, uint*, void> DeleteFramebuffers;
    public static delegate* unmanaged[Stdcall]<uint, uint> CheckFramebufferStatus;
    public static delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void> FramebufferTexture2D;
    public static delegate* unmanaged[Stdcall]<uint, uint, uint, uint, void> FramebufferRenderbuffer;

    public static delegate* unmanaged[Stdcall]<int, uint*, void> GenRenderbuffers;
    public static delegate* unmanaged[Stdcall]<uint, uint, void> BindRenderbuffer;
    public static delegate* unmanaged[Stdcall]<uint, uint, int, int, void> RenderbufferStorage;
    public static delegate* unmanaged[Stdcall]<int, uint*, void> DeleteRenderbuffers;

    public static delegate* unmanaged[Stdcall]<int, uint*, void> GenTextures;
    public static delegate* unmanaged[Stdcall]<uint, uint, void> BindTexture;
    public static delegate* unmanaged[Stdcall]<int, uint*, void> DeleteTextures;
    public static delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D;
    public static delegate* unmanaged[Stdcall]<uint, uint, int, void> TexParameteri;
    public static delegate* unmanaged[Stdcall]<uint, void> ActiveTexture;
    public static delegate* unmanaged[Stdcall]<uint, int, int*, void> GetIntegerv;
    public static delegate* unmanaged[Stdcall]<uint, int, int, void> PixelStorei;

    public static delegate* unmanaged[Stdcall]<uint, void> Enable;
    public static delegate* unmanaged[Stdcall]<uint, void> Disable;
    public static delegate* unmanaged[Stdcall]<uint, byte> IsEnabled;
    public static delegate* unmanaged[Stdcall]<uint, uint, void> BlendFunc;
    public static delegate* unmanaged[Stdcall]<uint, void> BlendEquationFn;
    public static delegate* unmanaged[Stdcall]<uint, void> CullFaceFn;
    public static delegate* unmanaged[Stdcall]<uint, void> DepthFuncFn;
    public static delegate* unmanaged[Stdcall]<byte, void> DepthMask;
    public static delegate* unmanaged[Stdcall]<int, int, int, int, void> ViewportFn;
    public static delegate* unmanaged[Stdcall]<uint, void> Clear;

    public static delegate* unmanaged[Stdcall]<int, uint*, void> GenVertexArrays;
    public static delegate* unmanaged[Stdcall]<uint, void> BindVertexArray;
    public static delegate* unmanaged[Stdcall]<int, uint*, void> DeleteVertexArrays;
    public static delegate* unmanaged[Stdcall]<int, uint*, void> GenBuffers;
    public static delegate* unmanaged[Stdcall]<uint, uint, void> BindBuffer;
    public static delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void> BufferData;
    public static delegate* unmanaged[Stdcall]<int, uint*, void> DeleteBuffers;
    public static delegate* unmanaged[Stdcall]<uint, void> EnableVertexAttribArray;
    public static delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void> VertexAttribPointer;
    public static delegate* unmanaged[Stdcall]<uint, int, int, void> DrawArrays;
    public static delegate* unmanaged[Stdcall]<int, void> UseProgram;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint SdlGLGetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string proc);

    /// <summary>False when the OpenGL entry points could not be resolved (non-GL backend or SDL unavailable).</summary>
    public static bool IsAvailable { get; private set; }

    static GLShared()
    {
        try
        {
            var resolver = ResolveLoader();
            BindFramebufferEntryPoints(resolver);
            BindTextureEntryPoints(resolver);
            BindStateEntryPoints(resolver);
            BindMeshEntryPoints(resolver);
            IsAvailable = true;
        }
        catch (Exception)
        {
            IsAvailable = false;
        }
    }

    private static nint Proc(Func<string, nint> resolver, string symbol)
    {
        nint ptr = resolver(symbol);
        if (ptr == 0) throw new InvalidOperationException($"OpenGL symbol '{symbol}' is unavailable.");
        return ptr;
    }

    private static Func<string, nint> ResolveLoader()
    {
        string[] sdlNames = OperatingSystem.IsWindows() ? ["SDL2.dll"] :
            OperatingSystem.IsMacOS() ? ["libSDL2.dylib", "libSDL2-2.0.0.dylib"] :
            ["libSDL2-2.0.so.0", "libSDL2.so"];

        foreach (var name in sdlNames)
        {
            if (!DynamicLibrary.TryLoad(name, out var lib) || lib is null) continue;
            if (lib.TryGetFunction<SdlGLGetProcAddress>("SDL_GL_GetProcAddress", out var getProc) && getProc is not null)
                return sym => getProc(sym);
            lib.Dispose();
        }

        throw new InvalidOperationException("SDL_GL_GetProcAddress is unavailable; OpenGL helpers cannot load.");
    }
}
