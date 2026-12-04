using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ProLootTester.Services;

/// <summary>Состояние батареи (все батареи ноутбука вместе).</summary>
public sealed record BatteryState(
    bool Present,
    string? Name,
    string? Manufacturer,
    double? DesignMWh,
    double? FullMWh,
    double? RemainingMWh,
    double? ChargePct,
    double? DischargeW,
    double? ChargeW,
    double? VoltageV,
    int? Cycles,
    bool? OnAc,
    int? WindowsEstimateMin)
{
    /// <summary>Сколько осталось от заявленной ёмкости, %.</summary>
    public double? HealthPct => DesignMWh > 0 && FullMWh > 0 ? Math.Min(100, FullMWh.Value / DesignMWh.Value * 100) : null;
}

/// <summary>Итог теста автономности.</summary>
public sealed record BatteryRunResult(
    DateTimeOffset StartedAt,
    string Profile,
    string Mode,
    double DurationMin,
    double StartPct,
    double EndPct,
    double DrainedMWh,
    double AvgW,
    double? FullMWh,
    double? DesignMWh,
    bool Completed,
    string? StopReason)
{
    /// <summary>Сколько проживёт от полного заряда (100 → 0 %) при этой нагрузке, минут.</summary>
    public double? RuntimeFullMin => AvgW > 0.3 && FullMWh > 0 ? FullMWh / 1000 / AvgW * 60 : null;
    /// <summary>То же для новой батареи (заявленная ёмкость).</summary>
    public double? RuntimeNewMin => AvgW > 0.3 && DesignMWh > 0 ? DesignMWh / 1000 / AvgW * 60 : null;
}

/// <summary>Чтение батареи через WMI и Win32; хранение результата теста автономности.</summary>
public static class BatteryService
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

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001, EsDisplayRequired = 0x00000002;

    /// <summary>Не давать системе уснуть и гасить экран во время теста.</summary>
    public static void KeepAwake(bool on)
    {
        if (!OperatingSystem.IsWindows()) { Platform.Posix.KeepAwake(on); return; }
        try { SetThreadExecutionState(on ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous); }
        catch { /* ignore */ }
    }

    private static List<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        if (!OperatingSystem.IsWindows()) return [];
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch { return []; }
    }

    private static double? Num(ManagementBaseObject o, string prop)
    {
        try
        {
            var v = o[prop];
            if (v == null) return null;
            var d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            return d > 0 && d < 1e9 ? d : null;
        }
        catch { return null; }
    }

    private static string? Str(ManagementBaseObject o, string prop)
    {
        try
        {
            var s = o[prop]?.ToString()?.Trim();
            return string.IsNullOrEmpty(s) ? null : s;
        }
        catch { return null; }
    }

    private static double? Sum(List<ManagementBaseObject> list, string prop)
    {
        double total = 0;
        bool any = false;
        foreach (var o in list)
            if (Num(o, prop) is double v) { total += v; any = true; }
        return any ? total : null;
    }

    /// <summary>Полное чтение (WMI, около 100–300 мс): вызывать не из UI-потока.</summary>
    public static BatteryState Read()
    {
        if (!OperatingSystem.IsWindows()) return Platform.Posix.Battery();
        bool? onAc = null;
        double? pct = null;
        int? estimate = null;
        bool hasBattery = false;
        if (OperatingSystem.IsWindows() && GetSystemPowerStatus(out var ps))
        {
            onAc = ps.AcLineStatus switch { 1 => true, 0 => false, _ => null };
            hasBattery = ps.BatteryFlag != 128 && ps.BatteryFlag != 255;
            if (ps.BatteryLifePercent <= 100) pct = ps.BatteryLifePercent;
            if (ps.BatteryLifeTime > 0) estimate = ps.BatteryLifeTime / 60;
        }

        var win = Query("SELECT Name, EstimatedChargeRemaining FROM Win32_Battery");
        if (win.Count == 0 && !hasBattery)
            return new BatteryState(false, null, null, null, null, null, null, null, null, null, null, onAc, null);

        var stat = Query("SELECT DesignedCapacity, ManufactureName, DeviceName FROM BatteryStaticData", @"root\WMI");
        var full = Query("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\WMI");
        var cycles = Query("SELECT CycleCount FROM BatteryCycleCount", @"root\WMI");
        var status = Query("SELECT RemainingCapacity, DischargeRate, ChargeRate, Voltage FROM BatteryStatus", @"root\WMI");

        var name = win.Select(o => Str(o, "Name")).FirstOrDefault(s => s != null) ?? stat.Select(o => Str(o, "DeviceName")).FirstOrDefault(s => s != null);
        var maker = stat.Select(o => Str(o, "ManufactureName")).FirstOrDefault(s => s != null);
        var cyc = Sum(cycles, "CycleCount");
        var volt = status.Select(o => Num(o, "Voltage")).FirstOrDefault(v => v != null);
        var discharge = Sum(status, "DischargeRate");
        var charge = Sum(status, "ChargeRate");
        pct ??= win.Select(o => Num(o, "EstimatedChargeRemaining")).FirstOrDefault(v => v != null);

        return new BatteryState(true, name, maker,
            Sum(stat, "DesignedCapacity"), Sum(full, "FullChargedCapacity"), Sum(status, "RemainingCapacity"),
            pct, discharge / 1000, charge / 1000, volt / 1000, cyc is double c ? (int?)(int)c : null, onAc, estimate);
    }

    /// <summary>Быстрое чтение питания (Win32): от сети ли и процент заряда.</summary>
    public static (bool? OnAc, double? Pct) Quick()
    {
        if (!OperatingSystem.IsWindows())
        {
            var b = Platform.Posix.Battery();
            return (Platform.Posix.AcOnline() ?? b.OnAc, b.ChargePct);
        }
        if (!OperatingSystem.IsWindows() || !GetSystemPowerStatus(out var ps)) return (null, null);
        return (ps.AcLineStatus switch { 1 => true, 0 => false, _ => null },
                ps.BatteryLifePercent <= 100 ? ps.BatteryLifePercent : null);
    }

    /// <summary>Отчёт Windows о батарее (powercfg /batteryreport): история ёмкости и автономности.</summary>
    public static async Task<string?> OpenWindowsReportAsync()
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "ProLoot-battery-report.html");
            var psi = new ProcessStartInfo("powercfg", $"/batteryreport /output \"{path}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return null;
            await p.WaitForExitAsync();
            if (!File.Exists(path)) return null;
            SensorService.OpenUrl(path);
            return path;
        }
        catch { return null; }
    }

    // ---------- Сохранённый результат ----------

    private static string StoreFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProLootTester", "battery-last.json");

    public static void Save(BatteryRunResult r)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoreFile)!);
            File.WriteAllText(StoreFile, JsonSerializer.Serialize(r));
        }
        catch { /* ignore */ }
    }

    public static BatteryRunResult? Load()
    {
        try { return File.Exists(StoreFile) ? JsonSerializer.Deserialize<BatteryRunResult>(File.ReadAllText(StoreFile)) : null; }
        catch { return null; }
    }
}
