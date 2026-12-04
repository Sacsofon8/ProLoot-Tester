using System.Diagnostics;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using ProLootTester.Services.Platform;

namespace ProLootTester.Services;

public sealed record SensorReading(string Id, string Name, SensorType Type, float? Value, float? Min, float? Max);

public sealed record HardwareReading(string Id, string Name, HardwareType Type, List<SensorReading> Sensors);

/// <summary>
/// Опрос датчиков через LibreHardwareMonitor.
/// Температуры CPU и датчики материнской платы требуют прав администратора и драйвера PawnIO.
/// </summary>
public sealed class SensorService : IDisposable
{
    private static SensorService? _instance;
    public static SensorService Instance => _instance ??= new SensorService();

    private readonly object _lock = new();
    private Computer? _computer;

    private bool _posix;

    public bool IsOpen => _computer != null || _posix;
    public string? OpenError { get; private set; }

    public static bool IsAdmin
    {
        get
        {
            // В Linux и macOS датчики читаются без повышения прав
            if (!OperatingSystem.IsWindows()) return true;
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    /// <summary>Установлен ли драйвер PawnIO (служба в реестре).</summary>
    public static bool IsPawnIoInstalled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
                return key != null;
            }
            catch { return false; }
        }
    }

    /// <summary>Перезапустить программу с правами администратора (покажет запрос UAC).</summary>
    public static bool RestartAsAdmin()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (path == null) return false;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch
        {
            return false; // пользователь нажал «Нет» в UAC
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    public Task OpenAsync() => Task.Run(() =>
    {
        lock (_lock)
        {
            if (_computer != null || _posix) return;
            if (!OperatingSystem.IsWindows())
            {
                _posix = OperatingSystem.IsLinux();
                return;
            }
            try
            {
                var c = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = true,
                    IsMotherboardEnabled = true,
                    IsStorageEnabled = true,
                    IsBatteryEnabled = true,
                    IsControllerEnabled = true,
                    IsNetworkEnabled = false,
                };
                c.Open();
                _computer = c;
            }
            catch (Exception ex)
            {
                OpenError = ex.Message;
            }
        }
    });

    /// <summary>Обновить все датчики и вернуть снимок (вызывать не из UI-потока).</summary>
    public List<HardwareReading> Read()
    {
        if (_posix) return Hwmon.Read();
        var result = new List<HardwareReading>();
        lock (_lock)
        {
            if (_computer == null) return result;
            foreach (var hw in _computer.Hardware)
                Collect(hw, null, result);
        }
        return result;
    }

    private static void Collect(IHardware hw, string? parentName, List<HardwareReading> into)
    {
        try { hw.Update(); }
        catch { /* отдельное устройство может не отвечать */ }

        var name = parentName == null ? hw.Name : $"{parentName} · {hw.Name}";
        var sensors = hw.Sensors
            .Select(s => new SensorReading(s.Identifier.ToString(), s.Name, s.SensorType, s.Value, s.Min, s.Max))
            .ToList();
        if (sensors.Count > 0)
            into.Add(new HardwareReading(hw.Identifier.ToString(), name, hw.HardwareType, sensors));

        foreach (var sub in hw.SubHardware)
            Collect(sub, hw.Name, into);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { _computer?.Close(); }
            catch { /* ignore */ }
            _computer = null;
        }
    }
}
