namespace ProLootTester.Services.Platform;

/// <summary>Какие тесты доступны на текущей системе.</summary>
public static class Caps
{
    /// <summary>Тест видеокарты: Direct3D 11 в Windows, Metal в macOS.</summary>
    public static bool GpuCompute => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Тест накопителя: IOCP в Windows, pread/pwrite без кэша в macOS и Linux.</summary>
    public static bool DiskBench => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    /// <summary>Системный раздел для тестов.</summary>
    public static string SystemMount => OperatingSystem.IsWindows()
        ? Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\"
        : "/";

    /// <summary>Как показывать раздел: «C:» в Windows, «/» в остальных.</summary>
    public static string MountLabel(string mount) => OperatingSystem.IsWindows() ? mount.TrimEnd('\\') : mount;
}
