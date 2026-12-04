using System.Globalization;
using System.Management;
using Microsoft.Win32;
using ProLootTester.Localization;
using ProLootTester.UI;

namespace ProLootTester.Services;

public enum Health { None, Good, Warn, Bad }

/// <summary>Строка карточки. Значение — функция, чтобы единицы измерения переводились при смене языка.</summary>
public sealed record InfoRow(string? LabelKey, Func<string> Value, Health Health = Health.None, bool IsHeader = false);

public sealed class InfoSection(string titleKey, string glyph)
{
    public string TitleKey { get; } = titleKey;
    public string Glyph { get; } = glyph;
    public List<InfoRow> Rows { get; } = [];

    public InfoSection Add(string labelKey, Func<string> value, Health health = Health.None)
    {
        Rows.Add(new InfoRow(labelKey, value, health));
        return this;
    }

    /// <summary>Добавить строку, только если значение не пустое.</summary>
    public InfoSection AddText(string labelKey, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) Rows.Add(new InfoRow(labelKey, () => value.Trim()));
        return this;
    }

    public InfoSection Header(Func<string> text)
    {
        Rows.Add(new InfoRow(null, text, IsHeader: true));
        return this;
    }
}

public static class Fmt
{
    public static string GiB(double bytes) => $"{bytes / 1024 / 1024 / 1024:0.#} {Loc.T("UnitGB")}";

    /// <summary>Объём диска в десятичных единицах, как пишут производители.</summary>
    public static string DiskSize(double bytes) =>
        bytes >= 1e12 ? $"{bytes / 1e12:0.##} {Loc.T("UnitTB")}" : $"{bytes / 1e9:0} {Loc.T("UnitGB")}";

    public static string MemSize(double bytes) =>
        bytes >= 1024d * 1024 * 1024 ? GiB(bytes) : $"{bytes / 1024 / 1024:0} {Loc.T("UnitMB")}";

    public static string HealthText(Health h) => h switch
    {
        Health.Good => Loc.T("HealthGood"),
        Health.Warn => Loc.T("HealthWarn"),
        Health.Bad => Loc.T("HealthBad"),
        _ => Loc.T("Unknown"),
    };
}

/// <summary>Сбор сведений о системе через WMI и реестр Windows.</summary>
public static class SystemInfoService
{
    public static List<InfoSection> Collect()
    {
        var list = new List<InfoSection>();

        if (!OperatingSystem.IsWindows() && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
            return Platform.Posix.Sections();
        if (!OperatingSystem.IsWindows())
        {
            list.Add(new InfoSection("SecOs", Glyphs.Os)
                .AddText("Name", System.Runtime.InteropServices.RuntimeInformation.OSDescription)
                .AddText("Architecture", System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString())
                .Add("Cores", () => Environment.ProcessorCount.ToString())
                .Add("Name", () => Loc.T("NotWindows")));
            return list;
        }

        list.Add(Computer());
        list.Add(Os());
        list.Add(Cpu());
        list.Add(Ram());
        list.Add(Gpu());
        list.Add(Disks());
        list.Add(Battery());
        return list;
    }

    // ---------- WMI helpers ----------

    private static List<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch
        {
            return [];
        }
    }

    private static ManagementBaseObject? First(string wql, string scope = @"root\cimv2") =>
        Query(wql, scope).FirstOrDefault();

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
        ["To Be Filled By O.E.M.", "To be filled by O.E.M.", "Default string", "System Product Name",
         "System manufacturer", "System Serial Number", "Not Applicable", "None", "O.E.M."];

    /// <summary>Убирает заглушки производителей («Default string» и т. п.), в том числе внутри строки.</summary>
    private static string Clean(string s)
    {
        if (string.IsNullOrWhiteSpace(s) || s == "0") return "";
        foreach (var j in Junk)
            s = s.Replace(j, "", StringComparison.OrdinalIgnoreCase);
        return s.Trim(' ', '-', '_', ',', '.');
    }

    // ---------- Sections ----------

    private static InfoSection Computer()
    {
        var cs = First("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
        var product = First("SELECT Version FROM Win32_ComputerSystemProduct");
        var bios = First("SELECT SerialNumber, SMBIOSBIOSVersion FROM Win32_BIOS");
        var board = First("SELECT Manufacturer, Product FROM Win32_BaseBoard");

        var model = Clean(Str(cs, "Model"));
        var friendly = Clean(Str(product, "Version")); // у Lenovo здесь «ThinkPad T14 Gen 2»
        if (friendly.Contains(' ') && !model.Contains(friendly, StringComparison.OrdinalIgnoreCase))
            model = string.IsNullOrEmpty(model) ? friendly : $"{friendly} ({model})";

        return new InfoSection("SecComputer", Glyphs.Computer)
            .AddText("Manufacturer", Clean(Str(cs, "Manufacturer")))
            .AddText("Model", model)
            .AddText("Motherboard", Clean($"{Clean(Str(board, "Manufacturer"))} {Clean(Str(board, "Product"))}"))
            .AddText("SerialNumber", Clean(Str(bios, "SerialNumber")))
            .AddText("BiosVersion", Str(bios, "SMBIOSBIOSVersion"));
    }

    private static InfoSection Os()
    {
        var os = First("SELECT Caption, Version, BuildNumber, OSArchitecture, InstallDate FROM Win32_OperatingSystem");
        string displayVersion = "";
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            displayVersion = key?.GetValue("DisplayVersion") as string ?? "";
            var ubr = key?.GetValue("UBR");
            if (ubr != null) displayVersion += $"  ({Str(os, "BuildNumber")}.{ubr})";
        }
        catch { /* ignore */ }

        string installDate = "";
        try
        {
            var raw = Str(os, "InstallDate");
            if (raw.Length > 0) installDate = ManagementDateTimeConverter.ToDateTime(raw).ToString("d", CultureInfo.CurrentCulture);
        }
        catch { /* ignore */ }

        return new InfoSection("SecOs", Glyphs.Os)
            .AddText("Edition", Str(os, "Caption").Replace("Microsoft ", "").Replace("Майкрософт ", "").Replace("Майкрософт ", ""))
            .AddText("Build", displayVersion.Length > 0 ? displayVersion : Str(os, "Version"))
            .AddText("Architecture", Str(os, "OSArchitecture"))
            .AddText("InstallDate", installDate);
    }

    private static InfoSection Cpu()
    {
        var section = new InfoSection("SecCpu", Glyphs.Cpu);
        var cpus = Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation FROM Win32_Processor");
        foreach (var cpu in cpus)
        {
            if (cpus.Count > 1) section.Header(() => Str(cpu, "SocketDesignation"));
            var cores = Num(cpu, "NumberOfCores");
            var threads = Num(cpu, "NumberOfLogicalProcessors");
            var mhz = Num(cpu, "MaxClockSpeed");
            var l2 = Num(cpu, "L2CacheSize");
            var l3 = Num(cpu, "L3CacheSize");

            section.AddText("Name", Str(cpu, "Name"));
            section.Add("Cores", () => $"{cores} / {threads}");
            if (mhz > 0) section.Add("MaxClock", () => $"{mhz:0} {Loc.T("UnitMHz")}");
            if (l2 > 0 || l3 > 0)
                section.Add("Cache", () => $"{Fmt.MemSize(l2 * 1024)} / {Fmt.MemSize(l3 * 1024)}");
            if (cpus.Count == 1) section.AddText("Socket", Str(cpu, "SocketDesignation"));
        }
        if (cpus.Count == 0) section.Add("Cores", () => Environment.ProcessorCount.ToString());
        return section;
    }

    private static string MemoryType(double smbiosType) => (int)smbiosType switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "",
    };

    private static InfoSection Ram()
    {
        var section = new InfoSection("SecRam", Glyphs.Ram);
        var cs = First("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
        var modules = Query("SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, DeviceLocator, BankLabel, SMBIOSMemoryType FROM Win32_PhysicalMemory");

        var installed = modules.Sum(m => Num(m, "Capacity"));
        var visible = Num(cs, "TotalPhysicalMemory");
        if (installed > 0) section.Add("Installed", () => Fmt.GiB(installed));
        if (visible > 0) section.Add("Available", () => Fmt.GiB(visible));

        foreach (var m in modules)
        {
            // DeviceLocator у многих плат одинаковый («DIMM 1»), канал различается в BankLabel
            var bank = Clean(Str(m, "BankLabel"));
            var locator = Clean(Str(m, "DeviceLocator"));
            var slot = string.Join(" · ", new[] { bank, locator }.Where(x => x.Length > 0).Distinct());
            var cap = Num(m, "Capacity");
            var type = MemoryType(Num(m, "SMBIOSMemoryType"));
            var speed = Num(m, "ConfiguredClockSpeed");
            if (speed <= 0) speed = Num(m, "Speed");

            section.Header(() => $"{Loc.T("Slot")}: {(slot.Length > 0 ? slot : "—")}");
            section.Add("Capacity", () => Fmt.GiB(cap));
            section.AddText("Type", type);
            if (speed > 0) section.Add("Speed", () => $"{speed:0} {Loc.T("UnitMHz")}");
            section.AddText("Manufacturer", Clean(Str(m, "Manufacturer")));
            section.AddText("PartNumber", Clean(Str(m, "PartNumber")));
        }
        return section;
    }

    private static InfoSection Gpu()
    {
        var section = new InfoSection("SecGpu", Glyphs.Gpu);
        var all = Query("SELECT Name, AdapterRAM, DriverVersion, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate, PNPDeviceID FROM Win32_VideoController");
        // Виртуальные адаптеры (Virtual Desktop, Parsec, удалённый рабочий стол) не являются железом:
        // у настоящих видеокарт PNPDeviceID начинается с PCI\.
        var gpus = all.Where(g => Str(g, "PNPDeviceID").StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)).ToList();
        if (gpus.Count == 0) gpus = all;
        foreach (var g in gpus)
        {
            var name = Str(g, "Name");
            var vram = (double)(GpuMemoryFromRegistry(name) ?? (ulong)Num(g, "AdapterRAM"));
            var w = Num(g, "CurrentHorizontalResolution");
            var h = Num(g, "CurrentVerticalResolution");
            var hz = Num(g, "CurrentRefreshRate");

            if (gpus.Count > 1) section.Header(() => name);
            section.AddText("Name", name);
            if (vram > 0) section.Add("VideoMemory", () => Fmt.MemSize(vram));
            section.AddText("Driver", Str(g, "DriverVersion"));
            if (LinkInfo.ForPnpId(Str(g, "PNPDeviceID")) is { } link) section.Add("PcieBus", () => LinkInfo.GpuText(link));
            if (w > 0 && h > 0) section.Add("Resolution", () => $"{w:0} × {h:0}");
            if (hz > 1) section.Add("RefreshRate", () => $"{hz:0} {Loc.T("UnitHz")}");
        }
        return section;
    }

    /// <summary>
    /// Win32_VideoController.AdapterRAM — 32-битное поле и врёт для карт больше 4 ГБ,
    /// поэтому берём точное значение из реестра драйвера.
    /// </summary>
    private static ulong? GpuMemoryFromRegistry(string adapterName)
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return null;

            foreach (var sub in cls.GetSubKeyNames())
            {
                if (!sub.All(char.IsDigit)) continue;
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k == null) continue;
                    if (!string.Equals(k.GetValue("DriverDesc") as string, adapterName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var v = k.GetValue("HardwareInformation.qwMemorySize") ?? k.GetValue("HardwareInformation.MemorySize");
                    switch (v)
                    {
                        case long l when l > 0: return (ulong)l;
                        case int i when i != 0: return (uint)i;
                        case byte[] b when b.Length >= 8: return BitConverter.ToUInt64(b, 0);
                        case byte[] b when b.Length >= 4: return BitConverter.ToUInt32(b, 0);
                    }
                }
                catch { /* нет доступа к подключу — пропускаем */ }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private static string BusName(int bus) => bus switch
    {
        1 => "SCSI",
        3 => "ATA",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        15 => "File-backed",
        16 => "Storage Spaces",
        17 => "NVMe",
        _ => "",
    };

    private static InfoSection Disks()
    {
        var section = new InfoSection("SecDisks", Glyphs.Storage);
        var disks = Query("SELECT FriendlyName, MediaType, BusType, Size, HealthStatus, FirmwareVersion FROM MSFT_PhysicalDisk",
            @"root\Microsoft\Windows\Storage");

        if (disks.Count == 0)
        {
            // запасной вариант для старых систем
            foreach (var d in Query("SELECT Model, Size, InterfaceType FROM Win32_DiskDrive"))
            {
                var size = Num(d, "Size");
                section.Header(() => Str(d, "Model"));
                if (size > 0) section.Add("Capacity", () => Fmt.DiskSize(size));
                section.AddText("Interface", Str(d, "InterfaceType"));
            }
            return section;
        }

        foreach (var d in disks)
        {
            var name = Str(d, "FriendlyName");
            var media = (int)Num(d, "MediaType");
            var bus = BusName((int)Num(d, "BusType"));
            var size = Num(d, "Size");
            var health = Str(d, "HealthStatus") switch
            {
                "0" => Health.Good,
                "1" => Health.Warn,
                "2" => Health.Bad,
                _ => Health.None,
            };

            section.Header(() => name);
            section.Add("Type", () => media switch
            {
                4 => Loc.T("DiskSsd"),
                3 => Loc.T("DiskHdd"),
                5 => "SCM",
                _ => bus == "NVMe" ? Loc.T("DiskSsd") : Loc.T("Unknown"),
            });
            section.AddText("Interface", bus);
            if (size > 0) section.Add("Capacity", () => Fmt.DiskSize(size));
            section.AddText("Firmware", Str(d, "FirmwareVersion"));
            if (health != Health.None) section.Add("Health", () => Fmt.HealthText(health), health);
        }
        return section;
    }

    private static InfoSection Battery()
    {
        var section = new InfoSection("SecBattery", Glyphs.Battery);
        var batteries = Query("SELECT Name, EstimatedChargeRemaining FROM Win32_Battery");
        if (batteries.Count == 0)
        {
            section.Header(() => Loc.T("NoBattery"));
            return section;
        }

        var stat = Query("SELECT DesignedCapacity, ManufactureName FROM BatteryStaticData", @"root\WMI");
        var full = Query("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\WMI");
        var cycles = Query("SELECT CycleCount FROM BatteryCycleCount", @"root\WMI");

        for (int i = 0; i < batteries.Count; i++)
        {
            var b = batteries[i];
            if (batteries.Count > 1) section.Header(() => Str(b, "Name"));
            else section.AddText("Name", Str(b, "Name"));

            var manufacturer = i < stat.Count ? Str(stat[i], "ManufactureName") : "";
            section.AddText("Manufacturer", manufacturer);

            var charge = Num(b, "EstimatedChargeRemaining");
            if (charge > 0) section.Add("Charge", () => $"{charge:0} %");

            var design = i < stat.Count ? Num(stat[i], "DesignedCapacity") : 0;
            var fullCap = i < full.Count ? Num(full[i], "FullChargedCapacity") : 0;
            if (design > 0) section.Add("DesignCapacity", () => $"{design:N0} {Loc.T("UnitMWh")}");
            if (fullCap > 0) section.Add("FullCapacity", () => $"{fullCap:N0} {Loc.T("UnitMWh")}");
            if (design > 0 && fullCap > 0)
            {
                var wear = Math.Max(0, (1 - fullCap / design) * 100);
                var h = wear >= 40 ? Health.Bad : wear >= 20 ? Health.Warn : Health.Good;
                section.Add("Wear", () => $"{wear:0} %", h);
            }

            var cyc = i < cycles.Count ? Num(cycles[i], "CycleCount") : 0;
            if (cyc > 0) section.Add("Cycles", () => $"{cyc:0}");
        }
        return section;
    }
}
