using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>
/// Датчики Mac без прав администратора:
/// температуры и вентиляторы — SMC (AppleSMC), запасной источник температур — HID-датчики;
/// мощность CPU/GPU/ANE/DRAM, частоты и загрузка кластеров — IOReport (как в powermetrics);
/// загрузка GPU — IOAccelerator; память — host_statistics64; батарея — AppleSmartBattery.
/// Возвращает те же структуры, что и LibreHardwareMonitor в Windows.
/// </summary>
public static unsafe class MacSensors
{
    private static readonly object Lock = new();
    private static readonly Dictionary<string, (float Min, float Max)> Range = [];

    private static SensorReading Make(string id, string name, SensorType type, float? value)
    {
        float? min = null, max = null;
        if (value is float v && float.IsFinite(v))
        {
            var r = Range.TryGetValue(id, out var x) ? (Math.Min(x.Min, v), Math.Max(x.Max, v)) : (v, v);
            Range[id] = r;
            (min, max) = r;
        }
        else value = null;
        return new SensorReading(id, name, type, value, min, max);
    }

    public static List<HardwareReading> Read()
    {
        lock (Lock)
        {
            var list = new List<HardwareReading>();
            Try(() => ReadAll(list));
            return list;
        }
    }

    private static void Try(Action a)
    {
        try { a(); }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    private static void ReadAll(List<HardwareReading> list)
    {
        // Каждый источник и каждый раздел — отдельно: сбой одного не должен скрывать остальные датчики
        Smc? smc = null;
        try { smc = Smc.Instance; } catch { /* нет SMC */ }
        var hid = Hid.Read();
        ReportSample? report = null;
        try { report = Report.Sample(); } catch (Exception ex) { Debug.WriteLine(ex); }

        // ---------- Процессор ----------
        try
        {
            var cpu = new List<SensorReading>();
            var pTemps = smc?.Values("Tp") ?? [];
            var eTemps = smc?.Values("Te") ?? [];
            // Intel Mac: TC* — процессор
            if (pTemps.Count + eTemps.Count == 0 && !MacInfo.AppleSilicon && smc != null) pTemps = smc.Values("TC");
            if (pTemps.Count + eTemps.Count == 0)
            {
                pTemps = hid.Where(h => h.Name.StartsWith("pACC", StringComparison.Ordinal)).Select(h => h.Value).ToList();
                eTemps = hid.Where(h => h.Name.StartsWith("eACC", StringComparison.Ordinal)).Select(h => h.Value).ToList();
            }
            if (pTemps.Count > 0) cpu.Add(Make("cpu/t/p", "P-Cores Average", SensorType.Temperature, pTemps.Average()));
            if (eTemps.Count > 0) cpu.Add(Make("cpu/t/e", "E-Cores Average", SensorType.Temperature, eTemps.Average()));
            if (pTemps.Count + eTemps.Count > 0) cpu.Add(Make("cpu/t/max", "Core Max", SensorType.Temperature, pTemps.Concat(eTemps).Max()));

            if (report != null)
            {
                if (report.CpuW is float cw) cpu.Add(Make("cpu/p/pkg", "CPU Package", SensorType.Power, cw));
                if (report.AneW is float aw) cpu.Add(Make("cpu/p/ane", "Neural Engine (ANE)", SensorType.Power, aw));
                if (report.DramW is float dw) cpu.Add(Make("cpu/p/dram", "DRAM", SensorType.Power, dw));
                if (report.PClusterMhz is float pc) cpu.Add(Make("cpu/c/pcl", "P-Cluster", SensorType.Clock, pc));
                if (report.EClusterMhz is float ec) cpu.Add(Make("cpu/c/ecl", "E-Cluster", SensorType.Clock, ec));
                for (int i = 0; i < report.Cores.Count; i++)
                {
                    var c = report.Cores[i];
                    if (c.Mhz is float mhz) cpu.Add(Make($"cpu/c/{i}", $"Core #{i + 1} ({c.Kind})", SensorType.Clock, mhz));
                }
                for (int i = 0; i < report.Cores.Count; i++)
                    cpu.Add(Make($"cpu/l/{i}", $"Core #{i + 1} ({report.Cores[i].Kind})", SensorType.Load, report.Cores[i].Load));
            }
            if (CpuLoad() is float load) cpu.Insert(0, Make("cpu/l/total", "CPU Total", SensorType.Load, load));
            if (cpu.Count > 0) list.Add(new HardwareReading("mac/cpu", MacInfo.ChipName, HardwareType.Cpu, cpu));
        }
        catch (Exception ex) { Debug.WriteLine(ex); }

        // ---------- Видеокарта ----------
        try
        {
            var gpu = new List<SensorReading>();
            var gTemps = smc?.Values(MacInfo.AppleSilicon ? "Tg" : "TG") ?? [];
            if (gTemps.Count == 0) gTemps = hid.Where(h => h.Name.StartsWith("GPU", StringComparison.Ordinal)).Select(h => h.Value).ToList();
            if (gTemps.Count > 0)
            {
                gpu.Add(Make("gpu/t", "GPU Core", SensorType.Temperature, gTemps.Average()));
                gpu.Add(Make("gpu/t/max", "GPU Hot Spot", SensorType.Temperature, gTemps.Max()));
            }
            if (report?.GpuW is float gw) gpu.Add(Make("gpu/p", "GPU Package", SensorType.Power, gw));
            if (report?.GpuMhz is float gm) gpu.Add(Make("gpu/c", "GPU Core", SensorType.Clock, gm));
            var (util, gpuMem) = GpuStats();
            if (util is float u) gpu.Add(Make("gpu/l", "GPU Core", SensorType.Load, u));
            else if (report?.GpuActive is float ga) gpu.Add(Make("gpu/l", "GPU Core", SensorType.Load, ga));
            if (gpuMem is float gmem) gpu.Add(Make("gpu/m", "GPU Memory Used", SensorType.SmallData, gmem));
            if (gpu.Count > 0)
            {
                var cores = MacInfo.GpuCores();
                list.Add(new HardwareReading("mac/gpu", cores > 0 ? $"{MacInfo.ChipName} GPU · {cores}" : $"{MacInfo.ChipName} GPU", HardwareType.GpuApple, gpu));
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }

        // ---------- Память ----------
        try
        {
            if (Memory() is { } mem)
            {
                var total = mem.Used + mem.Available;
                list.Add(new HardwareReading("mac/mem", MacInfo.MemoryType is { } t ? $"{t} · {total:0} GB" : "Memory", HardwareType.Memory,
                [
                    Make("mem/l", "Memory", SensorType.Load, total > 0 ? mem.Used / total * 100 : null),
                    Make("mem/u", "Memory Used", SensorType.Data, mem.Used),
                    Make("mem/a", "Memory Available", SensorType.Data, mem.Available),
                    Make("mem/s", "Swap Used", SensorType.Data, mem.Swap),
                ]));
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }

        // ---------- Накопитель ----------
        try
        {
            var nand = hid.Where(h => h.Name.Contains("NAND", StringComparison.Ordinal)).Select(h => h.Value).ToList();
            var smart = NvmeSmart.ReadCached();
            var disk = new List<SensorReading>();
            if (smart?.TemperatureC is float st) disk.Add(Make("ssd/t", "Temperature", SensorType.Temperature, st));
            else if (nand.Count > 0) disk.Add(Make("ssd/t", "Temperature", SensorType.Temperature, nand.Max()));
            if (smart != null)
            {
                disk.Add(Make("ssd/used", "Percentage Used", SensorType.Level, smart.PercentageUsed));
                disk.Add(Make("ssd/spare", "Available Spare", SensorType.Level, smart.AvailableSpare));
                disk.Add(Make("ssd/r", "Data Read", SensorType.Data, (float)smart.ReadGb));
                disk.Add(Make("ssd/w", "Data Written", SensorType.Data, (float)smart.WrittenGb));
            }
            if (disk.Count > 0) list.Add(new HardwareReading("mac/ssd", MacInfo.Ssds().FirstOrDefault()?.Name ?? "Apple SSD", HardwareType.Storage, disk));
        }
        catch (Exception ex) { Debug.WriteLine(ex); }

        // ---------- Система: вентиляторы, общая мощность ----------
        try
        {
            var sys = new List<SensorReading>();
            if (smc != null)
            {
                for (int i = 0; i < smc.FanCount; i++)
                    if (smc.Read($"F{i}Ac") is float rpm) sys.Add(Make($"fan/{i}", $"Fan #{i + 1}", SensorType.Fan, rpm));
                if (smc.Read("PSTR") is float total && total > 0) sys.Add(Make("sys/p", "System Total", SensorType.Power, total));
                if (smc.Read("PDTR") is float dc && dc > 0) sys.Add(Make("sys/dc", "DC In", SensorType.Power, dc));
            }
            var soc = hid.Where(h => h.Name.Contains("tdie", StringComparison.Ordinal)).Select(h => h.Value).ToList();
            if (soc.Count > 0) sys.Add(Make("sys/soc", "SoC", SensorType.Temperature, soc.Max()));
            if (sys.Count > 0) list.Add(new HardwareReading("mac/sys", MacInfo.MachineName ?? "Mac", HardwareType.Motherboard, sys));
        }
        catch (Exception ex) { Debug.WriteLine(ex); }

        // ---------- Батарея ----------
        try
        {
            if (Battery() is { } bat) list.Add(bat);
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    // ---------- Загрузка процессора и память (mach) ----------

    private const string LibSystem = "/usr/lib/libSystem.dylib";
    [DllImport(LibSystem)] private static extern uint mach_host_self();
    [DllImport(LibSystem)] private static extern int host_statistics(uint host, int flavor, int* info, uint* count);
    [DllImport(LibSystem)] private static extern int host_statistics64(uint host, int flavor, int* info, uint* count);
    [DllImport(LibSystem)] private static extern int sysctlbyname(string name, void* oldp, nint* oldlen, void* newp, nint newlen);

    private static (ulong Busy, ulong Total)? _lastCpu;

    /// <summary>Счётчики процессора (занято, всего) с момента загрузки.</summary>
    public static (ulong Busy, ulong Total)? CpuTicks()
    {
        var info = stackalloc int[4];
        uint count = 4;
        if (host_statistics(mach_host_self(), 3, info, &count) != 0) return null;
        ulong busy = (ulong)(uint)info[0] + (uint)info[1] + (uint)info[3];
        return (busy, busy + (uint)info[2]);
    }

    /// <summary>Память, которую можно занять без давления: свободная + неактивная + очищаемая + упреждающая.</summary>
    public static long? AvailableBytes()
    {
        var info = stackalloc int[48];
        uint count = 38;
        if (host_statistics64(mach_host_self(), 4, info, &count) != 0) return null;
        long pages = (long)(uint)info[0] + (uint)info[2] + (uint)info[22] + (uint)info[23];
        return pages * Environment.SystemPageSize;
    }

    private static float? CpuLoad()
    {
        var info = stackalloc int[4];
        uint count = 4;
        if (host_statistics(mach_host_self(), 3 /* HOST_CPU_LOAD_INFO */, info, &count) != 0) return null;
        ulong user = (uint)info[0], system = (uint)info[1], idle = (uint)info[2], nice = (uint)info[3];
        var busy = user + system + nice;
        var total = busy + idle;
        float? result = null;
        if (_lastCpu is { } last && total > last.Total)
            result = (float)((busy - last.Busy) * 100.0 / (total - last.Total));
        _lastCpu = (busy, total);
        return result;
    }

    private static double? _memTotal;

    private static (float Used, float Available, float Swap)? Memory()
    {
        var info = stackalloc int[48];
        uint count = 38; // HOST_VM_INFO64_COUNT
        if (host_statistics64(mach_host_self(), 4 /* HOST_VM_INFO64 */, info, &count) != 0) return null;
        double page = Environment.SystemPageSize;
        uint U(int offset) => (uint)info[offset / 4];
        // Как в «Мониторинге системы»: память приложений + связанная + сжатая
        var internalPages = U(140);
        var purgeable = U(88);
        var wired = U(12);
        var compressor = U(128);
        _memTotal ??= MacInfo.Sysctl("hw.memsize") is { } s && double.TryParse(s, out var b) ? b : null;
        if (_memTotal is not double totalBytes) return null;
        var used = (Math.Max(0, (double)internalPages - purgeable) + wired + compressor) * page;
        float swap = 0;
        var xsw = stackalloc ulong[4]; // xsw_usage: total, avail, used, pagesize+encrypted
        nint len = 32;
        if (sysctlbyname("vm.swapusage", xsw, &len, null, 0) == 0) swap = (float)(xsw[2] / 1073741824.0);
        return ((float)(used / 1073741824.0), (float)((totalBytes - used) / 1073741824.0), swap);
    }

    private static (float? Util, float? MemMb) GpuStats()
    {
        float? util = null, mem = null;
        IOKit.ForEach("IOAccelerator", o =>
        {
            var stats = IOKit.Property(o, "PerformanceStatistics");
            if (stats == IntPtr.Zero) return true;
            try
            {
                if (CF.Num(CF.Get(stats, "Device Utilization %")) is double d) util = (float)d;
                if (CF.Num(CF.Get(stats, "In use system memory")) is double m) mem = (float)(m / 1048576);
            }
            finally { CF.CFRelease(stats); }
            return util == null;
        });
        return (util, mem);
    }

    // ---------- Батарея (AppleSmartBattery) ----------

    private static HardwareReading? Battery()
    {
        var svc = IOKit.IOServiceGetMatchingService(0, IOKit.IOServiceMatching("AppleSmartBattery"));
        if (svc == 0) return null;
        try
        {
            if (IOKit.IORegistryEntryCreateCFProperties(svc, out var p, IntPtr.Zero, 0) != 0 || p == IntPtr.Zero) return null;
            try
            {
                long? L(string k) => CF.Long(CF.Get(p, k));
                var mv = L("Voltage") ?? L("AppleRawBatteryVoltage");
                if (mv is not long voltMv || voltMv <= 0) return null;
                var volt = voltMv / 1000.0;
                var design = L("DesignCapacity");
                var full = L("AppleRawMaxCapacity") ?? L("MaxCapacity");
                var cur = L("AppleRawCurrentCapacity") ?? L("CurrentCapacity");
                var amps = L("InstantAmperage") ?? L("Amperage");
                var temp = L("Temperature");
                var sensors = new List<SensorReading>();
                if (full > 0 && cur != null) sensors.Add(Make("bat/lvl", "Charge Level", SensorType.Level, (float)Math.Min(100, cur.Value * 100.0 / full.Value)));
                if (design > 0 && full > 0) sensors.Add(Make("bat/deg", "Degradation Level", SensorType.Level, (float)Math.Max(0, 100 - full.Value * 100.0 / design.Value)));
                if (design > 0) sensors.Add(Make("bat/des", "Designed Capacity", SensorType.Energy, (float)(design.Value * volt)));
                if (full > 0) sensors.Add(Make("bat/full", "Full Charged Capacity", SensorType.Energy, (float)(full.Value * volt)));
                if (cur != null) sensors.Add(Make("bat/rem", "Remaining Capacity", SensorType.Energy, (float)(cur.Value * volt)));
                sensors.Add(Make("bat/v", "Voltage", SensorType.Voltage, (float)volt));
                if (amps is long a && a != 0)
                {
                    var w = (float)(Math.Abs(a) / 1000.0 * volt);
                    sensors.Add(Make("bat/a", "Current", SensorType.Current, a / 1000f));
                    sensors.Add(Make(a < 0 ? "bat/dis" : "bat/chg", a < 0 ? "Discharge Rate" : "Charge Rate", SensorType.Power, w));
                }
                if (temp is long t && t > 0) sensors.Add(Make("bat/t", "Temperature", SensorType.Temperature, t / 100f));
                if (L("CycleCount") is long cy) sensors.Add(Make("bat/cy", "Cycle Count", SensorType.Factor, cy));
                return new HardwareReading("mac/bat", "Battery", HardwareType.Battery, sensors);
            }
            finally { CF.CFRelease(p); }
        }
        finally { IOKit.IOObjectRelease(svc); }
    }

    /// <summary>Наибольшая частота производительных ядер по таблице pmgr, МГц.</summary>
    public static double? MaxCpuMhz => Report.Freqs().P.Count > 0 ? Report.Freqs().P.Max() : null;

    // =====================================================================
    // SMC
    // =====================================================================

    [StructLayout(LayoutKind.Explicit, Size = 80)]
    private struct SmcParam
    {
        [FieldOffset(0)] public uint Key;
        [FieldOffset(28)] public uint DataSize;
        [FieldOffset(32)] public uint DataType;
        [FieldOffset(36)] public byte DataAttributes;
        [FieldOffset(40)] public byte Result;
        [FieldOffset(41)] public byte Status;
        [FieldOffset(42)] public byte Data8;
        [FieldOffset(44)] public uint Data32;
        [FieldOffset(48)] public fixed byte Bytes[32];
    }

    private sealed class Smc
    {
        private static Smc? _instance;
        private static bool _tried;

        public static Smc? Instance
        {
            get
            {
                if (_tried) return _instance;
                _tried = true;
                try { _instance = Open(); } catch { _instance = null; }
                return _instance;
            }
        }

        private readonly uint _conn;
        private readonly Dictionary<uint, (uint Size, uint Type)> _info = [];
        private readonly List<string> _keys = [];
        public int FanCount;

        private Smc(uint conn) => _conn = conn;

        private static Smc? Open()
        {
            var svc = IOKit.IOServiceGetMatchingService(0, IOKit.IOServiceMatching("AppleSMC"));
            if (svc == 0) return null;
            try
            {
                if (IOKit.IOServiceOpen(svc, IOKit.mach_task_self(), 0, out var conn) != 0) return null;
                var smc = new Smc(conn);
                smc.Enumerate();
                return smc;
            }
            finally { IOKit.IOObjectRelease(svc); }
        }

        private static uint Code(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);

        private static string Text(uint c) => Encoding.ASCII.GetString([(byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c]);

        private bool Call(ref SmcParam input, out SmcParam output)
        {
            output = default;
            nint size = sizeof(SmcParam);
            fixed (SmcParam* i = &input)
            fixed (SmcParam* o = &output)
                return IOKit.IOConnectCallStructMethod(_conn, 2, i, sizeof(SmcParam), o, &size) == 0 && o->Result == 0;
        }

        private (uint Size, uint Type)? Info(uint key)
        {
            if (_info.TryGetValue(key, out var x)) return x;
            var p = new SmcParam { Key = key, Data8 = 9 };
            if (!Call(ref p, out var o)) return null;
            return _info[key] = (o.DataSize, o.DataType);
        }

        private byte[]? Raw(uint key, out uint type)
        {
            type = 0;
            if (Info(key) is not { } info || info.Size == 0 || info.Size > 32) return null;
            type = info.Type;
            var p = new SmcParam { Key = key, DataSize = info.Size, Data8 = 5 };
            if (!Call(ref p, out var o)) return null;
            var b = new byte[info.Size];
            for (int i = 0; i < b.Length; i++) b[i] = o.Bytes[i];
            return b;
        }

        public float? Read(string key)
        {
            var b = Raw(Code(key), out var type);
            if (b == null) return null;
            return Text(type) switch
            {
                "flt " when b.Length == 4 => BitConverter.ToSingle(b),
                "ui8 " => b[0],
                "ui16" when b.Length >= 2 => b[0] << 8 | b[1],
                "ui32" when b.Length >= 4 => (float)(uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]),
                "sp78" when b.Length >= 2 => (short)(b[0] << 8 | b[1]) / 256f,
                "fpe2" when b.Length >= 2 => (b[0] << 8 | b[1]) / 4f,
                _ => null,
            };
        }

        private void Enumerate()
        {
            FanCount = (int)(Read("FNum") ?? 0);
            if (Read("#KEY") is not float count) return;
            for (uint i = 0; i < (uint)count && i < 4096; i++)
            {
                var p = new SmcParam { Data8 = 8, Data32 = i };
                if (!Call(ref p, out var o)) continue;
                var name = Text(o.Key);
                if (name[0] == 'T') _keys.Add(name);
            }
        }

        /// <summary>Правдоподобные температуры по ключам с префиксом (Tp — P-ядра, Te — E-ядра, Tg — GPU).</summary>
        public List<float> Values(string prefix)
        {
            var list = new List<float>();
            foreach (var k in _keys)
                if (k.StartsWith(prefix, StringComparison.Ordinal) && Read(k) is float v && v is > 5 and < 130)
                    list.Add(v);
            return list;
        }
    }

    // =====================================================================
    // HID-датчики температуры
    // =====================================================================

    private static class Hid
    {
        private const string Lib = "/System/Library/Frameworks/IOKit.framework/IOKit";
        [DllImport(Lib)] private static extern IntPtr IOHIDEventSystemClientCreate(IntPtr alloc);
        [DllImport(Lib)] private static extern int IOHIDEventSystemClientSetMatching(IntPtr client, IntPtr match);
        [DllImport(Lib)] private static extern IntPtr IOHIDEventSystemClientCopyServices(IntPtr client);
        [DllImport(Lib)] private static extern IntPtr IOHIDServiceClientCopyProperty(IntPtr service, IntPtr key);
        [DllImport(Lib)] private static extern IntPtr IOHIDServiceClientCopyEvent(IntPtr service, long type, int options, long timestamp);
        [DllImport(Lib)] private static extern double IOHIDEventGetFloatValue(IntPtr ev, int field);

        private static IntPtr _client;

        public static List<(string Name, float Value)> Read()
        {
            var list = new List<(string, float)>();
            try
            {
                if (_client == IntPtr.Zero)
                {
                    _client = IOHIDEventSystemClientCreate(IntPtr.Zero);
                    if (_client == IntPtr.Zero) return list;
                    var match = CF.CFDictionaryCreateMutable(IntPtr.Zero, 0, CF.DictKeyCallbacks, CF.DictValueCallbacks);
                    var k1 = CF.Str("PrimaryUsagePage"); var v1 = CF.Int(0xff00);
                    var k2 = CF.Str("PrimaryUsage"); var v2 = CF.Int(5);
                    CF.CFDictionarySetValue(match, k1, v1);
                    CF.CFDictionarySetValue(match, k2, v2);
                    IOHIDEventSystemClientSetMatching(_client, match);
                    foreach (var x in new[] { k1, v1, k2, v2, match }) CF.CFRelease(x);
                }
                var services = IOHIDEventSystemClientCopyServices(_client);
                if (services == IntPtr.Zero) return list;
                var product = CF.Str("Product");
                try
                {
                    var n = CF.CFArrayGetCount(services);
                    for (nint i = 0; i < n; i++)
                    {
                        var svc = CF.CFArrayGetValueAtIndex(services, i);
                        var nameRef = IOHIDServiceClientCopyProperty(svc, product);
                        var name = CF.ToStr(nameRef);
                        if (nameRef != IntPtr.Zero) CF.CFRelease(nameRef);
                        if (name == null) continue;
                        var ev = IOHIDServiceClientCopyEvent(svc, 15 /* kIOHIDEventTypeTemperature */, 0, 0);
                        if (ev == IntPtr.Zero) continue;
                        var v = IOHIDEventGetFloatValue(ev, 15 << 16);
                        CF.CFRelease(ev);
                        if (v is > 5 and < 130) list.Add((name, (float)v));
                    }
                }
                finally
                {
                    CF.CFRelease(product);
                    CF.CFRelease(services);
                }
            }
            catch { /* нет HID-датчиков (Intel Mac) */ }
            return list;
        }
    }

    // =====================================================================
    // IOReport: энергия, частоты и загрузка кластеров
    // =====================================================================

    private sealed record CoreSample(string Kind, float? Mhz, float Load);

    private sealed record ReportSample(float? CpuW, float? GpuW, float? AneW, float? DramW,
        float? PClusterMhz, float? EClusterMhz, float? GpuMhz, float? GpuActive, List<CoreSample> Cores);

    private static class Report
    {
        private const string Lib = "/usr/lib/libIOReport.dylib";
        [DllImport(Lib)] private static extern IntPtr IOReportCopyChannelsInGroup(IntPtr group, IntPtr subgroup, ulong a, ulong b, ulong c);
        [DllImport(Lib)] private static extern void IOReportMergeChannels(IntPtr a, IntPtr b, IntPtr nil);
        [DllImport(Lib)] private static extern IntPtr IOReportCreateSubscription(IntPtr a, IntPtr desired, out IntPtr subbed, ulong id, IntPtr b);
        [DllImport(Lib)] private static extern IntPtr IOReportCreateSamples(IntPtr sub, IntPtr subbed, IntPtr nil);
        [DllImport(Lib)] private static extern IntPtr IOReportCreateSamplesDelta(IntPtr a, IntPtr b, IntPtr nil);
        [DllImport(Lib)] private static extern IntPtr IOReportChannelGetGroup(IntPtr ch);
        [DllImport(Lib)] private static extern IntPtr IOReportChannelGetSubGroup(IntPtr ch);
        [DllImport(Lib)] private static extern IntPtr IOReportChannelGetChannelName(IntPtr ch);
        [DllImport(Lib)] private static extern IntPtr IOReportChannelGetUnitLabel(IntPtr ch);
        [DllImport(Lib)] private static extern long IOReportSimpleGetIntegerValue(IntPtr ch, int idx);
        [DllImport(Lib)] private static extern int IOReportStateGetCount(IntPtr ch);
        [DllImport(Lib)] private static extern IntPtr IOReportStateGetNameForIndex(IntPtr ch, int idx);
        [DllImport(Lib)] private static extern long IOReportStateGetResidency(IntPtr ch, int idx);

        private static bool _tried;
        private static IntPtr _sub, _subbed, _prev;
        private static long _prevAt;

        private static bool Init()
        {
            if (_tried) return _sub != IntPtr.Zero;
            _tried = true;
            if (!MacInfo.AppleSilicon) return false;
            IntPtr Group(string g, string? sg)
            {
                var gs = CF.Str(g);
                var ss = sg != null ? CF.Str(sg) : IntPtr.Zero;
                try { return IOReportCopyChannelsInGroup(gs, ss, 0, 0, 0); }
                finally { CF.CFRelease(gs); if (ss != IntPtr.Zero) CF.CFRelease(ss); }
            }
            var chan = Group("Energy Model", null);
            if (chan == IntPtr.Zero) return false;
            foreach (var (g, sg) in new[] { ("CPU Stats", "CPU Core Performance States"), ("GPU Stats", "GPU Performance States") })
            {
                var other = Group(g, sg);
                if (other == IntPtr.Zero) continue;
                IOReportMergeChannels(chan, other, IntPtr.Zero);
                CF.CFRelease(other);
            }
            var mutable = CF.CFDictionaryCreateMutableCopy(IntPtr.Zero, CF.CFDictionaryGetCount(chan), chan);
            CF.CFRelease(chan);
            _sub = IOReportCreateSubscription(IntPtr.Zero, mutable, out _subbed, 0, IntPtr.Zero);
            CF.CFRelease(mutable);
            return _sub != IntPtr.Zero;
        }

        private static (List<double> E, List<double> P, List<double> Gpu)? _freqs;

        /// <summary>Таблицы частот кластеров и GPU из pmgr (voltage-states), МГц.</summary>
        public static (List<double> E, List<double> P, List<double> Gpu) Freqs()
        {
            if (_freqs is { } f) return f;
            List<double> e = [], p = [], g = [];
            try
            {
                IOKit.ForEach("AppleARMIODevice", o =>
                {
                    if (IOKit.Name(o) != "pmgr") return true;
                    List<double> Table(string key)
                    {
                        var prop = IOKit.Property(o, key);
                        var bytes = CF.Bytes(prop);
                        if (prop != IntPtr.Zero) CF.CFRelease(prop);
                        var list = new List<double>();
                        if (bytes == null) return list;
                        for (int i = 0; i + 8 <= bytes.Length; i += 8) list.Add(BitConverter.ToUInt32(bytes, i));
                        // M1–M3 — герцы, M4 — килогерцы
                        var div = list.Count > 0 && list.Max() < 1e7 ? 1e3 : 1e6;
                        return list.Select(v => v / div).ToList();
                    }
                    e = Table("voltage-states1-sram");
                    p = Table("voltage-states5-sram");
                    g = Table("voltage-states9");
                    if (g.Count > 0 && g[0] == 0) g.RemoveAt(0);
                    return false;
                });
            }
            catch { /* ignore */ }
            _freqs = (e, p, g);
            return _freqs.Value;
        }

        private static (float? Mhz, float Active) Residency(IntPtr ch, List<double> freqs)
        {
            var n = IOReportStateGetCount(ch);
            int offset = 0;
            while (offset < n && CF.ToStr(IOReportStateGetNameForIndex(ch, offset)) is "IDLE" or "DOWN" or "OFF") offset++;
            double total = 0, active = 0, weighted = 0;
            for (int i = 0; i < n; i++)
            {
                var r = IOReportStateGetResidency(ch, i);
                total += r;
                if (i < offset) continue;
                active += r;
                var fi = i - offset;
                if (fi < freqs.Count) weighted += r * freqs[fi];
            }
            float? mhz = active > 0 && freqs.Count > 0 ? (float)(weighted / active) : null;
            return (mhz, total > 0 ? (float)(active / total * 100) : 0);
        }

        public static ReportSample? Sample()
        {
            if (!Init()) return null;
            var cur = IOReportCreateSamples(_sub, _subbed, IntPtr.Zero);
            var now = Stopwatch.GetTimestamp();
            if (cur == IntPtr.Zero) return null;
            if (_prev == IntPtr.Zero)
            {
                _prev = cur;
                _prevAt = now;
                return null;
            }
            var dt = (now - _prevAt) / (double)Stopwatch.Frequency;
            var delta = IOReportCreateSamplesDelta(_prev, cur, IntPtr.Zero);
            CF.CFRelease(_prev);
            _prev = cur;
            _prevAt = now;
            if (delta == IntPtr.Zero || dt <= 0.05) { if (delta != IntPtr.Zero) CF.CFRelease(delta); return null; }

            try
            {
                var freqs = Freqs();
                double cpuJ = 0, gpuJ = 0, aneJ = 0, dramJ = 0;
                bool hasCpu = false, hasGpu = false, hasAne = false, hasDram = false;
                float? gpuMhz = null, gpuActive = null;
                var cores = new List<CoreSample>();
                var arr = CF.Get(delta, "IOReportChannels");
                var count = arr != IntPtr.Zero ? CF.CFArrayGetCount(arr) : 0;
                for (nint i = 0; i < count; i++)
                {
                    var ch = CF.CFArrayGetValueAtIndex(arr, i);
                    var group = CF.ToStr(IOReportChannelGetGroup(ch));
                    var sub = CF.ToStr(IOReportChannelGetSubGroup(ch));
                    var name = CF.ToStr(IOReportChannelGetChannelName(ch)) ?? "";
                    if (group == "Energy Model")
                    {
                        var unit = CF.ToStr(IOReportChannelGetUnitLabel(ch))?.Trim() ?? "mJ";
                        var j = IOReportSimpleGetIntegerValue(ch, 0) / unit switch { "nJ" => 1e9, "uJ" => 1e6, _ => 1e3 };
                        if (name == "CPU Energy") { cpuJ += j; hasCpu = true; }
                        else if (name == "GPU Energy") { gpuJ += j; hasGpu = true; }
                        else if (name.StartsWith("ANE", StringComparison.Ordinal)) { aneJ += j; hasAne = true; }
                        else if (name.StartsWith("DRAM", StringComparison.Ordinal)) { dramJ += j; hasDram = true; }
                    }
                    else if (group == "CPU Stats" && sub == "CPU Core Performance States")
                    {
                        var kind = name.StartsWith("E", StringComparison.Ordinal) ? "E" : name.StartsWith("P", StringComparison.Ordinal) ? "P" : null;
                        if (kind == null) continue;
                        var (mhz, load) = Residency(ch, kind == "E" ? freqs.E : freqs.P);
                        cores.Add(new CoreSample(kind, mhz, load));
                    }
                    else if (group == "GPU Stats" && sub == "GPU Performance States" && name == "GPUPH")
                    {
                        var (mhz, active) = Residency(ch, freqs.Gpu);
                        gpuMhz = mhz;
                        gpuActive = active;
                    }
                }
                // P-ядра первыми, как в «Мониторинге системы»
                cores = cores.Where(c => c.Kind == "P").Concat(cores.Where(c => c.Kind == "E")).ToList();
                float? Cluster(string k)
                {
                    var c = cores.Where(x => x.Kind == k && x.Mhz != null).ToList();
                    if (c.Count == 0) return null;
                    var w = c.Sum(x => x.Load);
                    return w > 0.5 ? (float)(c.Sum(x => x.Mhz!.Value * x.Load) / w) : c.Max(x => x.Mhz);
                }
                float? W(bool has, double j) => has ? (float)(j / dt) : null;
                return new ReportSample(W(hasCpu, cpuJ), W(hasGpu, gpuJ), W(hasAne, aneJ), W(hasDram, dramJ),
                    Cluster("P"), Cluster("E"), gpuMhz, gpuActive, cores);
            }
            finally { CF.CFRelease(delta); }
        }
    }
}
