using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace ProLootTester.Services;

/// <summary>
/// Условия прогона, которые сильно влияют на результат: питание, схема электропитания,
/// фоновая нагрузка, VBS. Нужны, чтобы на сайте можно было отсеивать «нечестные» сравнения.
/// </summary>
public static class RunInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>Средняя загрузка процессора за интервал (в процентах), до начала тестов.</summary>
    public static double? MeasureCpuLoad(TimeSpan interval)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            if (!GetSystemTimes(out var i1, out var k1, out var u1)) return null;
            Thread.Sleep(interval);
            if (!GetSystemTimes(out var i2, out var k2, out var u2)) return null;
            var idle = i2 - i1;
            var total = (k2 - k1) + (u2 - u1); // kernel включает idle
            return total <= 0 ? null : Math.Round(Math.Clamp((1 - idle / (double)total) * 100, 0, 100), 1);
        }
        catch { return null; }
    }

    /// <summary>"ac", "battery" или null.</summary>
    public static string? PowerSource()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            if (!GetSystemPowerStatus(out var s)) return null;
            return s.AcLineStatus switch { 1 => "ac", 0 => "battery", _ => null };
        }
        catch { return null; }
    }

    private static ManagementBaseObject? First(string wql, string scope = @"root\cimv2")
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            return searcher.Get().Cast<ManagementBaseObject>().FirstOrDefault();
        }
        catch { return null; }
    }

    private static string? Str(ManagementBaseObject? o, string prop)
    {
        try
        {
            var s = o?[prop]?.ToString()?.Trim();
            return string.IsNullOrEmpty(s) ? null : s;
        }
        catch { return null; }
    }

    /// <summary>Название активной схемы электропитания («Сбалансированная», «Высокая производительность»…).</summary>
    public static string? PowerPlan() =>
        Str(First("SELECT ElementName FROM Win32_PowerPlan WHERE IsActive = TRUE", @"root\cimv2\power"), "ElementName");

    /// <summary>Включена ли безопасность на основе виртуализации (снижает производительность в части задач).</summary>
    public static bool? VbsEnabled()
    {
        var o = First("SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard");
        if (o == null) return null;
        try { return Convert.ToInt32(o["VirtualizationBasedSecurityStatus"], CultureInfo.InvariantCulture) == 2; }
        catch { return null; }
    }

    public static JsonObject Bios()
    {
        var b = First("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
        string? date = null;
        try
        {
            var raw = Str(b, "ReleaseDate");
            if (raw != null) date = ManagementDateTimeConverter.ToDateTime(raw).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch { /* ignore */ }
        return new JsonObject
        {
            ["vendor"] = Str(b, "Manufacturer"),
            ["version"] = Str(b, "SMBIOSBIOSVersion"),
            ["date"] = date,
        };
    }
}
