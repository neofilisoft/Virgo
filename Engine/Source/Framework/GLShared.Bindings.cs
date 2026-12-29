using System.Runtime.InteropServices;

namespace Virgo.Framework;

internal static unsafe partial class GLShared
{
    private static void BindFramebufferEntryPoints(Func<string, nint> r)
    {
        GenFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glGenFramebuffers");
        BindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)Proc(r, "glBindFramebuffer");
        DeleteFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glDeleteFramebuffers");
        CheckFramebufferStatus = (delegate* unmanaged[Stdcall]<uint, uint>)Proc(r, "glCheckFramebufferStatus");
        FramebufferTexture2D = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void>)Proc(r, "glFramebufferTexture2D");
        FramebufferRenderbuffer = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, void>)Proc(r, "glFramebufferRenderbuffer");
        GenRenderbuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glGenRenderbuffers");
        BindRenderbuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)Proc(r, "glBindRenderbuffer");
        RenderbufferStorage = (delegate* unmanaged[Stdcall]<uint, uint, int, int, void>)Proc(r, "glRenderbufferStorage");
        DeleteRenderbuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glDeleteRenderbuffers");
    }

    private static void BindTextureEntryPoints(Func<string, nint> r)
    {
        GenTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glGenTextures");
        BindTexture = (delegate* unmanaged[Stdcall]<uint, uint, void>)Proc(r, "glBindTexture");
        DeleteTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glDeleteTextures");
        TexImage2D = (delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void>)Proc(r, "glTexImage2D");
        TexParameteri = (delegate* unmanaged[Stdcall]<uint, uint, int, void>)Proc(r, "glTexParameteri");
        ActiveTexture = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glActiveTexture");
        GetIntegerv = (delegate* unmanaged[Stdcall]<uint, int, int*, void>)Proc(r, "glGetIntegerv");
        PixelStorei = (delegate* unmanaged[Stdcall]<uint, int, int, void>)Proc(r, "glPixelStorei");
    }

    private static void BindStateEntryPoints(Func<string, nint> r)
    {
        Enable = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glEnable");
        Disable = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glDisable");
        IsEnabled = (delegate* unmanaged[Stdcall]<uint, byte>)Proc(r, "glIsEnabled");
        BlendFunc = (delegate* unmanaged[Stdcall]<uint, uint, void>)Proc(r, "glBlendFunc");
        BlendEquationFn = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glBlendEquation");
        CullFaceFn = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glCullFace");
        DepthFuncFn = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glDepthFunc");
        DepthMask = (delegate* unmanaged[Stdcall]<byte, void>)Proc(r, "glDepthMask");
        ViewportFn = (delegate* unmanaged[Stdcall]<int, int, int, int, void>)Proc(r, "glViewport");
        Clear = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glClear");
    }

    private static void BindMeshEntryPoints(Func<string, nint> r)
    {
        GenVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glGenVertexArrays");
        BindVertexArray = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glBindVertexArray");
        DeleteVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glDeleteVertexArrays");
        GenBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glGenBuffers");
        BindBuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)Proc(r, "glBindBuffer");
        BufferData = (delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void>)Proc(r, "glBufferData");
        DeleteBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Proc(r, "glDeleteBuffers");
        EnableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)Proc(r, "glEnableVertexAttribArray");
        VertexAttribPointer = (delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void>)Proc(r, "glVertexAttribPointer");
        DrawArrays = (delegate* unmanaged[Stdcall]<uint, int, int, void>)Proc(r, "glDrawArrays");
        UseProgram = (delegate* unmanaged[Stdcall]<int, void>)Proc(r, "glUseProgram");
    }
}
