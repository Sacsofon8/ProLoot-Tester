using LibreHardwareMonitor.Hardware;
using ProLootTester.Localization;

namespace ProLootTester.Services;

/// <summary>Ключевые показатели процессора, видеокарты и батареи из одного опроса датчиков.</summary>
public sealed record LiveSnapshot(
    float? CpuTemp, float? CpuPower, float? CpuClock, float? CpuLoad,
    float? GpuTemp, float? GpuPower, float? GpuClock, float? GpuLoad,
    float? BatteryRateW, float? BatteryRemainingMWh, float? BatteryLevel)
{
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

        var gpu = data.Where(h => h.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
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

        // Батарея: мощность разряда (Вт) и остаток энергии (мВт·ч)
        var bat = data.Where(h => h.Type == HardwareType.Battery).SelectMany(h => h.Sensors).Where(s => s.Value != null).ToList();
        var rate = bat.Where(s => s.Type == SensorType.Power && s.Name.Contains("Discharge", StringComparison.OrdinalIgnoreCase))
                      .Select(s => s.Value).Sum();
        var remaining = bat.Where(s => s.Type == SensorType.Energy && s.Name.Contains("Remaining", StringComparison.OrdinalIgnoreCase))
                           .Select(s => s.Value).Sum();
        var level = bat.Where(s => s.Type == SensorType.Level && s.Name.Contains("Charge", StringComparison.OrdinalIgnoreCase))
                       .Select(s => s.Value).Max();

        return new LiveSnapshot(cpuTemp, cpuPower, cpuClock, cpuLoad, gpuTemp, gpuPower, gpuClock, gpuLoad,
            rate > 0 ? rate : null, remaining > 0 ? remaining : null, level);
    }
}
