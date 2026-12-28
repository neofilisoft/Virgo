using System.Runtime.InteropServices;
using System.Text;

namespace Virgo.Framework.RHI;

/// <summary>DXGI adapter enumeration used by the Direct3D 12 backend.</summary>
internal static unsafe class Direct3D12Native
{
    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private const int AdapterDescSize = 320;
    private const uint DxgiAdapterFlagSoftware = 2;

    /// <summary>True when the platform DXGI and D3D12 libraries are present.</summary>
    internal static bool IsAvailable =>
        OperatingSystem.IsWindows() &&
        NativeLibrary.TryLoad("dxgi.dll", out _) &&
        NativeLibrary.TryLoad("d3d12.dll", out _);

    /// <summary>Enumerates hardware adapters through IDXGIFactory1::EnumAdapters1.</summary>
    internal static bool TryEnumerate(out List<RenderAdapterInfo> adapters, out string error)
    {
        adapters = [];
        error = string.Empty;

        if (!OperatingSystem.IsWindows())
        {
            error = "Direct3D 12 is only available on Windows.";
            return false;
        }

        if (!NativeLibrary.TryLoad("dxgi.dll", out IntPtr module))
        {
            error = "dxgi.dll could not be loaded.";
            return false;
        }

        if (!NativeLibrary.TryGetExport(module, "CreateDXGIFactory1", out IntPtr address))
        {
            error = "CreateDXGIFactory1 export is missing from dxgi.dll.";
            return false;
        }

        var createFactory = Marshal.GetDelegateForFunctionPointer<CreateDXGIFactory1Delegate>(address);
        IntPtr factory = IntPtr.Zero;
        try
        {
            Guid iid = IidFactory1;
            if (createFactory(ref iid, out factory) < 0 || factory == IntPtr.Zero)
            {
                error = "CreateDXGIFactory1 failed.";
                return false;
            }

            var vtable = *(IntPtr**)factory;
            // IDXGIFactory1::EnumAdapters1 is slot 12 on the IDXGIFactory1 vtable.
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)vtable[12];

            for (uint index = 0; ; index++)
            {
                IntPtr adapter = IntPtr.Zero;
                int hr = enumAdapters1(factory, index, &adapter);
                if (hr != 0 || adapter == IntPtr.Zero)
                {
                    if (index == 0) error = $"DXGI reported no adapters (HRESULT 0x{hr:X8}).";
                    break;
                }

                try
                {
                    ReadAdapter(adapter, adapters);
                }
                finally
                {
                    Release(adapter);
                }
            }

            if (adapters.Count == 0 && error.Length == 0)
                error = "DXGI reported only software adapters, which Virgo does not offer as render targets.";

            return adapters.Count > 0;
        }
        finally
        {
            if (factory != IntPtr.Zero) Release(factory);
        }
    }

    private static void ReadAdapter(IntPtr adapter, List<RenderAdapterInfo> adapters)
    {
        var vtable = *(IntPtr**)adapter;
        // IDXGIAdapter::GetDesc is slot 8 on the IDXGIAdapter vtable.
        var getDesc = (delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)vtable[8];
        byte* buffer = stackalloc byte[AdapterDescSize];
        if (getDesc(adapter, buffer) < 0) return;

        string name = ReadWideString(buffer, 0, 128);
        long videoMemory = *(long*)(buffer + 272);
        uint flags = *(uint*)(buffer + 304);
        if ((flags & DxgiAdapterFlagSoftware) != 0) return;

        adapters.Add(new RenderAdapterInfo(string.IsNullOrWhiteSpace(name) ? "Unknown DXGI adapter" : name, videoMemory, adapter));
    }

    private static string ReadWideString(byte* buffer, int offset, int charCount)
    {
        var chars = new char[charCount];
        for (int i = 0; i < charCount; i++)
        {
            short value = (short)((buffer[offset + i * 2 + 1] << 8) | buffer[offset + i * 2]);
            if (value == 0) break;
            chars[i] = (char)value;
        }
        return new string(chars).TrimEnd('\0');
    }

    private static void Release(IntPtr comObject)
    {
        var vtable = *(IntPtr**)comObject;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtable[2];
        release(comObject);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateDXGIFactory1Delegate(ref Guid riid, out IntPtr factory);
}
