using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;

namespace Virgo.Framework;

/// <summary>Compiles and binds GLSL vertex/fragment programs on an active DesktopGL OpenGL context.</summary>
public unsafe sealed class glslShaderProgram : IDisposable
{
    private const uint GLFragmentShader = 0x8B30;
    private const uint GLVertexShader = 0x8B31;
    private const uint GLCompileStatus = 0x8B81;
    private const uint GLLinkStatus = 0x8B82;
    private const uint GLInfoLogLength = 0x8B84;

    private readonly GLFunctions _gl;
    private readonly Dictionary<string, int> _uniformLocations = new(StringComparer.Ordinal);
    private int _programId;
    private bool _disposed;

    public int ProgramId => _programId;

    private glslShaderProgram(GLFunctions gl, int programId)
    {
        _gl = gl;
        _programId = programId;
    }

    public static glslShaderProgram Compile(string vertexSource, string fragmentSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vertexSource);
        ArgumentException.ThrowIfNullOrWhiteSpace(fragmentSource);

        var gl = GLFunctions.Load();
        int vertexShader = 0;
        int fragmentShader = 0;
        int program = 0;

        try
        {
            vertexShader = CompileStage(gl, GLVertexShader, vertexSource, "vertex");
            fragmentShader = CompileStage(gl, GLFragmentShader, fragmentSource, "fragment");

            program = gl.CreateProgram();
            if (program == 0)
                throw new InvalidOperationException("OpenGL failed to allocate a shader program.");

            gl.AttachShader(program, vertexShader);
            gl.AttachShader(program, fragmentShader);
            gl.LinkProgram(program);

            gl.GetProgramiv(program, GLLinkStatus, out int linked);
            if (linked == 0)
            {
                string log = GetProgramLog(gl, program);
                throw new InvalidOperationException($"GLSL program link failed: {log}");
            }

            return new glslShaderProgram(gl, program);
        }
        catch
        {
            if (program != 0) gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            if (vertexShader != 0) gl.DeleteShader(vertexShader);
            if (fragmentShader != 0) gl.DeleteShader(fragmentShader);
        }
    }

    public void Use()
    {
        ThrowIfDisposed();
        _gl.UseProgram(_programId);
    }

    public int GetUniformLocation(string name)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_uniformLocations.TryGetValue(name, out int cached))
            return cached;
        int location = _gl.GetUniformLocation(_programId, name);
        _uniformLocations[name] = location;
        return location;
    }

    public void SetInt(string name, int value)
    {
        int loc = GetUniformLocation(name);
        if (loc >= 0) _gl.Uniform1i(loc, value);
    }

    public void SetFloat(string name, float value)
    {
        int loc = GetUniformLocation(name);
        if (loc >= 0) _gl.Uniform1f(loc, value);
    }

    public void SetVector2(string name, Vector2 value)
    {
        int loc = GetUniformLocation(name);
        if (loc >= 0) _gl.Uniform2f(loc, value.X, value.Y);
    }

    public void SetVector3(string name, Vector3 value)
    {
        int loc = GetUniformLocation(name);
        if (loc >= 0) _gl.Uniform3f(loc, value.X, value.Y, value.Z);
    }

    public void SetVector4(string name, Vector4 value)
    {
        int loc = GetUniformLocation(name);
        if (loc >= 0) _gl.Uniform4f(loc, value.X, value.Y, value.Z, value.W);
    }

    public unsafe void SetMatrix(string name, Matrix value)
    {
        int loc = GetUniformLocation(name);
        if (loc < 0) return;
        float* ptr = stackalloc float[16];
        WriteMatrix(ptr, value);
        _gl.UniformMatrix4fv(loc, 1, 0, ptr);
    }

    public unsafe void SetMatrixArray(string name, ReadOnlySpan<Matrix> matrices)
    {
        if (matrices.IsEmpty) return;
        int loc = GetUniformLocation(name);
        if (loc < 0) return;
        int count = Math.Min(matrices.Length, 64);
        float* ptr = stackalloc float[count * 16];
        for (int i = 0; i < count; i++)
            WriteMatrix(ptr + i * 16, matrices[i]);
        _gl.UniformMatrix4fv(loc, count, 0, ptr);
    }

    public unsafe void SetVector3Array(string name, ReadOnlySpan<Vector3> values)
    {
        if (values.IsEmpty) return;
        int loc = GetUniformLocation(name);
        if (loc < 0) return;
        int count = Math.Min(values.Length, 16);
        float* ptr = stackalloc float[count * 3];
        for (int i = 0; i < count; i++)
        {
            ptr[i * 3 + 0] = values[i].X;
            ptr[i * 3 + 1] = values[i].Y;
            ptr[i * 3 + 2] = values[i].Z;
        }
        _gl.Uniform3fv(loc, count, ptr);
    }

    private static unsafe void WriteMatrix(float* ptr, in Matrix value)
    {
        ptr[0] = value.M11; ptr[1] = value.M12; ptr[2] = value.M13; ptr[3] = value.M14;
        ptr[4] = value.M21; ptr[5] = value.M22; ptr[6] = value.M23; ptr[7] = value.M24;
        ptr[8] = value.M31; ptr[9] = value.M32; ptr[10] = value.M33; ptr[11] = value.M34;
        ptr[12] = value.M41; ptr[13] = value.M42; ptr[14] = value.M43; ptr[15] = value.M44;
    }

    private static unsafe int CompileStage(GLFunctions gl, uint stage, string source, string stageLabel)
    {
        int shader = gl.CreateShader(stage);
        if (shader == 0)
            throw new InvalidOperationException($"OpenGL failed to allocate a {stageLabel} shader.");

        byte[] utf8 = Encoding.UTF8.GetBytes(source);
        int len = utf8.Length;
        fixed (byte* srcPtr = utf8)
        {
            byte* p = srcPtr;
            gl.ShaderSource(shader, 1, &p, &len);
        }
        gl.CompileShader(shader);
        gl.GetShaderiv(shader, GLCompileStatus, out int compiled);
        if (compiled == 0)
        {
            string log = GetShaderLog(gl, shader);
            gl.DeleteShader(shader);
            throw new InvalidOperationException($"GLSL {stageLabel} shader compilation failed: {log}");
        }
        return shader;
    }

    private static unsafe string GetShaderLog(GLFunctions gl, int shader)
    {
        gl.GetShaderiv(shader, GLInfoLogLength, out int length);
        if (length <= 1) return "Unknown compile error.";
        byte[] buffer = new byte[length];
        fixed (byte* ptr = buffer)
        {
            gl.GetShaderInfoLog(shader, length, out int written, ptr);
            return Encoding.UTF8.GetString(buffer, 0, Math.Max(0, written)).Trim();
        }
    }

    private static unsafe string GetProgramLog(GLFunctions gl, int program)
    {
        gl.GetProgramiv(program, GLInfoLogLength, out int length);
        if (length <= 1) return "Unknown link error.";
        byte[] buffer = new byte[length];
        fixed (byte* ptr = buffer)
        {
            gl.GetProgramInfoLog(program, length, out int written, ptr);
            return Encoding.UTF8.GetString(buffer, 0, Math.Max(0, written)).Trim();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(glslShaderProgram));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_programId != 0)
        {
            _gl.DeleteProgram(_programId);
            _programId = 0;
        }
    }

    private sealed unsafe class GLFunctions
    {
        private static GLFunctions? _cached;

        public readonly delegate* unmanaged[Stdcall]<uint, int> CreateShader;
        public readonly delegate* unmanaged[Stdcall]<int, int, byte**, int*, void> ShaderSource;
        public readonly delegate* unmanaged[Stdcall]<int, void> CompileShader;
        public readonly delegate* unmanaged[Stdcall]<int, uint, out int, void> GetShaderiv;
        public readonly delegate* unmanaged[Stdcall]<int, int, out int, byte*, void> GetShaderInfoLog;
        public readonly delegate* unmanaged[Stdcall]<int, void> DeleteShader;
        public readonly delegate* unmanaged[Stdcall]<int> CreateProgram;
        public readonly delegate* unmanaged[Stdcall]<int, int, void> AttachShader;
        public readonly delegate* unmanaged[Stdcall]<int, void> LinkProgram;
        public readonly delegate* unmanaged[Stdcall]<int, uint, out int, void> GetProgramiv;
        public readonly delegate* unmanaged[Stdcall]<int, int, out int, byte*, void> GetProgramInfoLog;
        public readonly delegate* unmanaged[Stdcall]<int, void> DeleteProgram;
        public readonly delegate* unmanaged[Stdcall]<int, void> UseProgram;
        public readonly delegate* unmanaged[Stdcall]<int, string, int> GetUniformLocation;
        public readonly delegate* unmanaged[Stdcall]<int, int, void> Uniform1i;
        public readonly delegate* unmanaged[Stdcall]<int, float, void> Uniform1f;
        public readonly delegate* unmanaged[Stdcall]<int, float, float, void> Uniform2f;
        public readonly delegate* unmanaged[Stdcall]<int, float, float, float, void> Uniform3f;
        public readonly delegate* unmanaged[Stdcall]<int, int, float*, void> Uniform3fv;
        public readonly delegate* unmanaged[Stdcall]<int, float, float, float, float, void> Uniform4f;
        public readonly delegate* unmanaged[Stdcall]<int, int, byte, float*, void> UniformMatrix4fv;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate nint SdlGLGetProcAddressDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string proc);

        private GLFunctions()
        {
            var resolver = ResolveLoader();
            CreateShader = (delegate* unmanaged[Stdcall]<uint, int>)LoadProc(resolver, "glCreateShader");
            ShaderSource = (delegate* unmanaged[Stdcall]<int, int, byte**, int*, void>)LoadProc(resolver, "glShaderSource");
            CompileShader = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glCompileShader");
            GetShaderiv = (delegate* unmanaged[Stdcall]<int, uint, out int, void>)LoadProc(resolver, "glGetShaderiv");
            GetShaderInfoLog = (delegate* unmanaged[Stdcall]<int, int, out int, byte*, void>)LoadProc(resolver, "glGetShaderInfoLog");
            DeleteShader = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glDeleteShader");
            CreateProgram = (delegate* unmanaged[Stdcall]<int>)LoadProc(resolver, "glCreateProgram");
            AttachShader = (delegate* unmanaged[Stdcall]<int, int, void>)LoadProc(resolver, "glAttachShader");
            LinkProgram = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glLinkProgram");
            GetProgramiv = (delegate* unmanaged[Stdcall]<int, uint, out int, void>)LoadProc(resolver, "glGetProgramiv");
            GetProgramInfoLog = (delegate* unmanaged[Stdcall]<int, int, out int, byte*, void>)LoadProc(resolver, "glGetProgramInfoLog");
            DeleteProgram = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glDeleteProgram");
            UseProgram = (delegate* unmanaged[Stdcall]<int, void>)LoadProc(resolver, "glUseProgram");
            GetUniformLocation = (delegate* unmanaged[Stdcall]<int, string, int>)LoadProc(resolver, "glGetUniformLocation");
            Uniform1i = (delegate* unmanaged[Stdcall]<int, int, void>)LoadProc(resolver, "glUniform1i");
            Uniform1f = (delegate* unmanaged[Stdcall]<int, float, void>)LoadProc(resolver, "glUniform1f");
            Uniform2f = (delegate* unmanaged[Stdcall]<int, float, float, void>)LoadProc(resolver, "glUniform2f");
            Uniform3f = (delegate* unmanaged[Stdcall]<int, float, float, float, void>)LoadProc(resolver, "glUniform3f");
            Uniform3fv = (delegate* unmanaged[Stdcall]<int, int, float*, void>)LoadProc(resolver, "glUniform3fv");
            Uniform4f = (delegate* unmanaged[Stdcall]<int, float, float, float, float, void>)LoadProc(resolver, "glUniform4f");
            UniformMatrix4fv = (delegate* unmanaged[Stdcall]<int, int, byte, float*, void>)LoadProc(resolver, "glUniformMatrix4fv");
        }

        public static GLFunctions Load() => _cached ??= new GLFunctions();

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
            throw new InvalidOperationException("Unable to locate SDL_GL_GetProcAddress for OpenGL shader compilation.");
        }

        private static nint LoadProc(Func<string, nint> resolver, string symbol)
        {
            nint ptr = resolver(symbol);
            if (ptr == 0)
                throw new InvalidOperationException($"OpenGL symbol '{symbol}' is unavailable in the current context.");
            return ptr;
        }
    }
}
