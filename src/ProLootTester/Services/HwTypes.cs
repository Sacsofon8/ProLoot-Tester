namespace ProLootTester.Services;

// Собственные копии перечислений LibreHardwareMonitor: эта библиотека есть только в Windows,
// а на Linux и macOS программа не должна загружать её сборку.

public enum SensorType
{
    Voltage, Current, Power, Clock, Temperature, Load, Frequency, Fan, Flow, Control, Level, Factor,
    Data, SmallData, Throughput, TimeSpan, Timing, Energy, Noise, Conductivity, Humidity,
}

public enum HardwareType
{
    Motherboard, SuperIO, Cpu, Memory, GpuNvidia, GpuAmd, GpuIntel, Storage, Network, Cooler,
    EmbeddedController, Psu, Battery,
    /// <summary>Встроенная видеокарта Apple Silicon (только macOS).</summary>
    GpuApple,
}
