using System.Globalization;
using System.Management;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace ProLootTester.Services;

/// <summary>Последний полный прогон теста дисков (для отправки в рейтинг).</summary>
public sealed record DiskRun(string? DiskModel, int FileSizeMiB, BenchMeasure?[,] Results);

public static class DiskRunStore
{
    public static DiskRun? Last;
}

/// <summary>
/// Сведения о компьютере в формате блока «system» схемы proloot.bench.result 1.0.
/// Серийные номера, имена компьютера и пользователя, буквы разделов сюда не попадают.
/// </summary>
public static class SystemSnapshot
{
    public static JsonObject Collect(List<DiskHealth>? disks)
    {
        if (!OperatingSystem.IsWindows()) return Platform.Posix.Snapshot(disks);
        var system = new JsonObject
        {
            ["os"] = Os(),
            ["device"] = Device(),
            ["cpu"] = Cpu(),
            ["memory"] = Memory(),
            ["gpus"] = Gpus(),
            ["storage"] = Storage(disks),
            ["displays"] = Displays(),
            ["battery"] = Battery(),
        };
        return system;
    }

    // ---------- WMI ----------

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

    private static string Str(ManagementBaseObject? o, string prop)
    {
        try { return o?[prop]?.ToString()?.Trim() ?? ""; }
        catch { return ""; }
    }

    private static double Num(ManagementBaseObject? o, string prop)
    {
        try
        {
            var v = o?[prop];
            return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }
        catch { return 0; }
    }

    private static readonly string[] Junk =
        ["To Be Filled By O.E.M.", "Default string", "System Product Name", "System manufacturer", "Not Applicable", "O.E.M."];

    private static string? Clean(string s)
    {
        foreach (var j in Junk) s = s.Replace(j, "", StringComparison.OrdinalIgnoreCase);
        s = s.Trim(' ', '-', '_', ',', '.');
        return s.Length == 0 || s == "0" ? null : s;
    }

    private static JsonNode? N(string? s) => s == null ? null : JsonValue.Create(s);
    private static JsonNode? N(double v) => v > 0 ? JsonValue.Create(v) : null;
    private static JsonNode? NInt(double v) => v > 0 ? JsonValue.Create((long)Math.Round(v)) : null;

    // ---------- Блоки ----------

    private static JsonObject Os()
    {
        var os = Query("SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem").FirstOrDefault();
        string? display = null, build = Str(os, "BuildNumber");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                display = key?.GetValue("DisplayVersion") as string;
                if (key?.GetValue("UBR") is int ubr) build = $"{build}.{ubr}";
            }
        }
        catch { /* ignore */ }

        var name = Str(os, "Caption").Replace("Microsoft ", "").Replace("Майкрософт ", "").Trim();
        if (name.Length == 0) name = System.Runtime.InteropServices.RuntimeInformation.OSDescription;

        return new JsonObject
        {
            ["name"] = name,
            ["version"] = N(display),
            ["build"] = N(build.Length > 0 ? build : null),
            ["arch"] = Environment.Is64BitOperatingSystem ? "x64" : "x86",
        };
    }

    private static JsonObject Device()
    {
        var cs = Query("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        var board = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var laptop = Query("SELECT Name FROM Win32_Battery").Count > 0;
        var boardName = Clean($"{Clean(Str(board, "Manufacturer"))} {Clean(Str(board, "Product"))}");
        return new JsonObject
        {
            ["form_factor"] = laptop ? "laptop" : "desktop",
            ["manufacturer"] = N(Clean(Str(cs, "Manufacturer"))),
            ["model"] = N(Clean(Str(cs, "Model"))),
            ["motherboard"] = N(boardName),
        };
    }

    private static JsonObject Cpu()
    {
        var cpu = Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize FROM Win32_Processor").FirstOrDefault();
        var name = Str(cpu, "Name");
        if (name.Length == 0) name = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "Unknown CPU";
        var vendorRaw = Str(cpu, "Manufacturer");
        var vendor = vendorRaw.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? "AMD"
            : vendorRaw.Contains("Intel", StringComparison.OrdinalIgnoreCase) || name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel"
            : vendorRaw.Length > 0 ? vendorRaw : null;
        var threads = Num(cpu, "NumberOfLogicalProcessors");
        return new JsonObject
        {
            ["name"] = name,
            ["vendor"] = N(vendor),
            ["cores"] = NInt(Num(cpu, "NumberOfCores")),
            ["threads"] = threads > 0 ? (long)threads : Environment.ProcessorCount,
            ["base_clock_mhz"] = NInt(Num(cpu, "MaxClockSpeed")),
            ["l2_kb"] = NInt(Num(cpu, "L2CacheSize")),
            ["l3_kb"] = NInt(Num(cpu, "L3CacheSize")),
        };
    }

    private static string? MemoryType(double smbios) => (int)smbios switch
    {
        20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2",
        29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5",
        _ => null,
    };

    private static JsonObject Memory()
    {
        var modules = Query("SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SMBIOSMemoryType FROM Win32_PhysicalMemory");
        var list = new JsonArray();
        double total = 0;
        string? type = null;
        double speed = 0;
        foreach (var m in modules)
        {
            var cap = Num(m, "Capacity");
            total += cap;
            var t = MemoryType(Num(m, "SMBIOSMemoryType"));
            var s = Num(m, "ConfiguredClockSpeed");
            if (s <= 0) s = Num(m, "Speed");
            type ??= t;
            if (s > speed) speed = s;
            list.Add(new JsonObject
            {
                ["capacity_gb"] = NInt(cap / (1L << 30)),
                ["type"] = N(t),
                ["speed_mts"] = NInt(s),
                ["manufacturer"] = N(Clean(Str(m, "Manufacturer"))),
                ["part_number"] = N(Clean(Str(m, "PartNumber"))),
            });
        }
        if (total <= 0)
        {
            var cs = Query("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem").FirstOrDefault();
            total = Num(cs, "TotalPhysicalMemory");
        }
        return new JsonObject
        {
            ["total_gb"] = NInt(total / (1L << 30)),
            ["type"] = N(type),
            ["speed_mts"] = NInt(speed),
            ["modules"] = list,
        };
    }

    private static JsonArray Gpus()
    {
        var all = Query("SELECT Name, AdapterRAM, DriverVersion, PNPDeviceID FROM Win32_VideoController");
        var real = all.Where(g => Str(g, "PNPDeviceID").StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)).ToList();
        if (real.Count == 0) real = all;

        var list = new JsonArray();
        foreach (var g in real)
        {
            var name = Str(g, "Name");
            var vendor = name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
                : name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD"
                : name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel"
                : null;
            var vram = GpuMemory(name) ?? (ulong)Num(g, "AdapterRAM");
            list.Add(new JsonObject
            {
                ["name"] = name,
                ["vendor"] = N(vendor),
                ["vram_mb"] = NInt(vram / 1048576.0),
                ["driver"] = N(Str(g, "DriverVersion") is { Length: > 0 } d ? d : null),
                ["discrete"] = IsDiscrete(name, vendor),
                ["pcie"] = LinkInfo.ForPnpId(Str(g, "PNPDeviceID"))?.ToJson(),
            });
        }

        // Дискретные — первыми: рейтинг GPU будет строиться по первой дискретной.
        var sorted = list.OrderByDescending(n => n!["discrete"]!.GetValue<bool>()).Select(n => n!.DeepClone()).ToArray();
        return new JsonArray(sorted);
    }

    /// <summary>Встроенная или дискретная: по названию, т.к. Windows этого напрямую не сообщает.</summary>
    private static bool IsDiscrete(string name, string? vendor)
    {
        var n = name.ToUpperInvariant();
        return vendor switch
        {
            "NVIDIA" => true,
            "Intel" => n.Contains("ARC") && !n.Contains("GRAPHICS ARC") || n.Contains(" A7") || n.Contains(" B5"),
            "AMD" => n.Contains(" RX ") || n.Contains("RX ") || n.Contains("PRO W") || n.Contains("VEGA 56") || n.Contains("VEGA 64"),
            _ => false,
        };
    }

    private static ulong? GpuMemory(string adapterName)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return null;
            foreach (var sub in cls.GetSubKeyNames().Where(x => x.All(char.IsDigit)))
            {
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k == null || !string.Equals(k.GetValue("DriverDesc") as string, adapterName, StringComparison.OrdinalIgnoreCase)) continue;
                    var v = k.GetValue("HardwareInformation.qwMemorySize") ?? k.GetValue("HardwareInformation.MemorySize");
                    switch (v)
                    {
                        case long l when l > 0: return (ulong)l;
                        case int i when i != 0: return (uint)i;
                        case byte[] b when b.Length >= 8: return BitConverter.ToUInt64(b, 0);
                        case byte[] b when b.Length >= 4: return BitConverter.ToUInt32(b, 0);
                    }
                }
                catch { /* нет доступа */ }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private static JsonArray Storage(List<DiskHealth>? disks)
    {
        var list = new JsonArray();
        if (disks == null) return list;
        var systemLetter = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
        for (int i = 0; i < disks.Count; i++)
        {
            var d = disks[i];
            var (verdict, _) = d.Evaluate();
            list.Add(new JsonObject
            {
                ["ref"] = $"disk{i}",
                ["model"] = d.Name,
                ["type"] = d.IsSsd ? "SSD" : d.MediaType == 3 ? "HDD" : null,
                ["bus"] = N(d.Bus.Length > 0 ? d.Bus : null),
                ["capacity_gb"] = NInt(d.Size / 1e9),
                ["link"] = d.Link?.ToJson(),
                ["system_drive"] = d.Volumes.Contains(systemLetter, StringComparer.OrdinalIgnoreCase),
                ["health"] = new JsonObject
                {
                    ["verdict"] = verdict switch { Health.Bad => "bad", Health.Warn => "caution", _ => "good" },
                    ["windows_status"] = d.WindowsHealth switch
                    {
                        Health.Good => "healthy",
                        Health.Warn => "warning",
                        Health.Bad => "unhealthy",
                        _ => null,
                    },
                    ["life_left_pct"] = d.Life is double life ? Math.Round(life) : null,
                    ["written_tb"] = d.DataWrittenGb is double w ? Math.Round(w / 1000, 2) : null,
                    ["power_on_hours"] = d.PowerOnHours is double h && h > 0 ? (long)h : null,
                },
            });
        }
        return list;
    }

    private static JsonArray Displays()
    {
        var list = new JsonArray();
        foreach (var g in Query("SELECT CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
        {
            var w = Num(g, "CurrentHorizontalResolution");
            var h = Num(g, "CurrentVerticalResolution");
            if (w <= 0 || h <= 0) continue;
            list.Add(new JsonObject
            {
                ["width"] = (long)w,
                ["height"] = (long)h,
                ["refresh_hz"] = NInt(Num(g, "CurrentRefreshRate") > 1 ? Num(g, "CurrentRefreshRate") : 0),
            });
        }
        return list;
    }

    private static JsonObject? Battery()
    {
        if (Query("SELECT Name FROM Win32_Battery").Count == 0) return null;
        var design = Num(Query("SELECT DesignedCapacity FROM BatteryStaticData", @"root\WMI").FirstOrDefault(), "DesignedCapacity");
        var full = Num(Query("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\WMI").FirstOrDefault(), "FullChargedCapacity");
        var cycles = Num(Query("SELECT CycleCount FROM BatteryCycleCount", @"root\WMI").FirstOrDefault(), "CycleCount");
        return new JsonObject
        {
            ["wear_pct"] = design > 0 && full > 0 ? Math.Round(Math.Max(0, (1 - full / design) * 100)) : null,
            ["cycles"] = NInt(cycles),
        };
    }
}
