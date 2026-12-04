using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ProLootTester.Localization;
using ProLootTester.UI;

namespace ProLootTester.Services.Platform;

/// <summary>Общие помощники для Linux и macOS: чтение файлов /sys и /proc, запуск системных утилит.</summary>
public static class Posix
{
    public static bool IsLinux => OperatingSystem.IsLinux();
    public static bool IsMac => OperatingSystem.IsMacOS();

    public static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch { return null; }
    }

    public static double? Num(string path) =>
        double.TryParse(Read(path), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Запустить утилиту и вернуть её вывод (или null). Таймаут — чтобы зависшая утилита не держала программу.</summary>
    public static string? Run(string file, string args, int timeoutMs = 8000)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return null;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { /* ignore */ } return null; }
            return p.ExitCode == 0 ? output.Result.Trim() : null;
        }
        catch { return null; }
    }

    /// <summary>Скорость PCIe из sysfs: «16.0 GT/s PCIe» → поколение 4.</summary>
    public static int PcieGen(string? speed)
    {
        if (speed == null) return 0;
        var m = Regex.Match(speed, @"([\d.]+)\s*GT/s");
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var gt)) return 0;
        return gt switch { < 3 => 1, < 6 => 2, < 10 => 3, < 20 => 4, < 40 => 5, _ => 6 };
    }

    public static BusLink? PciLink(string devicePath)
    {
        var cur = PcieGen(Read(Path.Combine(devicePath, "current_link_speed")));
        var max = PcieGen(Read(Path.Combine(devicePath, "max_link_speed")));
        if (cur == 0 && max == 0) return null;
        int W(string f) => int.TryParse(Read(Path.Combine(devicePath, f)), out var w) && w is > 0 and <= 32 ? w : 0;
        return new BusLink("pcie", cur, W("current_link_width"), max, W("max_link_width"));
    }

    public static string RuntimePlatform =>
        System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier is { Length: > 0 } rid ? rid : "unknown";

    // ---------- Сведения о системе ----------

    public sealed record GpuInfo(string Name, string? Vendor, long VramMb, string? Driver, bool Discrete, BusLink? Link);

    public sealed record OsInfo(string Name, string Version, string Build, string Arch);

    public static OsInfo Os()
    {
        var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        if (IsMac)
        {
            var name = Run("sw_vers", "-productName") ?? "macOS";
            return new OsInfo(name, Run("sw_vers", "-productVersion") ?? "", Run("sw_vers", "-buildVersion") ?? "", arch);
        }
        var rel = OsRelease();
        var pretty = rel.GetValueOrDefault("NAME") ?? "Linux";
        var version = rel.GetValueOrDefault("VERSION_ID") ?? rel.GetValueOrDefault("BUILD_ID") ?? "";
        return new OsInfo(pretty, version, Read("/proc/sys/kernel/osrelease") ?? "", arch);
    }

    public static Dictionary<string, string> OsRelease()
    {
        var d = new Dictionary<string, string>();
        foreach (var line in (Read("/etc/os-release") ?? "").Split('\n'))
        {
            var i = line.IndexOf('=');
            if (i > 0) d[line[..i]] = line[(i + 1)..].Trim('"');
        }
        return d;
    }

    public static (string? Vendor, string? Model, string? Board, string FormFactor) Device()
    {
        if (IsMac)
        {
            var id = Mac.MacInfo.ModelId;
            var machine = Mac.MacInfo.MachineName;
            var model = machine != null && id != null ? $"{machine} ({id})" : machine ?? id;
            var ff = (machine ?? id ?? "").Contains("Book", StringComparison.OrdinalIgnoreCase) ? "laptop" : "desktop";
            return ("Apple", model, null, ff);
        }
        var vendor = Read("/sys/class/dmi/id/sys_vendor");
        var product = Read("/sys/class/dmi/id/product_name");
        var board = string.Join(" ", new[] { Read("/sys/class/dmi/id/board_vendor"), Read("/sys/class/dmi/id/board_name") }.Where(s => !string.IsNullOrEmpty(s)));
        var chassis = (int)(Num("/sys/class/dmi/id/chassis_type") ?? 0);
        var form = chassis switch
        {
            8 or 9 or 10 or 14 or 31 or 32 => "laptop",
            30 => "tablet",
            3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 or 35 or 36 => "desktop",
            _ => Directory.Exists("/sys/class/power_supply") && Directory.GetDirectories("/sys/class/power_supply", "BAT*").Length > 0 ? "laptop" : "unknown",
        };
        // Steam Deck и другие портативные консоли
        if (product != null && (product.Contains("Jupiter") || product.Contains("Galileo") || product.Contains("ROG Ally") || product.Contains("Legion Go")))
            form = "handheld";
        return (vendor, product, board.Length > 0 ? board : null, form);
    }

    public sealed record CpuInfo(string Name, int Cores, int Threads, double? MaxMhz, long? L2Kb, long? L3Kb);

    public static CpuInfo Cpu()
    {
        var threads = Environment.ProcessorCount;
        if (IsMac)
        {
            var name = Mac.MacInfo.ChipName;
            int.TryParse(Run("sysctl", "-n hw.physicalcpu"), out var cores);
            long.TryParse(Run("sysctl", "-n hw.l2cachesize"), out var l2);
            long.TryParse(Run("sysctl", "-n hw.l3cachesize"), out var l3);
            // У Apple Silicon L2 общий на кластер: складываем кластеры P и E
            if (Mac.MacInfo.AppleSilicon && Mac.MacInfo.L2 is { PKb: > 0 } cl)
                l2 = (cl.PKb + cl.EKb) * 1024;
            var maxMhz = Mac.MacInfo.AppleSilicon ? Mac.MacSensors.MaxCpuMhz : null;
            return new CpuInfo(name, cores > 0 ? cores : threads, threads, maxMhz, l2 > 0 ? l2 / 1024 : null, l3 > 0 ? l3 / 1024 : null);
        }
        var info = Read("/proc/cpuinfo") ?? "";
        var model = Regex.Match(info, @"^model name\s*:\s*(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
        if (model.Length == 0) model = Regex.Match(info, @"^(Hardware|Processor)\s*:\s*(.+)$", RegexOptions.Multiline).Groups[2].Value.Trim();
        // Физические ядра: уникальные пары (physical id, core id)
        var pairs = Regex.Matches(info, @"physical id\s*:\s*(\d+)[\s\S]*?core id\s*:\s*(\d+)").Select(m => m.Groups[1].Value + ":" + m.Groups[2].Value).Distinct().Count();
        var maxKhz = Num("/sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_max_freq");
        long? Cache(int level)
        {
            for (int i = 0; i < 6; i++)
            {
                var dir = $"/sys/devices/system/cpu/cpu0/cache/index{i}";
                if (Num(dir + "/level") != level) continue;
                var size = Read(dir + "/size");
                if (size == null) continue;
                var kb = long.TryParse(size.TrimEnd('K', 'k'), out var k) ? k : 0;
                if (size.EndsWith('M')) kb = long.Parse(size.TrimEnd('M'), CultureInfo.InvariantCulture) * 1024;
                // L3 общий, L2 — на ядро
                var shared = Read(dir + "/shared_cpu_list");
                return level == 2 && pairs > 0 && shared != null && !shared.Contains('-') ? kb * pairs : kb;
            }
            return null;
        }
        return new CpuInfo(model.Length > 0 ? model : "CPU", pairs > 0 ? pairs : threads, threads, maxKhz / 1000, Cache(2), Cache(3));
    }

    public static double? MemoryTotalGb()
    {
        if (IsMac) return long.TryParse(Run("sysctl", "-n hw.memsize"), out var b) ? b / 1073741824.0 : null;
        var m = Regex.Match(Read("/proc/meminfo") ?? "", @"MemTotal:\s*(\d+)\s*kB");
        return m.Success ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 1048576.0 : null;
    }

    public static List<GpuInfo> Gpus()
    {
        var list = new List<GpuInfo>();
        if (IsMac)
        {
            var json = Run("system_profiler", "SPDisplaysDataType -json", 15000);
            try
            {
                var root = json != null ? JsonNode.Parse(json) : null;
                foreach (var g in root?["SPDisplaysDataType"]?.AsArray() ?? [])
                {
                    var name = g?["sppci_model"]?.GetValue<string>() ?? g?["_name"]?.GetValue<string>() ?? "GPU";
                    var vram = g?["spdisplays_vram"]?.GetValue<string>() ?? g?["spdisplays_vram_shared"]?.GetValue<string>();
                    long mb = 0;
                    if (vram != null && Regex.Match(vram, @"(\d+)\s*(GB|MB)") is { Success: true } vm)
                        mb = long.Parse(vm.Groups[1].Value) * (vm.Groups[2].Value == "GB" ? 1024 : 1);
                    var vendor = name.Contains("AMD") || name.Contains("Radeon") ? "AMD" : name.Contains("Intel") ? "Intel" : name.Contains("NVIDIA") ? "NVIDIA" : "Apple";
                    // Как в тесте Metal: «Apple M3 Pro (18-core GPU)»
                    if (vendor == "Apple" && Mac.MacInfo.GpuCores() is > 0 and var gc && !name.Contains("core", StringComparison.OrdinalIgnoreCase))
                        name = $"{name} ({gc}-core GPU)";
                    list.Add(new GpuInfo(name, vendor, mb, null, vendor is "AMD" or "NVIDIA", null));
                }
            }
            catch { /* ignore */ }
            return list;
        }
        if (!Directory.Exists("/sys/bus/pci/devices")) return list;
        var lspci = Run("lspci", "-mm");
        foreach (var dev in Directory.GetDirectories("/sys/bus/pci/devices"))
        {
            var cls = Read(Path.Combine(dev, "class"));
            if (cls == null || !cls.StartsWith("0x03")) continue;
            var addr = Path.GetFileName(dev);
            var vendorId = Read(Path.Combine(dev, "vendor"));
            var vendor = vendorId switch { "0x10de" => "NVIDIA", "0x1002" => "AMD", "0x8086" => "Intel", _ => null };
            string name = $"{vendor ?? "GPU"} {Read(Path.Combine(dev, "device"))}";
            // lspci -mm: 03:00.0 "VGA compatible controller" "Advanced Micro Devices, Inc. [AMD/ATI]" "Navi 31 [Radeon RX 7900 XTX]" ...
            var line = lspci?.Split('\n').FirstOrDefault(l => addr.EndsWith(l.Split(' ')[0]));
            if (line != null)
            {
                var parts = Regex.Matches(line, "\"([^\"]*)\"").Select(m => m.Groups[1].Value).ToList();
                if (parts.Count >= 3)
                {
                    var model = parts[2];
                    var bracket = Regex.Match(model, @"\[([^\]]+)\]");
                    name = $"{vendor ?? parts[1]} {(bracket.Success ? bracket.Groups[1].Value : model)}".Trim();
                }
            }
            var driver = Directory.Exists(Path.Combine(dev, "driver")) ? Path.GetFileName(new DirectoryInfo(Path.Combine(dev, "driver")).ResolveLinkTarget(true)?.FullName ?? "") : null;
            var vram = (long)((Num(Path.Combine(dev, "mem_info_vram_total")) ?? 0) / 1048576);
            // Встроенная графика AMD (APU) тоже отдаёт VRAM: считаем дискретной от 2 ГБ и при наличии собственного слота PCIe x8+
            var link = PciLink(dev);
            var discrete = vendor == "NVIDIA" || (vendor == "AMD" && vram >= 2048 && link?.MaxWidth >= 8) || (vendor == "Intel" && name.Contains("Arc"));
            list.Add(new GpuInfo(name, vendor, vram, driver, discrete, link));
        }
        return list.OrderByDescending(g => g.Discrete).ToList();
    }

    // ---------- Накопители (Linux) ----------

    public static List<DiskHealth> Disks()
    {
        var disks = new List<DiskHealth>();
        if (IsMac)
        {
            var ssds = Mac.MacInfo.Ssds();
            var smart = Mac.NvmeSmart.ReadCached();
            if (ssds.Count == 0)
                foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.Name == "/"))
                    ssds.Add(new Mac.MacInfo.Ssd("Apple SSD", null, null, d.TotalSize, null, null));
            for (int i = 0; i < ssds.Count; i++)
            {
                var s = ssds[i];
                var disk = new DiskHealth
                {
                    DeviceId = i.ToString(CultureInfo.InvariantCulture),
                    Name = s.Name,
                    Serial = s.Serial ?? "",
                    Firmware = s.Firmware ?? "",
                    Bus = "NVMe",
                    MediaType = 4,
                    Size = s.Bytes,
                    WindowsHealth = s.Smart switch { "Verified" => Health.Good, null => Health.None, _ => Health.Bad },
                };
                // Встроенный SSD — первый; на нём системный раздел и журнал SMART
                if (i == 0)
                {
                    disk.Volumes.Add("/");
                    if (smart != null)
                    {
                        disk.PercentageUsed = smart.PercentageUsed;
                        disk.AvailableSpare = smart.AvailableSpare;
                        disk.SpareThreshold = smart.SpareThreshold;
                        disk.DataReadGb = smart.ReadGb;
                        disk.DataWrittenGb = smart.WrittenGb;
                        disk.PowerOnHours = smart.PowerOnHours;
                        disk.LiveTemperature = smart.TemperatureC;
                        disk.ReadErrorsUncorrected = smart.MediaErrors;
                        disk.StartStopCycles = smart.PowerCycles;
                    }
                }
                disks.Add(disk);
            }
            return disks;
        }
        if (!Directory.Exists("/sys/block")) return disks;
        var mounts = (Read("/proc/mounts") ?? "").Split('\n').Select(l => l.Split(' ')).Where(p => p.Length > 2 && p[0].StartsWith("/dev/")).ToList();
        foreach (var dir in Directory.GetDirectories("/sys/block").OrderBy(x => x))
        {
            var name = Path.GetFileName(dir);
            if (Regex.IsMatch(name, @"^(loop|ram|zram|dm-|sr|md|fd|nbd)")) continue;
            var size = (Num(Path.Combine(dir, "size")) ?? 0) * 512;
            if (size < 1e9) continue;
            var real = new DirectoryInfo(dir).ResolveLinkTarget(true)?.FullName ?? dir;
            var nvme = name.StartsWith("nvme");
            var usb = real.Contains("/usb");
            var mmc = name.StartsWith("mmcblk");
            var model = (Read(Path.Combine(dir, "device", "model")) ?? (mmc ? Read(Path.Combine(dir, "device", "name")) : null) ?? name).Trim();
            var rotational = Read(Path.Combine(dir, "queue", "rotational")) == "1";
            var disk = new DiskHealth
            {
                DeviceId = name,
                Name = model,
                Serial = Read(Path.Combine(dir, "device", "serial")) ?? "",
                Firmware = Read(Path.Combine(dir, "device", "firmware_rev")) ?? Read(Path.Combine(dir, "device", "rev")) ?? "",
                Bus = nvme ? "NVMe" : usb ? "USB" : mmc ? "MMC" : "SATA",
                MediaType = rotational ? 3 : 4,
                Size = size,
            };
            foreach (var m in mounts.Where(p => p[0] == "/dev/" + name || Regex.IsMatch(p[0], "^/dev/" + Regex.Escape(name) + @"p?\d+$")))
                if (!disk.Volumes.Contains(m[1]) && !m[1].StartsWith("/var/lib/") && !m[1].StartsWith("/run/")) disk.Volumes.Add(m[1].Replace("\\040", " "));
            if (nvme) disk.Link = PciLink(Path.Combine(dir, "device", "device"));
            else if (!usb && Regex.Match(real, @"/ata(\d+)/") is { Success: true } ata)
            {
                int Sata(string? s) => s == null ? 0 : s.StartsWith("6.0") ? 3 : s.StartsWith("3.0") ? 2 : s.StartsWith("1.5") ? 1 : 0;
                var link = $"/sys/class/ata_link/link{ata.Groups[1].Value}";
                var cur = Sata(Read(link + "/sata_spd"));
                var max = Sata(Read(link + "/hw_sata_spd_limit"));
                if (cur > 0 || max > 0) disk.Link = new BusLink("sata", cur, 1, Math.Max(max, cur), 1);
            }
            disk.LiveTemperature = Hwmon.DiskTemperature(dir);
            disks.Add(disk);
        }
        return disks;
    }

    // ---------- Батарея ----------

    public static BatteryState Battery()
    {
        if (IsMac) return MacBattery();
        var dir = Directory.Exists("/sys/class/power_supply") ? Directory.GetDirectories("/sys/class/power_supply").FirstOrDefault(d => Read(d + "/type") == "Battery") : null;
        var ac = AcOnline();
        if (dir == null) return new BatteryState(false, null, null, null, null, null, null, null, null, null, null, ac, null);
        double? E(string energy, string charge)
        {
            if (Num($"{dir}/{energy}") is double uwh) return uwh / 1000;
            // Steam Deck и другие: заряд в мкА·ч → энергия по номинальному напряжению
            var v = Num($"{dir}/voltage_min_design") ?? Num($"{dir}/voltage_now");
            return Num($"{dir}/{charge}") is double uah && v is double uv ? uah / 1e6 * uv / 1e6 * 1000 : null;
        }
        double? power = Num($"{dir}/power_now") is double p ? p / 1e6
            : Num($"{dir}/current_now") is double i && Num($"{dir}/voltage_now") is double vn ? i / 1e6 * vn / 1e6 : null;
        var status = Read($"{dir}/status");
        var cycles = (int?)Num($"{dir}/cycle_count");
        return new BatteryState(true, Read($"{dir}/model_name"), Read($"{dir}/manufacturer"),
            E("energy_full_design", "charge_full_design"), E("energy_full", "charge_full"), E("energy_now", "charge_now"),
            Num($"{dir}/capacity"), status == "Discharging" ? power : null, status == "Charging" ? power : null,
            Num($"{dir}/voltage_now") / 1e6, cycles > 0 ? cycles : null, ac ?? (status is "Charging" or "Full" or "Not charging"), null);
    }

    public static bool? AcOnline()
    {
        if (IsMac)
        {
            var o = Run("pmset", "-g batt");
            return o == null ? null : o.Contains("AC Power");
        }
        if (!Directory.Exists("/sys/class/power_supply")) return null;
        var mains = Directory.GetDirectories("/sys/class/power_supply").Where(d => Read(d + "/type") is "Mains" or "USB").ToList();
        if (mains.Count == 0) return null;
        return mains.Any(d => Read(d + "/online") == "1");
    }

    private static BatteryState MacBattery()
    {
        var o = Run("ioreg", "-rn AppleSmartBattery");
        var ac = AcOnline();
        if (o == null || !o.Contains("DesignCapacity")) return new BatteryState(false, null, null, null, null, null, null, null, null, null, null, ac, null);
        // ioreg печатает отрицательный ток как беззнаковое 64-битное число (18446744073709550…)
        long? V(string key) => Regex.Match(o, "\"" + key + "\" = (-?\\d+)") is { Success: true } m
            ? (ulong.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var u) ? unchecked((long)u)
               : long.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l) ? l : null)
            : null;
        var volt = (V("Voltage") ?? 11000) / 1000.0;
        double? MWh(long? mah) => mah is long x ? x * volt : null;
        var amps = V("InstantAmperage") ?? V("Amperage");
        double? w = amps is long a ? Math.Abs(a) / 1000.0 * volt : null;
        var maxCap = V("AppleRawMaxCapacity") ?? V("MaxCapacity");
        var cur = V("AppleRawCurrentCapacity") ?? V("CurrentCapacity");
        double? pct = maxCap > 0 && cur != null ? Math.Min(100, cur.Value * 100.0 / maxCap.Value) : null;
        return new BatteryState(true, "Apple battery", "Apple", MWh(V("DesignCapacity")), MWh(maxCap), MWh(cur), pct,
            ac == false ? w : null, ac == true ? w : null, volt, (int?)V("CycleCount"), ac, (int?)V("TimeRemaining") is int tr and > 0 and < 6000 ? tr : (int?)null);
    }

    /// <summary>Не давать системе уснуть: systemd-inhibit (Linux) или caffeinate (macOS).</summary>
    private static Process? _inhibit;

    public static void KeepAwake(bool on)
    {
        try
        {
            if (!on) { _inhibit?.Kill(true); _inhibit = null; return; }
            if (_inhibit != null) return;
            var psi = IsMac
                ? new ProcessStartInfo("caffeinate", "-dims")
                : new ProcessStartInfo("systemd-inhibit", "--what=idle:sleep --who=ProLootTester --why=\"Battery test\" sleep infinity");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            _inhibit = Process.Start(psi);
        }
        catch { _inhibit = null; }
    }

    // ---------- Блок system для отчёта и рейтинга ----------

    public static JsonObject Snapshot(List<DiskHealth>? disks)
    {
        var os = Os();
        var dev = Device();
        var cpu = Cpu();
        var gpus = new JsonArray();
        foreach (var g in Gpus())
            gpus.Add(new JsonObject
            {
                ["name"] = g.Name,
                ["vendor"] = g.Vendor,
                ["vram_mb"] = g.VramMb > 0 ? g.VramMb : null,
                ["driver"] = g.Driver,
                ["discrete"] = g.Discrete,
                ["pcie"] = g.Link?.ToJson(),
            });
        var storage = new JsonArray();
        var i = 0;
        foreach (var d in disks ?? [])
            storage.Add(new JsonObject
            {
                ["ref"] = $"disk{i++}",
                ["model"] = d.Name,
                ["type"] = d.IsSsd ? "SSD" : d.MediaType == 3 ? "HDD" : null,
                ["bus"] = d.Bus.Length > 0 ? d.Bus : null,
                ["capacity_gb"] = (long)Math.Round(d.Size / 1e9),
                ["link"] = d.Link?.ToJson(),
                ["system_drive"] = d.Volumes.Contains("/"),
                ["health"] = new JsonObject
                {
                    ["verdict"] = d.Evaluate().Verdict switch { Health.Bad => "bad", Health.Warn => "warn", _ => "good" },
                    ["windows_status"] = null,
                    ["life_left_pct"] = d.Life is double life ? Math.Round(life) : null,
                    ["written_tb"] = d.DataWrittenGb is double w ? Math.Round(w / 1000, 2) : null,
                    ["power_on_hours"] = d.PowerOnHours is double h ? (long)h : null,
                },
            });
        var bat = Battery();
        var mem = MemoryTotalGb();
        return new JsonObject
        {
            ["os"] = new JsonObject { ["name"] = os.Name, ["version"] = os.Version, ["build"] = os.Build, ["arch"] = os.Arch },
            ["device"] = new JsonObject { ["form_factor"] = dev.FormFactor, ["manufacturer"] = dev.Vendor, ["model"] = dev.Model, ["motherboard"] = dev.Board },
            ["cpu"] = new JsonObject
            {
                ["name"] = cpu.Name,
                ["vendor"] = cpu.Name.Contains("AMD") ? "AMD" : cpu.Name.Contains("Intel") ? "Intel" : cpu.Name.Contains("Apple") ? "Apple" : null,
                ["cores"] = cpu.Cores,
                ["threads"] = cpu.Threads,
                ["base_clock_mhz"] = cpu.MaxMhz is double mhz ? (long)Math.Round(mhz) : null,
                ["l2_kb"] = cpu.L2Kb,
                ["l3_kb"] = cpu.L3Kb,
            },
            ["memory"] = IsMac
                ? new JsonObject
                {
                    ["total_gb"] = mem is double mm ? (long)Math.Round(mm) : null,
                    ["type"] = Mac.MacInfo.MemoryType,
                    ["speed_mts"] = Mac.MacInfo.MemorySpeed,
                    ["modules"] = new JsonArray(),
                    ["unified"] = Mac.MacInfo.AppleSilicon,
                }
                : new JsonObject { ["total_gb"] = mem is double m ? (long)Math.Round(m) : null, ["type"] = null, ["speed_mts"] = null, ["modules"] = new JsonArray() },
            ["gpus"] = gpus,
            ["storage"] = storage,
            ["displays"] = IsMac
                ? new JsonArray(Mac.MacInfo.Displays().Select(d => (JsonNode)new JsonObject
                {
                    ["name"] = d.Name,
                    ["resolution"] = d.Resolution,
                    ["internal"] = d.Internal,
                }).ToArray())
                : new JsonArray(),
            ["battery"] = bat.Present ? new JsonObject
            {
                ["design_mwh"] = bat.DesignMWh is double dmw ? (long)dmw : null,
                ["full_mwh"] = bat.FullMWh is double fmw ? (long)fmw : null,
                ["cycles"] = bat.Cycles,
            } : null,
        };
    }

    // ---------- Карточки раздела «Система» ----------

    public static List<InfoSection> Sections()
    {
        var list = new List<InfoSection>();
        var os = Os();
        var dev = Device();
        var computer = new InfoSection("SecComputer", Glyphs.Computer);
        computer.AddText("Manufacturer", dev.Vendor);
        computer.AddText("Model", dev.Model);
        computer.AddText("Motherboard", dev.Board);
        if (IsMac)
        {
            computer.AddText("ModelNumber", Mac.MacInfo.ModelNumber);
            computer.AddText("Firmware", Mac.MacInfo.Firmware);
        }
        list.Add(computer);

        var osSec = new InfoSection("SecOs", Glyphs.Os);
        osSec.AddText("Name", os.Name);
        osSec.AddText("Version", os.Version);
        osSec.AddText(IsMac ? "Build" : "Kernel", os.Build);
        osSec.AddText("Architecture", os.Arch);
        if (IsLinux && OsRelease().GetValueOrDefault("VARIANT") is { Length: > 0 } variant) osSec.AddText("Edition", variant);
        list.Add(osSec);

        var cpu = Cpu();
        var cpuSec = new InfoSection("SecCpu", Glyphs.Cpu);
        cpuSec.AddText("Name", cpu.Name);
        if (IsMac && Mac.MacInfo.AppleSilicon && Mac.MacInfo.PerformanceCores is > 0 and var pc)
        {
            var ec = Mac.MacInfo.EfficiencyCores;
            cpuSec.Add("Cores", () => string.Format(Loc.T("CoresPeFmt"), cpu.Cores, pc, ec));
        }
        else cpuSec.Add("Cores", () => $"{cpu.Cores} / {cpu.Threads}");
        if (cpu.MaxMhz is double mhz) cpuSec.Add("MaxClock", () => $"{mhz:0} {Loc.T("UnitMHz")}");
        if (cpu.L2Kb is long l2 && cpu.L3Kb is long l3) cpuSec.Add("Cache", () => $"{Fmt.MemSize(l2 * 1024.0)} / {Fmt.MemSize(l3 * 1024.0)}");
        list.Add(cpuSec);

        var ram = new InfoSection("SecRam", Glyphs.Ram);
        if (MemoryTotalGb() is double gb) ram.Add("Installed", () => $"{gb:0.#} {Loc.T("UnitGB")}");
        if (IsMac)
        {
            var type = Mac.MacInfo.MemoryType;
            var speed = Mac.MacInfo.MemorySpeed;
            if (type != null) ram.Add("MemType", () => speed is int sp ? $"{type}-{sp}" : type);
            ram.AddText("Manufacturer", Mac.MacInfo.MemoryVendor);
            if (Mac.MacInfo.AppleSilicon) ram.Add("MemArch", () => Loc.T("UnifiedMemory"));
        }
        list.Add(ram);

        var gpuSec = new InfoSection("SecGpu", Glyphs.Gpu);
        var gpus = Gpus();
        foreach (var g in gpus)
        {
            if (gpus.Count > 1) gpuSec.Header(() => g.Name);
            gpuSec.AddText("Name", g.Name);
            if (g.VramMb > 0) gpuSec.Add("VideoMemory", () => $"{g.VramMb:N0} {Loc.T("UnitMB")}");
            gpuSec.AddText("Driver", g.Driver);
            if (IsMac && g.Vendor == "Apple") gpuSec.AddText("MetalSupport", Mac.MacInfo.MetalFamily);
            if (g.Link is { } link) gpuSec.Add("PcieBus", () => LinkInfo.GpuText(link));
        }
        list.Add(gpuSec);

        var bat = Battery();
        var batSec = new InfoSection("SecBattery", Glyphs.Battery);
        if (!bat.Present) batSec.Header(() => Loc.T("NoBattery"));
        else
        {
            batSec.AddText("Name", bat.Name);
            batSec.AddText("Manufacturer", bat.Manufacturer);
            if (bat.ChargePct is double ch) batSec.Add("Charge", () => $"{ch:0} %");
            if (bat.DesignMWh is double d) batSec.Add("DesignCapacity", () => $"{d:N0} {Loc.T("UnitMWh")}");
            if (bat.FullMWh is double f) batSec.Add("FullCapacity", () => $"{f:N0} {Loc.T("UnitMWh")}");
            if (bat.HealthPct is double hp)
                batSec.Add("Wear", () => $"{100 - hp:0} %", hp >= 80 ? Health.Good : hp >= 60 ? Health.Warn : Health.Bad);
            if (bat.Cycles is int cy) batSec.Add("Cycles", () => cy.ToString(CultureInfo.CurrentCulture));
            if (IsMac && Mac.MacInfo.BatteryHealth() is { Condition: { } cond } bh)
                batSec.Add("MacBatteryCondition", () => cond switch
                {
                    "Good" or "Normal" => Loc.T("BatteryCondGood"),
                    "Fair" => Loc.T("BatteryCondFair"),
                    _ => Loc.T("BatteryCondService"),
                } + (bh.MaxCapacityPct is double mc ? $" · {mc:0} %" : ""),
                cond is "Good" or "Normal" ? Health.Good : cond == "Fair" ? Health.Warn : Health.Bad);
        }
        list.Add(batSec);
        return list;
    }
}
