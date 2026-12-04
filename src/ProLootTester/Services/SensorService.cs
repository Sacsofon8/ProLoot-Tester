using System.Diagnostics;
using System.Security.Principal;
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
    private object? _computer; // LibreHardwareMonitor.Computer (только Windows)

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
                _posix = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
                return;
            }
            try
            {
                _computer = LhmBackend.Open();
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
        if (_posix) return OperatingSystem.IsMacOS() ? Platform.Mac.MacSensors.Read() : Hwmon.Read();
        lock (_lock)
        {
            return _computer == null ? [] : LhmBackend.Read(_computer);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { if (_computer != null) LhmBackend.Close(_computer); }
            catch { /* ignore */ }
            _computer = null;
        }
    }
}
