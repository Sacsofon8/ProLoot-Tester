using System.Globalization;
using LibreHardwareMonitor.Hardware;

namespace ProLootTester.Services.Platform;

/// <summary>
/// Датчики Linux: hwmon (температуры, вентиляторы, напряжения, мощность), частоты ядер (cpufreq),
/// загрузка (/proc/stat), мощность процессора (RAPL) и батарея (power_supply).
/// Возвращает те же структуры, что и LibreHardwareMonitor в Windows.
/// </summary>
public static class Hwmon
{
    private static readonly object Lock = new();
    private static readonly Dictionary<string, (float Min, float Max)> Range = [];
    private static (long Idle, long Total)? _lastStat;
    private static (double Energy, DateTime At)? _lastRapl;
    private static float? _lastLoad, _lastRaplW;

    private static float? F(string path) => Posix.Num(path) is double d ? (float)d : null;

    private static SensorReading Make(string id, string name, SensorType type, float? value)
    {
        float? min = null, max = null;
        if (value is float v)
        {
            lock (Lock)
            {
                var r = Range.TryGetValue(id, out var x) ? (Math.Min(x.Min, v), Math.Max(x.Max, v)) : (v, v);
                Range[id] = r;
                (min, max) = r;
            }
        }
        return new SensorReading(id, name, type, value, min, max);
    }

    private static HardwareType TypeOf(string name) => name switch
    {
        "k10temp" or "coretemp" or "zenpower" or "cpu_thermal" => HardwareType.Cpu,
        "amdgpu" or "radeon" => HardwareType.GpuAmd,
        "nouveau" or "nvidia" => HardwareType.GpuNvidia,
        "i915" or "xe" => HardwareType.GpuIntel,
        "nvme" or "drivetemp" => HardwareType.Storage,
        _ when name.StartsWith("nct") || name.StartsWith("it87") || name.StartsWith("it86") || name.StartsWith("asus") || name.StartsWith("f71") => HardwareType.SuperIO,
        _ => HardwareType.Motherboard,
    };

    private static string Pretty(string name) => name switch
    {
        "k10temp" or "zenpower" => "AMD CPU",
        "coretemp" => "Intel CPU",
        "amdgpu" => "AMD GPU",
        "nvme" => "NVMe SSD",
        "acpitz" => "ACPI",
        _ => name,
    };

    public static List<HardwareReading> Read()
    {
        var list = new List<HardwareReading>();
        if (!Directory.Exists("/sys/class/hwmon")) return list;

        foreach (var dir in Directory.GetDirectories("/sys/class/hwmon").OrderBy(x => x))
        {
            var name = Posix.Read(Path.Combine(dir, "name")) ?? Path.GetFileName(dir);
            var sensors = new List<SensorReading>();
            foreach (var file in Directory.GetFiles(dir, "*_input").OrderBy(x => x))
            {
                var f = Path.GetFileName(file);
                var baseName = f[..^"_input".Length];
                var label = Posix.Read(Path.Combine(dir, baseName + "_label"));
                var id = $"{dir}/{baseName}";
                var raw = F(file);
                if (raw == null) continue;
                if (f.StartsWith("temp"))
                    sensors.Add(Make(id, label ?? "Temperature " + baseName[4..], SensorType.Temperature, raw / 1000));
                else if (f.StartsWith("fan"))
                    sensors.Add(Make(id, label ?? "Fan " + baseName[3..], SensorType.Fan, raw));
                else if (f.StartsWith("in"))
                    sensors.Add(Make(id, label ?? "Voltage " + baseName[2..], SensorType.Voltage, raw / 1000));
                else if (f.StartsWith("curr"))
                    sensors.Add(Make(id, label ?? "Current " + baseName[4..], SensorType.Current, raw / 1000));
                else if (f.StartsWith("power"))
                    sensors.Add(Make(id, label ?? (name == "amdgpu" ? "GPU Package" : "Power " + baseName[5..]), SensorType.Power, raw / 1e6f));
                else if (f.StartsWith("freq"))
                    sensors.Add(Make(id, label is { } l ? $"GPU Core {l}" : "GPU Core", SensorType.Clock, raw / 1e6f));
            }
            // amdgpu отдаёт мощность в power1_average (не *_input)
            foreach (var file in Directory.GetFiles(dir, "power*_average"))
                if (F(file) is float pw)
                    sensors.Add(Make(file, name == "amdgpu" ? "GPU Package" : "Power", SensorType.Power, pw / 1e6f));
            if (name == "amdgpu")
            {
                var busy = F(Path.Combine(dir, "device", "gpu_busy_percent"));
                if (busy != null) sensors.Add(Make(dir + "/busy", "GPU Core", SensorType.Load, busy));
            }
            if (sensors.Count > 0) list.Add(new HardwareReading(dir, Pretty(name), TypeOf(name), sensors));
        }

        // Процессор: частоты ядер, загрузка, мощность (RAPL)
        var cpu = list.FirstOrDefault(h => h.Type == HardwareType.Cpu);
        var cpuSensors = cpu?.Sensors ?? [];
        for (int i = 0; i < Environment.ProcessorCount; i++)
            if (F($"/sys/devices/system/cpu/cpu{i}/cpufreq/scaling_cur_freq") is float khz)
                cpuSensors.Add(Make($"cpufreq{i}", $"Core #{i + 1}", SensorType.Clock, khz / 1000));
        if (Load() is float load) cpuSensors.Add(Make("cpuload", "CPU Total", SensorType.Load, load));
        if (Rapl() is float w) cpuSensors.Add(Make("rapl", "CPU Package", SensorType.Power, w));
        if (cpu == null && cpuSensors.Count > 0) list.Insert(0, new HardwareReading("cpu", Posix.Cpu().Name, HardwareType.Cpu, cpuSensors));

        // Батарея
        if (Directory.Exists("/sys/class/power_supply"))
        {
            var bat = Posix.Battery();
            if (bat.Present)
            {
                var bs = new List<SensorReading>();
                if (bat.ChargePct is double c) bs.Add(Make("bat-level", "Charge Level", SensorType.Level, (float)c));
                if (bat.RemainingMWh is double r) bs.Add(Make("bat-rem", "Remaining Capacity", SensorType.Energy, (float)r));
                if (bat.FullMWh is double f) bs.Add(Make("bat-full", "Full Charged Capacity", SensorType.Energy, (float)f));
                if (bat.DesignMWh is double d) bs.Add(Make("bat-design", "Designed Capacity", SensorType.Energy, (float)d));
                if (bat.DischargeW is double dw) bs.Add(Make("bat-dis", "Discharge Rate", SensorType.Power, (float)dw));
                if (bat.ChargeW is double cw) bs.Add(Make("bat-chg", "Charge Rate", SensorType.Power, (float)cw));
                if (bat.VoltageV is double v) bs.Add(Make("bat-v", "Voltage", SensorType.Voltage, (float)v));
                if (bs.Count > 0) list.Add(new HardwareReading("battery", bat.Name ?? "Battery", HardwareType.Battery, bs));
            }
        }
        return list;
    }

    /// <summary>Общая загрузка процессора между двумя вызовами.</summary>
    private static float? Load()
    {
        var line = (Posix.Read("/proc/stat") ?? "").Split('\n').FirstOrDefault(l => l.StartsWith("cpu "));
        if (line == null) return null;
        var v = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => long.TryParse(x, out var n) ? n : 0).ToArray();
        if (v.Length < 5) return null;
        var idle = v[3] + v[4];
        var total = v.Sum();
        lock (Lock)
        {
            if (_lastStat is { } last && total > last.Total)
                _lastLoad = (float)Math.Clamp(100.0 * (1 - (idle - last.Idle) / (double)(total - last.Total)), 0, 100);
            _lastStat = (idle, total);
            return _lastLoad;
        }
    }

    /// <summary>Мощность процессора по счётчику энергии RAPL (если он доступен без root).</summary>
    private static float? Rapl()
    {
        var e = Posix.Num("/sys/class/powercap/intel-rapl:0/energy_uj");
        if (e == null) return null;
        lock (Lock)
        {
            var now = DateTime.UtcNow;
            if (_lastRapl is { } last && e > last.Energy && (now - last.At).TotalSeconds > 0.2)
                _lastRaplW = (float)((e.Value - last.Energy) / 1e6 / (now - last.At).TotalSeconds);
            _lastRapl = (e.Value, now);
            return _lastRaplW;
        }
    }

    /// <summary>Температура диска из hwmon (nvme / drivetemp), привязанного к /sys/block/X.</summary>
    public static double? DiskTemperature(string blockDir)
    {
        foreach (var sub in new[] { "device/hwmon", "device/device/hwmon", "device" })
        {
            var path = Path.Combine(blockDir, sub);
            if (!Directory.Exists(path)) continue;
            foreach (var h in Directory.GetDirectories(path, "hwmon*"))
                if (Posix.Num(Path.Combine(h, "temp1_input")) is double t) return t / 1000;
        }
        return null;
    }

    public static string Fmt(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
}
