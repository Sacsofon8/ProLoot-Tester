using System.Globalization;
using System.Management;
using LibreHardwareMonitor.Hardware;
using ProLootTester.Localization;

namespace ProLootTester.Services;

/// <summary>Состояние одного физического диска.</summary>
public sealed class DiskHealth
{
    public string DeviceId = "";
    public string Name = "";
    public string Serial = "";
    public string Firmware = "";
    public string Bus = "";
    public int MediaType;
    public double Size;
    public Health WindowsHealth = Health.None;
    public List<string> Volumes = [];
    /// <summary>Шина: PCIe у NVMe, SATA у SATA-дисков.</summary>
    public BusLink? Link;

    // Счётчики надёжности Windows (нужны права администратора)
    public double? Temperature, TemperatureMax, Wear, PowerOnHours;
    public double? ReadErrorsUncorrected, WriteErrorsUncorrected, ReadErrorsTotal, WriteErrorsTotal;
    public double? StartStopCycles, LoadUnloadCycles;

    // Данные LibreHardwareMonitor (SMART / NVMe health log)
    public double? DataReadGb, DataWrittenGb, PercentageUsed, RemainingLife, AvailableSpare, SpareThreshold, LiveTemperature;

    public bool IsSsd => MediaType == 4 || Bus == "NVMe";

    /// <summary>Оставшийся ресурс в процентах, если диск его сообщает.</summary>
    public double? Life =>
        RemainingLife ?? (PercentageUsed is double p ? Math.Max(0, 100 - p) : Wear is double w && w > 0 ? Math.Max(0, 100 - w) : null);

    public (Health Verdict, List<string> ReasonKeys) Evaluate()
    {
        var verdict = Health.Good;
        var reasons = new List<string>();

        void Raise(Health h, string reason)
        {
            if (h > verdict) verdict = h;
            reasons.Add(reason);
        }

        if (WindowsHealth == Health.Bad) Raise(Health.Bad, "ReasonWindowsBad");
        else if (WindowsHealth == Health.Warn) Raise(Health.Warn, "ReasonWindowsWarn");

        if (Life is double life)
        {
            if (life <= 10) Raise(Health.Bad, "ReasonLifeLow");
            else if (life <= 30) Raise(Health.Warn, "ReasonLifeMid");
        }
        if (AvailableSpare is double spare && SpareThreshold is double thr && thr > 0 && spare < thr)
            Raise(Health.Bad, "ReasonSpare");
        if ((ReadErrorsUncorrected ?? 0) + (WriteErrorsUncorrected ?? 0) > 0)
            Raise(Health.Warn, "ReasonErrors");

        var temp = LiveTemperature ?? Temperature;
        if (temp is double t && t >= (IsSsd ? 70 : 55)) Raise(Health.Warn, "ReasonHot");

        return (verdict, reasons);
    }
}

/// <summary>Сведения о дисках: Windows Storage WMI + LibreHardwareMonitor.</summary>
public static class StorageService
{
    private const string StorageScope = @"root\Microsoft\Windows\Storage";

    public static List<DiskHealth> Collect()
    {
        var disks = new List<DiskHealth>();
        if (!OperatingSystem.IsWindows()) return Platform.Posix.Disks();

        foreach (var d in Query("SELECT DeviceId, FriendlyName, SerialNumber, FirmwareVersion, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"))
        {
            disks.Add(new DiskHealth
            {
                DeviceId = Str(d, "DeviceId"),
                Name = Str(d, "FriendlyName"),
                Serial = Str(d, "SerialNumber"),
                Firmware = Str(d, "FirmwareVersion"),
                MediaType = (int)(Num(d, "MediaType") ?? 0),
                Bus = BusName((int)(Num(d, "BusType") ?? 0)),
                Size = Num(d, "Size") ?? 0,
                WindowsHealth = Str(d, "HealthStatus") switch
                {
                    "0" => Health.Good,
                    "1" => Health.Warn,
                    "2" => Health.Bad,
                    _ => Health.None,
                },
            });
        }

        // Буквы разделов
        foreach (var p in Query("SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
        {
            var letter = DriveLetter(p);
            if (letter == null) continue;
            var disk = disks.FirstOrDefault(x => x.DeviceId == Str(p, "DiskNumber"));
            disk?.Volumes.Add($"{letter}:");
        }

        // Версия шины (PCIe / SATA)
        foreach (var disk in disks)
            if (LinkInfo.DiskNumber(disk.DeviceId) is int num) disk.Link = LinkInfo.ForDisk(num, disk.Bus);

        // Счётчики надёжности (без прав администратора обычно пусто)
        foreach (var r in Query("SELECT * FROM MSFT_StorageReliabilityCounter"))
        {
            var disk = disks.FirstOrDefault(x => x.DeviceId == Str(r, "DeviceId"));
            if (disk == null) continue;
            disk.Temperature = Positive(Num(r, "Temperature"));
            disk.TemperatureMax = Positive(Num(r, "TemperatureMax"));
            disk.Wear = Num(r, "Wear");
            disk.PowerOnHours = Num(r, "PowerOnHours");
            disk.ReadErrorsTotal = Num(r, "ReadErrorsTotal");
            disk.ReadErrorsUncorrected = Num(r, "ReadErrorsUncorrected");
            disk.WriteErrorsTotal = Num(r, "WriteErrorsTotal");
            disk.WriteErrorsUncorrected = Num(r, "WriteErrorsUncorrected");
            disk.StartStopCycles = Num(r, "StartStopCycleCount");
            disk.LoadUnloadCycles = Num(r, "LoadUnloadCycleCount");
        }

        // Данные SMART через LibreHardwareMonitor
        if (SensorService.Instance.IsOpen)
        {
            var storage = SensorService.Instance.Read().Where(h => h.Type == HardwareType.Storage).ToList();
            foreach (var disk in disks)
            {
                var hw = storage.FirstOrDefault(h => SameName(h.Name, disk.Name));
                if (hw == null) continue;
                foreach (var s in hw.Sensors)
                {
                    if (s.Value is not float v) continue;
                    var n = s.Name;
                    if (s.Type == SensorType.Data && n.Contains("Read", StringComparison.OrdinalIgnoreCase)) disk.DataReadGb = v;
                    else if (s.Type == SensorType.Data && n.Contains("Written", StringComparison.OrdinalIgnoreCase)) disk.DataWrittenGb = v;
                    else if (n.Equals("Percentage Used", StringComparison.OrdinalIgnoreCase)) disk.PercentageUsed = v;
                    else if (n.Equals("Remaining Life", StringComparison.OrdinalIgnoreCase)) disk.RemainingLife = v;
                    else if (n.Equals("Available Spare", StringComparison.OrdinalIgnoreCase)) disk.AvailableSpare = v;
                    else if (n.Equals("Available Spare Threshold", StringComparison.OrdinalIgnoreCase)) disk.SpareThreshold = v;
                    else if (s.Type == SensorType.Temperature && !SensorNames.IsThreshold(n) && disk.LiveTemperature == null)
                        disk.LiveTemperature = v;
                }
            }
        }

        return disks.OrderBy(d => int.TryParse(d.DeviceId, out var n) ? n : 99).ToList();
    }

    private static bool SameName(string a, string b)
    {
        static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var x = Norm(a);
        var y = Norm(b);
        return x.Length > 0 && y.Length > 0 && (x == y || x.Contains(y) || y.Contains(x));
    }

    // ---------- WMI ----------

    private static List<ManagementBaseObject> Query(string wql)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(StorageScope, wql);
            return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch { return []; }
    }

    private static string Str(ManagementBaseObject o, string prop)
    {
        try { return o[prop]?.ToString()?.Trim() ?? ""; }
        catch { return ""; }
    }

    private static double? Num(ManagementBaseObject o, string prop)
    {
        try
        {
            var v = o[prop];
            return v == null ? null : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }
        catch { return null; }
    }

    private static double? Positive(double? v) => v is > 0 ? v : null;

    private static char? DriveLetter(ManagementBaseObject p)
    {
        try
        {
            var v = p["DriveLetter"];
            var c = v switch
            {
                char ch => ch,
                ushort u => (char)u,
                string s when s.Length > 0 => s[0],
                _ => '\0',
            };
            return char.IsLetter(c) ? char.ToUpperInvariant(c) : null;
        }
        catch { return null; }
    }

    private static string BusName(int bus) => bus switch
    {
        1 => "SCSI",
        3 => "ATA",
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        17 => "NVMe",
        _ => "",
    };
}
