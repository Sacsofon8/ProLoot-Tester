using System.Runtime.InteropServices;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>
/// Журнал здоровья NVMe (SMART / Health Information Log) встроенного SSD Mac через плагин IOKit
/// IONVMeSMARTInterface — тот же способ, что у smartctl в macOS. Права администратора не нужны.
/// </summary>
public static unsafe class NvmeSmart
{
    public sealed record Log(byte CriticalWarning, float? TemperatureC, float AvailableSpare, float SpareThreshold, float PercentageUsed,
        double ReadGb, double WrittenGb, double PowerCycles, double PowerOnHours, double UnsafeShutdowns, double MediaErrors);

    private static Log? _cache;
    private static DateTime _cacheAt;
    private static bool _failed;

    /// <summary>Не чаще раза в 30 секунд: значения меняются медленно.</summary>
    public static Log? ReadCached()
    {
        if (_failed) return null;
        if (_cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromSeconds(30)) return _cache;
        _cache = Read();
        _cacheAt = DateTime.UtcNow;
        if (_cache == null) _failed = true;
        return _cache;
    }

    // UUID из IOKit/storage/nvme/NVMeSMARTLibExternal.h
    private static readonly byte[] UserClientType = [0xAA, 0x0F, 0xA6, 0xF9, 0xC2, 0xD6, 0x45, 0x7F, 0xB1, 0x0B, 0x59, 0xA1, 0x32, 0x53, 0x29, 0x2F];
    private static readonly byte[] SmartInterface = [0xCC, 0xD1, 0xDB, 0x19, 0xFD, 0x9A, 0x4D, 0xAF, 0xBF, 0x95, 0x12, 0x45, 0x4B, 0x23, 0x0A, 0xB6];
    private static readonly byte[] CFPlugInInterface = [0xC2, 0x44, 0xE8, 0x58, 0x10, 0x9C, 0x11, 0xD4, 0x91, 0xD4, 0x00, 0x50, 0xE4, 0xC6, 0x42, 0x6F];

    [StructLayout(LayoutKind.Sequential)]
    private struct UuidBytes { public ulong A, B; }

    private static UuidBytes Bytes(byte[] b) => new() { A = BitConverter.ToUInt64(b, 0), B = BitConverter.ToUInt64(b, 8) };

    public static Log? Read()
    {
        Log? result = null;
        try
        {
            IOKit.ForEach("IONVMeBlockStorageDevice", svc =>
            {
                var capable = IOKit.Property(svc, "NVMe SMART Capable");
                var ok = capable != IntPtr.Zero && CF.CFGetTypeID(capable) == CF.CFBooleanGetTypeID() && CF.CFBooleanGetValue(capable) != 0;
                if (capable != IntPtr.Zero) CF.CFRelease(capable);
                if (!ok) return true;
                result = ReadDevice(svc);
                return result == null;
            });
        }
        catch { result = null; }
        return result;
    }

    private static Log? ReadDevice(uint service)
    {
        if (IOKit.IOCreatePlugInInterfaceForService(service, CF.Uuid(UserClientType), CF.Uuid(CFPlugInInterface), out var plugin, out _) != 0 || plugin == null)
            return null;
        try
        {
            // IUnknown: [0] reserved, [1] QueryInterface, [2] AddRef, [3] Release
            var vtbl = *plugin;
            var query = (delegate* unmanaged<IntPtr**, UuidBytes, IntPtr***, int>)(void*)vtbl[1];
            IntPtr** smart = null;
            if (query(plugin, Bytes(SmartInterface), &smart) != 0 || smart == null) return null;
            try
            {
                // IONVMeSMARTInterface: IUnknown (4 указателя), version+revision (8 байт), затем SMARTReadData
                var sv = *smart;
                var readData = (delegate* unmanaged<IntPtr**, byte*, int>)(void*)sv[5];
                var log = stackalloc byte[512];
                new Span<byte>(log, 512).Clear();
                if (readData(smart, log) != 0) return null;
                return Parse(new ReadOnlySpan<byte>(log, 512));
            }
            finally
            {
                var release = (delegate* unmanaged<IntPtr**, uint>)(void*)(*smart)[3];
                release(smart);
            }
        }
        finally { IOKit.IODestroyPlugInInterface(plugin); }
    }

    private static double U128(ReadOnlySpan<byte> b, int offset) =>
        BitConverter.ToUInt64(b.Slice(offset, 8)) + BitConverter.ToUInt64(b.Slice(offset + 8, 8)) * 18446744073709551616.0;

    private static Log Parse(ReadOnlySpan<byte> b)
    {
        var kelvin = BitConverter.ToUInt16(b.Slice(1, 2));
        // Единица данных NVMe — 1000 блоков по 512 байт
        double Gb(double units) => units * 512000 / 1e9;
        return new Log(b[0], kelvin > 200 ? kelvin - 273.15f : null, b[3], b[4], b[5],
            Gb(U128(b, 32)), Gb(U128(b, 48)), U128(b, 112), U128(b, 128), U128(b, 144), U128(b, 160));
    }
}
