using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using ProLootTester.Localization;

namespace ProLootTester.Services;

/// <summary>Скорость шины устройства: PCIe (видеокарта, NVMe) или SATA.</summary>
public sealed record BusLink(string Kind, int CurGen, int CurWidth, int MaxGen, int MaxWidth)
{
    public static string PcieName(int gen) => gen switch
    {
        1 => "PCIe 1.0", 2 => "PCIe 2.0", 3 => "PCIe 3.0", 4 => "PCIe 4.0", 5 => "PCIe 5.0", 6 => "PCIe 6.0", _ => "PCIe",
    };

    public static string SataName(int gen) => gen switch
    {
        1 => $"SATA I (1,5 {Loc.T("UnitGbps")})", 2 => $"SATA II (3 {Loc.T("UnitGbps")})", 3 => $"SATA III (6 {Loc.T("UnitGbps")})", _ => "SATA",
    };

    /// <summary>«PCIe 4.0 ×16» и, если отличается, «(поддерживает PCIe 5.0 ×16)».</summary>
    public string Text(string supportsWord)
    {
        if (Kind == "sata")
        {
            var cur = CurGen > 0 ? SataName(CurGen) : SataName(MaxGen);
            return MaxGen > CurGen && CurGen > 0 ? $"{cur} ({supportsWord} {SataName(MaxGen)})" : cur;
        }
        var now = CurGen > 0 ? $"{PcieName(CurGen)} ×{CurWidth}" : $"{PcieName(MaxGen)} ×{MaxWidth}";
        var max = $"{PcieName(MaxGen)} ×{MaxWidth}";
        return CurGen > 0 && (MaxGen != CurGen || MaxWidth != CurWidth) && MaxGen > 0 ? $"{now} ({supportsWord} {max})" : now;
    }

    /// <summary>Работает ли устройство медленнее, чем умеет (ниже поколение или меньше линий).</summary>
    public bool Degraded => CurGen > 0 && MaxGen > 0 && (CurGen < MaxGen || (Kind == "pcie" && CurWidth < MaxWidth));

    public JsonObject ToJson() => Kind == "sata"
        ? new JsonObject { ["interface"] = "sata", ["current_gen"] = CurGen > 0 ? CurGen : null, ["max_gen"] = MaxGen > 0 ? MaxGen : null }
        : new JsonObject
        {
            ["interface"] = "pcie",
            ["current_gen"] = CurGen > 0 ? CurGen : null,
            ["current_width"] = CurWidth > 0 ? CurWidth : null,
            ["max_gen"] = MaxGen > 0 ? MaxGen : null,
            ["max_width"] = MaxWidth > 0 ? MaxWidth : null,
        };
}

/// <summary>
/// Скорость шины через свойства устройств Windows (DEVPKEY_PciDevice_*) и, для SATA,
/// через команду ATA IDENTIFY DEVICE (нужны права администратора).
/// </summary>
public static class LinkInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    // {3AB22E31-8264-4B4E-9AF5-A8D2D8E33E62}: 9 CurrentLinkSpeed, 10 CurrentLinkWidth, 11 MaxLinkSpeed, 12 MaxLinkWidth
    private static readonly Guid PciDevice = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62");

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, char[] buffer, int length, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DevPropKey key, out uint type, byte[]? buffer, ref uint size, uint flags);

    private static uint? Prop(uint devInst, uint pid)
    {
        var key = new DevPropKey { Fmtid = PciDevice, Pid = pid };
        var buf = new byte[4];
        uint size = 4;
        if (CM_Get_DevNode_PropertyW(devInst, ref key, out _, buf, ref size, 0) != 0 || size < 4) return null;
        return BitConverter.ToUInt32(buf, 0);
    }

    private static string? DeviceId(uint devInst)
    {
        var buf = new char[512];
        return CM_Get_Device_IDW(devInst, buf, buf.Length, 0) == 0 ? new string(buf).TrimEnd('\0') : null;
    }

    private static BusLink? PcieOf(uint devInst)
    {
        var curSpeed = Prop(devInst, 9);
        var curWidth = Prop(devInst, 10);
        var maxSpeed = Prop(devInst, 11);
        var maxWidth = Prop(devInst, 12);
        if (curSpeed == null && maxSpeed == null) return null;
        int Gen(uint? v) => v is >= 1 and <= 6 ? (int)v.Value : 0;
        int Width(uint? v) => v is > 0 and <= 32 ? (int)v.Value : 0;
        return new BusLink("pcie", Gen(curSpeed), Width(curWidth), Gen(maxSpeed), Width(maxWidth));
    }

    /// <summary>PCIe-устройство по идентификатору (Win32_VideoController.PNPDeviceID).</summary>
    public static BusLink? ForPnpId(string? pnpId)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(pnpId)) return null;
        try
        {
            if (CM_Locate_DevNodeW(out var inst, pnpId, 0) != 0) return null;
            return PcieOf(inst);
        }
        catch { return null; }
    }

    /// <summary>Видеокарта по названию адаптера.</summary>
    public static BusLink? ForGpu(string name)
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController");
            foreach (var o in s.Get().Cast<ManagementBaseObject>())
            {
                var n = o["Name"]?.ToString()?.Trim() ?? "";
                if (string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase))
                    return ForPnpId(o["PNPDeviceID"]?.ToString());
            }
        }
        catch { /* ignore */ }
        return null;
    }

    /// <summary>Все видеокарты на шине PCI: название и скорость шины.</summary>
    public static List<(string Name, BusLink Link)> AllGpus()
    {
        var list = new List<(string, BusLink)>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController");
            foreach (var o in s.Get().Cast<ManagementBaseObject>())
                if (ForPnpId(o["PNPDeviceID"]?.ToString()) is { } l) list.Add((o["Name"]?.ToString()?.Trim() ?? "", l));
        }
        catch { /* ignore */ }
        return list;
    }

    /// <summary>Текст для видеокарты: в простое она снижает скорость шины ради экономии энергии.</summary>
    public static string GpuText(BusLink l)
    {
        var max = $"{BusLink.PcieName(l.MaxGen)} ×{l.MaxWidth}";
        if (l.CurGen <= 0) return max;
        var now = $"{BusLink.PcieName(l.CurGen)} ×{l.CurWidth}";
        return now == max ? max : $"{max} · {Loc.T("LinkNow")} {now} ({Loc.T("LinkIdleHint")})";
    }

    /// <summary>Шина диска по номеру (\\.\PhysicalDriveN): PCIe у NVMe, SATA — по IDENTIFY.</summary>
    public static BusLink? ForDisk(int diskNumber, string bus)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            if (bus == "NVMe")
            {
                using var s = new ManagementObjectSearcher($"SELECT PNPDeviceID FROM Win32_DiskDrive WHERE Index = {diskNumber}");
                var pnp = s.Get().Cast<ManagementBaseObject>().Select(o => o["PNPDeviceID"]?.ToString()).FirstOrDefault();
                if (pnp == null || CM_Locate_DevNodeW(out var inst, pnp, 0) != 0) return null;
                // Поднимаемся от диска к контроллеру NVMe на шине PCI
                for (int i = 0; i < 4; i++)
                {
                    if (CM_Get_Parent(out var parent, inst, 0) != 0) return null;
                    inst = parent;
                    if (DeviceId(inst)?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true) return PcieOf(inst);
                }
                return null;
            }
            if (bus is "SATA" or "ATA" or "RAID" or "SCSI") return Sata(diskNumber);
        }
        catch { /* ignore */ }
        return null;
    }

    // ---------- SATA: ATA IDENTIFY DEVICE ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct AtaPassThroughEx
    {
        public ushort Length;
        public ushort AtaFlags;
        public byte PathId, TargetId, Lun, Reserved;
        public uint DataTransferLength;
        public uint TimeOutValue;
        public uint ReservedUlong;
        public IntPtr DataBufferOffset;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] PreviousTaskFile;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] CurrentTaskFile;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);

    private const uint IoctlAtaPassThrough = 0x0004D02C;

    private static BusLink? Sata(int diskNumber)
    {
        using var h = CreateFileW($@"\\.\PhysicalDrive{diskNumber}", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return null; // без прав администратора
        var header = Marshal.SizeOf<AtaPassThroughEx>();
        var total = header + 512;
        var mem = Marshal.AllocHGlobal(total);
        try
        {
            var zero = new byte[total];
            Marshal.Copy(zero, 0, mem, total);
            var task = new byte[8];
            task[6] = 0xEC; // IDENTIFY DEVICE
            var apt = new AtaPassThroughEx
            {
                Length = (ushort)header,
                AtaFlags = 0x01 | 0x02, // DRDY_REQUIRED | DATA_IN
                DataTransferLength = 512,
                TimeOutValue = 3,
                DataBufferOffset = new IntPtr(header),
                PreviousTaskFile = new byte[8],
                CurrentTaskFile = task,
            };
            Marshal.StructureToPtr(apt, mem, false);
            if (!DeviceIoControl(h, IoctlAtaPassThrough, mem, total, mem, total, out _, IntPtr.Zero)) return null;
            var data = new byte[512];
            Marshal.Copy(mem + header, data, 0, 512);
            var w76 = BitConverter.ToUInt16(data, 152);
            var w77 = BitConverter.ToUInt16(data, 154);
            if (w76 == 0 || w76 == 0xFFFF) return null; // не SATA (например, PATA или мост USB)
            var max = (w76 & 0x8) != 0 ? 3 : (w76 & 0x4) != 0 ? 2 : (w76 & 0x2) != 0 ? 1 : 0;
            var cur = (w77 >> 1) & 0x7;
            if (cur is < 1 or > 3) cur = 0;
            return max == 0 && cur == 0 ? null : new BusLink("sata", cur, 1, max, 1);
        }
        catch { return null; }
        finally { Marshal.FreeHGlobal(mem); }
    }

    /// <summary>Номер диска для MSFT_PhysicalDisk.DeviceId.</summary>
    public static int? DiskNumber(string deviceId) =>
        int.TryParse(deviceId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
}
