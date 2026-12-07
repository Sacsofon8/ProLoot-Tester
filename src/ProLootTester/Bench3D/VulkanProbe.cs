using System.Runtime.InteropServices;

namespace ProLootTester.Bench3D;

/// <summary>
/// Быстрая проверка, что в системе есть рабочий драйвер Vulkan: загрузчик есть, а видеокарт может не быть.
/// Без неё wgpu аварийно завершает процесс при создании поверхности окна.
/// </summary>
internal static unsafe class VulkanProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct InstanceCreateInfo
    {
        public int SType;
        public void* PNext;
        public uint Flags;
        public void* AppInfo;
        public uint LayerCount;
        public void* Layers;
        public uint ExtensionCount;
        public void* Extensions;
    }

    /// <summary>Число видеокарт с Vulkan; null — драйвера нет вовсе.</summary>
    public static int? DeviceCount()
    {
        string lib = OperatingSystem.IsWindows() ? "vulkan-1" : OperatingSystem.IsMacOS() ? "libvulkan.1.dylib" : "libvulkan.so.1";
        if (!NativeLibrary.TryLoad(lib, out var h)) return null;
        try
        {
            if (!NativeLibrary.TryGetExport(h, "vkCreateInstance", out var create) ||
                !NativeLibrary.TryGetExport(h, "vkEnumeratePhysicalDevices", out var enumerate) ||
                !NativeLibrary.TryGetExport(h, "vkDestroyInstance", out var destroy)) return null;
            var info = new InstanceCreateInfo { SType = 1 };
            nint instance = 0;
            int r = ((delegate* unmanaged<InstanceCreateInfo*, void*, nint*, int>)create)(&info, null, &instance);
            if (r != 0 || instance == 0) return null;
            uint count = 0;
            ((delegate* unmanaged<nint, uint*, nint*, int>)enumerate)(instance, &count, null);
            ((delegate* unmanaged<nint, void*, void>)destroy)(instance, null);
            return (int)count;
        }
        catch { return null; }
    }
}
