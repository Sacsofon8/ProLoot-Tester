using ProLootTester.Localization;

namespace ProLootTester.Services;

/// <summary>Ключевые показатели процессора, видеокарты и батареи из одного опроса датчиков.</summary>
public sealed record LiveSnapshot(
    float? CpuTemp, float? CpuPower, float? CpuClock, float? CpuLoad,
    float? GpuTemp, float? GpuPower, float? GpuClock, float? GpuLoad,
    float? BatteryRateW, float? BatteryRemainingMWh, float? BatteryLevel,
    float? V12 = null, float? V5 = null, float? V33 = null,
    float? SystemW = null, float? AdapterW = null,
    float? GpuHotSpot = null, float? GpuMemTemp = null, float? GpuMemUsedMb = null, float? GpuMemTotalMb = null,
    float? GpuMemClock = null, float? GpuFanRpm = null)
{
    /// <summary>Линии блока питания с датчиков материнской платы (только правдоподобные значения).</summary>
    private static float? Rail(List<SensorReading> volts, Func<string, bool> match, float min, float max) =>
        volts.Where(s => match(s.Name.Replace(" ", "")) && s.Value >= min && s.Value <= max).Select(s => s.Value).FirstOrDefault();

    private static bool Standby(string n) =>
        n.Contains("Standby", StringComparison.OrdinalIgnoreCase) || n.Contains("VSB", StringComparison.OrdinalIgnoreCase) ||
        n.Contains("Battery", StringComparison.OrdinalIgnoreCase) || n.Contains("VBAT", StringComparison.OrdinalIgnoreCase);

    public static LiveSnapshot From(List<HardwareReading> data)
    {
        var cpu = data.Where(h => h.Type == HardwareType.Cpu).SelectMany(h => h.Sensors).Where(s => s.Value != null).ToList();
        var cpuTemp = cpu.Where(s => s.Type == SensorType.Temperature && !SensorNames.IsThreshold(s.Name) &&
                                     !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
                         .Select(s => s.Value).Max();
        var cpuPower = cpu.Where(s => s.Type == SensorType.Power && s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                          .Select(s => s.Value).Max();
        // Средняя частота ядер: по ней видно снижение частоты (троттлинг)
        var clocks = cpu.Where(s => s.Type == SensorType.Clock &&
                                    s.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) &&
                                    !s.Name.Contains("Effective", StringComparison.OrdinalIgnoreCase) &&
                                    !s.Name.Contains("Average", StringComparison.OrdinalIgnoreCase))
                        .Select(s => s.Value!.Value).Where(v => v > 100).ToList();
        float? cpuClock = clocks.Count > 0 ? clocks.Average() : null;
        var cpuLoad = cpu.Where(s => s.Type == SensorType.Load && s.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase))
                         .Select(s => s.Value).FirstOrDefault();

        var gpu = data.Where(h => h.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuApple).ToList();
        // Дискретная видеокарта важнее встроенной
        var main = gpu.FirstOrDefault(h => h.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd &&
                                           h.Sensors.Any(s => s.Type == SensorType.Power && s.Value > 0))
                   ?? gpu.FirstOrDefault(h => h.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd)
                   ?? gpu.FirstOrDefault();
        var gs = main?.Sensors.Where(s => s.Value != null).ToList() ?? [];
        var gpuTemp = gs.Where(s => s.Type == SensorType.Temperature && !SensorNames.IsThreshold(s.Name) &&
                                    !s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) &&
                                    !s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                        .Select(s => s.Value).Max();
        var gpuPower = gs.Where(s => s.Type == SensorType.Power).Select(s => s.Value).Max();
        var gpuClock = gs.Where(s => s.Type == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                         .Select(s => s.Value).Max();
        var gpuLoad = gs.Where(s => s.Type == SensorType.Load && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        .Select(s => s.Value).Max();

        // Горячая точка, память, видеопамять (имена датчиков NVIDIA/AMD/Intel в LibreHardwareMonitor)
        bool Has(SensorReading s, string part) => s.Name.Contains(part, StringComparison.OrdinalIgnoreCase);
        var hotSpot = gs.Where(s => s.Type == SensorType.Temperature && Has(s, "Hot Spot") && !SensorNames.IsThreshold(s.Name)).Select(s => s.Value).Max();
        var memTemp = gs.Where(s => s.Type == SensorType.Temperature && Has(s, "Memory") && !SensorNames.IsThreshold(s.Name)).Select(s => s.Value).Max();
        var memUsed = gs.Where(s => s.Type == SensorType.SmallData && Has(s, "GPU Memory Used")).Select(s => s.Value).FirstOrDefault()
                      ?? gs.Where(s => s.Type == SensorType.SmallData && Has(s, "Dedicated Memory Used")).Select(s => s.Value).FirstOrDefault()
                      ?? gs.Where(s => s.Type == SensorType.SmallData && Has(s, "Memory Used")).Select(s => s.Value).FirstOrDefault();
        var memTotal = gs.Where(s => s.Type == SensorType.SmallData && Has(s, "GPU Memory Total")).Select(s => s.Value).FirstOrDefault()
                       ?? gs.Where(s => s.Type == SensorType.SmallData && Has(s, "Dedicated Memory Total")).Select(s => s.Value).FirstOrDefault();
        var memClock = gs.Where(s => s.Type == SensorType.Clock && Has(s, "Memory")).Select(s => s.Value).Max();
        var fan = gs.Where(s => s.Type == SensorType.Fan).Select(s => s.Value).Max();

        // Батарея: мощность разряда (Вт) и остаток энергии (мВт·ч)
        var bat = data.Where(h => h.Type == HardwareType.Battery).SelectMany(h => h.Sensors).Where(s => s.Value != null).ToList();
        var rate = bat.Where(s => s.Type == SensorType.Power && s.Name.Contains("Discharge", StringComparison.OrdinalIgnoreCase))
                      .Select(s => s.Value).Sum();
        var remaining = bat.Where(s => s.Type == SensorType.Energy && s.Name.Contains("Remaining", StringComparison.OrdinalIgnoreCase))
                           .Select(s => s.Value).Sum();
        var level = bat.Where(s => s.Type == SensorType.Level && s.Name.Contains("Charge", StringComparison.OrdinalIgnoreCase))
                       .Select(s => s.Value).Max();

        var volts = data.Where(h => h.Type is HardwareType.SuperIO or HardwareType.Motherboard)
                        .SelectMany(h => h.Sensors).Where(s => s.Type == SensorType.Voltage && s.Value != null).ToList();
        var v12 = Rail(volts, n => !Standby(n) && (n.StartsWith("+12V", StringComparison.OrdinalIgnoreCase) || n.StartsWith("12V", StringComparison.OrdinalIgnoreCase)), 9f, 15f);
        var v5 = Rail(volts, n => !Standby(n) && (n.StartsWith("+5V", StringComparison.OrdinalIgnoreCase) || n.StartsWith("5V", StringComparison.OrdinalIgnoreCase)), 4f, 6f);
        var v33 = Rail(volts, n => !Standby(n) && (n.StartsWith("+3.3V", StringComparison.OrdinalIgnoreCase) || n.StartsWith("3.3V", StringComparison.OrdinalIgnoreCase) ||
                                                    n.StartsWith("3VCC", StringComparison.OrdinalIgnoreCase) || n.StartsWith("+3V3", StringComparison.OrdinalIgnoreCase)), 2.8f, 3.8f);

        // Mac: общая мощность компьютера и мощность от адаптера (SMC)
        var board = data.Where(h => h.Type == HardwareType.Motherboard).SelectMany(h => h.Sensors)
                        .Where(s => s.Type == SensorType.Power && s.Value != null).ToList();
        var systemW = board.Where(s => s.Name == "System Total").Select(s => s.Value).FirstOrDefault();
        var adapterW = board.Where(s => s.Name == "DC In").Select(s => s.Value).FirstOrDefault();

        return new LiveSnapshot(cpuTemp, cpuPower, cpuClock, cpuLoad, gpuTemp, gpuPower, gpuClock, gpuLoad,
            rate > 0 ? rate : null, remaining > 0 ? remaining : null, level, v12, v5, v33, systemW, adapterW,
            hotSpot, memTemp, memUsed, memTotal, memClock, fan);
    }
}
