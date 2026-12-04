using System.Runtime.CompilerServices;
using Lhm = LibreHardwareMonitor.Hardware;

namespace ProLootTester.Services;

/// <summary>Датчики Windows через LibreHardwareMonitor. Вызывается только в Windows.</summary>
internal static class LhmBackend
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object Open()
    {
        var c = new Lhm.Computer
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
        return c;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<HardwareReading> Read(object computer)
    {
        var result = new List<HardwareReading>();
        foreach (var hw in ((Lhm.Computer)computer).Hardware) Collect(hw, null, result);
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Close(object computer) => ((Lhm.Computer)computer).Close();

    private static void Collect(Lhm.IHardware hw, string? parentName, List<HardwareReading> into)
    {
        try { hw.Update(); }
        catch { /* отдельное устройство может не отвечать */ }

        var name = parentName == null ? hw.Name : $"{parentName} · {hw.Name}";
        var sensors = new List<SensorReading>();
        foreach (var s in hw.Sensors)
            if (Enum.TryParse<SensorType>(s.SensorType.ToString(), out var type))
                sensors.Add(new SensorReading(s.Identifier.ToString(), s.Name, type, s.Value, s.Min, s.Max));
        if (sensors.Count > 0 && Enum.TryParse<HardwareType>(hw.HardwareType.ToString(), out var htype))
            into.Add(new HardwareReading(hw.Identifier.ToString(), name, htype, sensors));

        foreach (var sub in hw.SubHardware)
            Collect(sub, hw.Name, into);
    }
}
