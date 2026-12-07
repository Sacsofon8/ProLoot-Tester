using System.Reflection;
using System.Runtime.InteropServices;
using Silk.NET.Core.Contexts;

namespace ProLootTester.Bench3D;

/// <summary>
/// Загрузка wgpu_native обычным поиском .NET (он знает и папку распаковки однофайловой сборки),
/// а не загрузчиком Silk.NET, который её не видит.
/// </summary>
internal sealed class NativeContext : INativeContext
{
    private readonly IntPtr _handle;

    private NativeContext(IntPtr handle) => _handle = handle;

    public static NativeContext Load(string baseName)
    {
        string[] names = OperatingSystem.IsWindows() ? [baseName + ".dll", baseName]
            : OperatingSystem.IsMacOS() ? ["lib" + baseName + ".dylib", baseName]
            : ["lib" + baseName + ".so", baseName];
        var asm = Assembly.GetExecutingAssembly();
        foreach (var n in names)
        {
            var local = Path.Combine(AppContext.BaseDirectory, n);
            if (File.Exists(local) && NativeLibrary.TryLoad(local, out var h1)) return new NativeContext(h1);
            if (NativeLibrary.TryLoad(n, asm, null, out var h2)) return new NativeContext(h2);
        }
        throw new DllNotFoundException(baseName);
    }

    public nint GetProcAddress(string proc, int? slot = default) =>
        NativeLibrary.TryGetExport(_handle, proc, out var a) ? a : throw new EntryPointNotFoundException(proc);

    public bool TryGetProcAddress(string proc, out nint addr, int? slot = default) =>
        NativeLibrary.TryGetExport(_handle, proc, out addr);

    public void Dispose() { }
}
