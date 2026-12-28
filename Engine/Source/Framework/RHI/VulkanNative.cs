using System.Runtime.InteropServices;
using System.Text;

namespace Virgo.Framework.RHI;

/// <summary>Minimal Vulkan loader binding used to enumerate physical devices without creating a swapchain.</summary>
internal static unsafe class VulkanNative
{
    private const int StructureTypeApplicationInfo = 0;
    private const int StructureTypeInstanceCreateInfo = 1;
    private const uint ApiVersion10 = 0x00400000u;
    private const uint ApiVersion13 = 0x00403000u;
    private const int Success = 0;
    private const int Incomplete = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct VkApplicationInfoNative
    {
        public int SType;
        public IntPtr PNext;
        public IntPtr ApplicationName;
        public uint ApplicationVersion;
        public IntPtr EngineName;
        public uint EngineVersion;
        public uint ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkInstanceCreateInfoNative
    {
        public int SType;
        public IntPtr PNext;
        public uint Flags;
        public IntPtr PApplicationInfo;
        public uint EnabledLayerCount;
        public IntPtr PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public IntPtr PpEnabledExtensionNames;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EnumerateInstanceVersionDelegate(out uint apiVersion);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CreateInstanceDelegate(VkInstanceCreateInfoNative* createInfo, IntPtr allocator, out IntPtr instance);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyInstanceDelegate(IntPtr instance, IntPtr allocator);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EnumeratePhysicalDevicesDelegate(IntPtr instance, ref uint count, IntPtr devices);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetPhysicalDevicePropertiesDelegate(IntPtr device, IntPtr properties);

    private static IntPtr _module;
    private static bool _checked;
    private static EnumerateInstanceVersionDelegate? _enumerateVersion;
    private static CreateInstanceDelegate? _createInstance;
    private static DestroyInstanceDelegate? _destroyInstance;
    private static EnumeratePhysicalDevicesDelegate? _enumerateDevices;
    private static GetPhysicalDevicePropertiesDelegate? _getProperties;

    internal static string LoadError { get; private set; } = string.Empty;

    internal static bool TryLoad()
    {
        if (_checked) return _module != IntPtr.Zero;
        _checked = true;

        string[] candidates = OperatingSystem.IsWindows() ? ["vulkan-1.dll"] :
            OperatingSystem.IsMacOS() ? ["libvulkan.1.dylib", "libvulkan.dylib", "libMoltenVK.dylib"] :
            ["libvulkan.so.1", "libvulkan.so"];

        foreach (var candidate in candidates)
        {
            if (!NativeLibrary.TryLoad(candidate, out _module)) continue;

            _createInstance = Bind<CreateInstanceDelegate>("vkCreateInstance");
            _destroyInstance = Bind<DestroyInstanceDelegate>("vkDestroyInstance");
            _enumerateDevices = Bind<EnumeratePhysicalDevicesDelegate>("vkEnumeratePhysicalDevices");
            _getProperties = Bind<GetPhysicalDevicePropertiesDelegate>("vkGetPhysicalDeviceProperties");
            _enumerateVersion = Bind<EnumerateInstanceVersionDelegate>("vkEnumerateInstanceVersion");

            if (_createInstance is null || _destroyInstance is null || _enumerateDevices is null || _getProperties is null)
            {
                NativeLibrary.Free(_module);
                _module = IntPtr.Zero;
                LoadError = "vulkan-1 was loaded but required entry points are missing.";
                return false;
            }

            return true;
        }

        LoadError = "vulkan-1 native library was not found on this system.";
        return false;
    }

    private static T? Bind<T>(string export) where T : Delegate =>
        NativeLibrary.TryGetExport(_module, export, out var address)
            ? Marshal.GetDelegateForFunctionPointer<T>(address)
            : null;

    /// <summary>Enumerates physical devices. Returns false with <paramref name="error"/> set when Vulkan is unusable.</summary>
    internal static bool TryEnumerate(out List<RenderAdapterInfo> adapters, out string error)
    {
        adapters = [];
        error = string.Empty;
        if (!TryLoad())
        {
            error = LoadError;
            return false;
        }

        uint apiVersion = ApiVersion10;
        if (_enumerateVersion is not null && _enumerateVersion(out var reported) == Success && reported != 0)
            apiVersion = Math.Clamp(reported, ApiVersion10, ApiVersion13);

        IntPtr appName = Marshal.StringToHGlobalAnsi("Virgo Engine");
        IntPtr engineName = Marshal.StringToHGlobalAnsi("Virgo");
        IntPtr instance = IntPtr.Zero;
        try
        {
            var app = new VkApplicationInfoNative
            {
                SType = StructureTypeApplicationInfo,
                ApplicationName = appName,
                ApplicationVersion = MakeVersion(1, 1, 0),
                EngineName = engineName,
                EngineVersion = MakeVersion(1, 1, 0),
                ApiVersion = apiVersion
            };
            var createInfo = new VkInstanceCreateInfoNative
            {
                SType = StructureTypeInstanceCreateInfo,
                PApplicationInfo = (IntPtr)(&app)
            };

            int created = _createInstance!(&createInfo, IntPtr.Zero, out instance);
            if (created != Success)
            {
                error = $"vkCreateInstance failed with VkResult {created}.";
                return false;
            }

            uint count = 0;
            int queried = _enumerateDevices!(instance, ref count, IntPtr.Zero);
            if (queried != Success && queried != Incomplete)
            {
                error = $"vkEnumeratePhysicalDevices failed with VkResult {queried}.";
                return false;
            }
            if (count == 0)
            {
                error = "Vulkan reports no physical devices (no compatible driver installed).";
                return false;
            }

            return ReadDevices(instance, count, adapters, ref error);
        }
        finally
        {
            if (instance != IntPtr.Zero) _destroyInstance!(instance, IntPtr.Zero);
            Marshal.FreeHGlobal(appName);
            Marshal.FreeHGlobal(engineName);
        }
    }

    private static bool ReadDevices(IntPtr instance, uint count, List<RenderAdapterInfo> adapters, ref string error)
    {
        var handles = Marshal.AllocHGlobal((int)count * IntPtr.Size);
        var properties = Marshal.AllocHGlobal(2048);
        try
        {
            if (_enumerateDevices!(instance, ref count, handles) is not (Success or Incomplete))
            {
                error = "vkEnumeratePhysicalDevices failed while reading device handles.";
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                IntPtr device = Marshal.ReadIntPtr(handles, i * IntPtr.Size);
                for (int offset = 0; offset < 2048; offset += 8) Marshal.WriteInt64(properties, offset, 0);
                _getProperties!(device, properties);

                string name = ReadFixedString(properties, 20, 256);
                adapters.Add(new RenderAdapterInfo(string.IsNullOrWhiteSpace(name) ? "Unknown Vulkan device" : name, 0, device));
            }

            return adapters.Count > 0;
        }
        finally
        {
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(properties);
        }
    }

    private static string ReadFixedString(IntPtr buffer, int offset, int length)
    {
        var bytes = new byte[length];
        Marshal.Copy(buffer + offset, bytes, 0, length);
        int end = Array.IndexOf(bytes, (byte)0);
        if (end < 0) end = length;
        return Encoding.UTF8.GetString(bytes, 0, end).TrimEnd('\0');
    }

    private static uint MakeVersion(uint major, uint minor, uint patch) => (major << 22) | (minor << 12) | patch;
}
