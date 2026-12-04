using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>Сведения о Mac: модель, чип Apple, память, SSD, батарея (system_profiler, sysctl, ioreg).</summary>
public static class MacInfo
{
    private static JsonNode? _profile;
    private static readonly object Lock = new();

    /// <summary>Один вызов system_profiler на все нужные разделы (2–5 с), результат кэшируется.</summary>
    private static JsonNode? Profile()
    {
        lock (Lock)
        {
            if (_profile != null) return _profile;
            var json = Posix.Run("system_profiler",
                "SPHardwareDataType SPDisplaysDataType SPNVMeDataType SPStorageDataType SPMemoryDataType SPPowerDataType -json", 30000);
            try { _profile = json != null ? JsonNode.Parse(json) : null; }
            catch { _profile = null; }
            return _profile;
        }
    }

    private static JsonNode? First(string type) => Profile()?[type]?.AsArray().FirstOrDefault();

    private static string? Str(JsonNode? n, string key)
    {
        try { return n?[key]?.GetValue<string>()?.Trim() is { Length: > 0 } s ? s : null; }
        catch { return n?[key]?.ToString(); }
    }

    public static bool AppleSilicon => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

    public static string? Sysctl(string name) => Posix.Run("sysctl", "-n " + name);

    private static int SysctlInt(string name) => int.TryParse(Sysctl(name), out var v) ? v : 0;

    // ---------- Компьютер ----------

    /// <summary>«MacBook Pro», «Mac mini»…</summary>
    public static string? MachineName => Str(First("SPHardwareDataType"), "machine_name");

    /// <summary>Идентификатор модели: «Mac15,3».</summary>
    public static string? ModelId => Str(First("SPHardwareDataType"), "machine_model") ?? Sysctl("hw.model");

    /// <summary>Номер модели для заказа: «MRX33LL/A».</summary>
    public static string? ModelNumber => Str(First("SPHardwareDataType"), "model_number");

    /// <summary>Версия системной прошивки (iBoot).</summary>
    public static string? Firmware => Str(First("SPHardwareDataType"), "boot_rom_version");

    // ---------- Чип ----------

    /// <summary>«Apple M3 Pro».</summary>
    public static string ChipName => Known(Str(First("SPHardwareDataType"), "chip_type")) ?? Known(Sysctl("machdep.cpu.brand_string")) ?? "Apple";

    /// <summary>В виртуальной машине system_profiler отвечает «Unknown».</summary>
    private static string? Known(string? s) => s == null || s.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? null : s;

    public static int PerformanceCores => SysctlInt("hw.perflevel0.physicalcpu");
    public static int EfficiencyCores => SysctlInt("hw.perflevel1.physicalcpu");

    /// <summary>L2 кластеров производительных и энергоэффективных ядер, КиБ.</summary>
    public static (long PKb, long EKb) L2 => (SysctlLong("hw.perflevel0.l2cachesize") / 1024, SysctlLong("hw.perflevel1.l2cachesize") / 1024);

    private static long SysctlLong(string name) => long.TryParse(Sysctl(name), out var v) ? v : 0;

    private static int? _gpuCores;

    /// <summary>Число ядер GPU (gpu-core-count у AGXAccelerator).</summary>
    public static int GpuCores()
    {
        if (_gpuCores is int c) return c;
        var o = Posix.Run("ioreg", "-rd1 -c AGXAccelerator") ?? "";
        var m = Regex.Match(o, "\"gpu-core-count\"\\s*=\\s*(\\d+)");
        if (!m.Success)
        {
            var d = First("SPDisplaysDataType");
            m = Regex.Match(Str(d, "sppci_cores") ?? "", @"(\d+)");
        }
        _gpuCores = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        return _gpuCores.Value;
    }

    public static string? MetalFamily => Str(First("SPDisplaysDataType"), "spdisplays_mtlgpufamilysupport")?.Replace("spdisplays_", "").Replace("metal", "Metal ");

    // ---------- Память ----------

    /// <summary>Тип памяти: «LPDDR5».</summary>
    public static string? MemoryType => Known(Str(First("SPMemoryDataType"), "dimm_type"));

    public static string? MemoryVendor => Known(Str(First("SPMemoryDataType"), "dimm_manufacturer"));

    /// <summary>
    /// Скорость памяти Apple Silicon (MT/s) по чипу: macOS её не сообщает, но для каждого чипа она одна.
    /// </summary>
    public static int? MemorySpeed
    {
        get
        {
            var chip = ChipName;
            if (!chip.StartsWith("Apple M", StringComparison.Ordinal)) return null;
            var m = Regex.Match(chip, @"Apple M(\d+)\s*(Pro|Max|Ultra)?");
            if (!m.Success) return null;
            var gen = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var tier = m.Groups[2].Value;
            return gen switch
            {
                1 => tier.Length == 0 ? 4266 : 6400,
                2 or 3 => 6400,
                4 => tier.Length == 0 ? 7500 : 8533,
                _ => null,
            };
        }
    }

    // ---------- Накопитель ----------

    public sealed record Ssd(string Name, string? Firmware, string? Serial, long Bytes, string? Smart, bool? Trim);

    public static List<Ssd> Ssds()
    {
        var list = new List<Ssd>();
        foreach (var ctl in Profile()?["SPNVMeDataType"]?.AsArray() ?? [])
            foreach (var item in ctl?["_items"]?.AsArray() ?? [])
            {
                long bytes = 0;
                try { bytes = item?["size_in_bytes"]?.GetValue<long>() ?? 0; } catch { /* ignore */ }
                list.Add(new Ssd(Str(item, "device_model") ?? Str(item, "_name") ?? "Apple SSD", Str(item, "device_revision"),
                    Str(item, "device_serial"), bytes, Str(item, "smart_status"), Str(item, "spnvme_trim_support") is { } t ? t == "Yes" : null));
            }
        return list;
    }

    // ---------- Батарея ----------

    /// <summary>Состояние батареи по оценке macOS («Good», «Service Recommended») и максимальная ёмкость в %.</summary>
    public static (string? Condition, double? MaxCapacityPct) BatteryHealth()
    {
        var power = Profile()?["SPPowerDataType"]?.AsArray();
        var bat = power?.FirstOrDefault(p => p?["sppower_battery_health_info"] != null)?["sppower_battery_health_info"];
        var cond = Str(bat, "sppower_battery_health");
        var max = Str(bat, "sppower_battery_health_maximum_capacity");
        double? pct = max != null && double.TryParse(max.TrimEnd('%', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        return (cond, pct);
    }

    // ---------- Дисплеи ----------

    public sealed record Display(string Name, string? Resolution, bool Internal);

    public static List<Display> Displays()
    {
        var list = new List<Display>();
        foreach (var g in Profile()?["SPDisplaysDataType"]?.AsArray() ?? [])
            foreach (var d in g?["spdisplays_ndrvs"]?.AsArray() ?? [])
                list.Add(new Display(Str(d, "_name") ?? "Display",
                    Str(d, "_spdisplays_resolution") ?? Str(d, "spdisplays_resolution"),
                    Str(d, "spdisplays_connection_type") == "spdisplays_internal"));
        return list;
    }
}
