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
        if (OperatingSystem.IsLinux())
        {
            static (long Idle, long Total)? Stat()
            {
                var line = Platform.Posix.Read("/proc/stat")?.Split('\n').FirstOrDefault(l => l.StartsWith("cpu "));
                if (line == null) return null;
                var v = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => long.TryParse(x, out var n) ? n : 0).ToArray();
                return v.Length < 5 ? null : (v[3] + v[4], v.Sum());
            }
            var a = Stat();
            Thread.Sleep(interval);
            var b = Stat();
            if (a == null || b == null || b.Value.Total <= a.Value.Total) return null;
            return Math.Round(Math.Clamp(100.0 * (1 - (b.Value.Idle - a.Value.Idle) / (double)(b.Value.Total - a.Value.Total)), 0, 100), 1);
        }
        if (OperatingSystem.IsMacOS())
        {
            var a = Platform.Mac.MacSensors.CpuTicks();
            Thread.Sleep(interval);
            var b = Platform.Mac.MacSensors.CpuTicks();
            if (a == null || b == null || b.Value.Total <= a.Value.Total) return null;
            return Math.Round(Math.Clamp(100.0 * (b.Value.Busy - a.Value.Busy) / (b.Value.Total - a.Value.Total), 0, 100), 1);
        }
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
        if (!OperatingSystem.IsWindows()) return Platform.Posix.AcOnline() switch { true => "ac", false => "battery", _ => null };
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
    public static string? PowerPlan() => OperatingSystem.IsWindows()
        ? Str(First("SELECT ElementName FROM Win32_PowerPlan WHERE IsActive = TRUE", @"root\cimv2\power"), "ElementName")
        : OperatingSystem.IsMacOS() ? MacPowerMode()
        : Platform.Posix.Read("/sys/firmware/acpi/platform_profile");

    /// <summary>
    /// Режим энергопотребления macOS для текущего источника питания (pmset -g):
    /// powermode 0 — автоматически, 1 — энергосбережение, 2 — высокая мощность; у старых систем — lowpowermode.
    /// </summary>
    private static string? MacPowerMode()
    {
        var o = Platform.Posix.Run("pmset", "-g");
        if (o == null) return null;
        int? Val(string key) => System.Text.RegularExpressions.Regex.Match(o, @"^\s*" + key + @"\s+(\d+)", System.Text.RegularExpressions.RegexOptions.Multiline)
            is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
        var mode = Val("powermode") ?? (Val("lowpowermode") == 1 ? 1 : (int?)null) ?? 0;
        return mode switch { 1 => "Low Power", 2 => "High Power", _ => "Automatic" };
    }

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
