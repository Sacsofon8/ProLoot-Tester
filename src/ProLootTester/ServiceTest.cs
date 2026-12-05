using System.Diagnostics;
using ProLootTester.Services;
using ProLootTester.Services.Platform;

namespace ProLootTester;

/// <summary>
/// Проверка служб без окна (для сборки): сведения о системе, датчики, тесты CPU, памяти,
/// видеокарты и накопителя, список звуковых устройств и камер. Каждая проверка — отдельно,
/// ошибка одной не останавливает остальные.
/// </summary>
internal static class ServiceTest
{
    private static void Step(string name, Func<string> action)
    {
        var sw = Stopwatch.StartNew();
        try { var r = action(); Console.WriteLine($"SVC {name}: OK ({sw.Elapsed.TotalSeconds:0.0} s) {r}"); }
        catch (Exception ex) { Console.WriteLine($"SVC {name}: FAIL {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
    }

    public static void Run()
    {
        Step("snapshot", () => { var j = SystemSnapshot.Collect(StorageService.Collect()).ToJsonString(); return j[..Math.Min(2500, j.Length)]; });
        Step("sections", () => string.Join("; ", SystemInfoService.Collect().Select(s => $"{s.TitleKey}:{s.Rows.Count}")));
        Step("disks", () => string.Join("; ", StorageService.Collect().Select(d => $"{d.Name} fw={d.Firmware} life={d.Life} w={d.DataWrittenGb:0} hours={d.PowerOnHours} t={d.LiveTemperature}")));
        Step("sensors", () =>
        {
            SensorService.Instance.OpenAsync().Wait();
            SensorService.Instance.Read();
            Thread.Sleep(1200);
            var data = SensorService.Instance.Read();
            var snap = LiveSnapshot.From(data);
            return $"{data.Count} hw, {data.Sum(h => h.Sensors.Count)} sensors | " +
                   string.Join(" | ", data.Select(h => $"{h.Type} {h.Name}: " + string.Join(", ", h.Sensors.Take(8).Select(s => $"{s.Name}={s.Value:0.#}")))) +
                   $" || live cpuT={snap.CpuTemp} cpuW={snap.CpuPower} cpuMHz={snap.CpuClock} gpuT={snap.GpuTemp} gpuW={snap.GpuPower} sysW={snap.SystemW}";
        });
        Step("cpu", () =>
        {
            var t = PerfBenchmark.CpuTests[0];
            return $"{t.Key} single={PerfBenchmark.RunCpu(t, 1, TimeSpan.FromSeconds(1), default) * t.PointsPerUnit:0}";
        });
        Step("memory", () =>
        {
            var m = PerfBenchmark.RunMemory(TimeSpan.FromSeconds(1), _ => { }, default);
            return $"read={m.ReadGBs:0.0} write={m.WriteGBs:0.0} copy={m.CopyGBs:0.0} lat={m.LatencyNs:0.0}";
        });
        if (Caps.GpuCompute)
            Step("gpu", () =>
            {
                var g = GpuBenchmark.Run(_ => { }, default);
                return $"{g.Adapter.Name} score={g.Score:0} " + string.Join(", ", g.Subtests.Select(s => $"{s.Id}={s.Value:0.##} {s.Unit}"));
            });
        if (Caps.GpuCompute)
            Step("gpu-stress", () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                long done = 0, errors = 0;
                GpuBenchmark.Stress(1, (_, d, e) => { done = d; errors = e; }, cts.Token);
                return $"dispatches={done} errors={errors}";
            });
        Step("disk", () =>
        {
            var lines = new List<string>();
            DiskBenchmark.RunAsync(Caps.SystemMount, 128L << 20, TimeSpan.FromSeconds(1), _ => { }, (_, _) => { },
                (i, w, m) => { lock (lines) lines.Add($"{DiskBenchmark.Tests[i].Id} {(w ? "W" : "R")}={m.MBps:0}MB/s"); }, default).Wait();
            return string.Join(", ", lines);
        });
        if (AudioEngine.Supported)
            Step("audio", () => $"out=[{string.Join("; ", AudioEngine.Devices(false).Select(d => d.Name))}] in=[{string.Join("; ", AudioEngine.Devices(true).Select(d => d.Name))}]");
        Step("sdl", () => Services.Input.Sdl.EnsureInit()
            ? $"init ok, joysticks={Services.Input.Sdl.SDL_NumJoysticks()}"
            : throw new Exception(Services.Input.Sdl.InitError));
        if (OperatingSystem.IsMacOS())
        {
            Step("camera", () => string.Join("; ", Services.Platform.Mac.MacCamera.List().Select(c => $"{c.Name} ({c.Modes.Count} modes)")));
            Step("smart", () => Services.Platform.Mac.NvmeSmart.Read()?.ToString() ?? "null");
            Step("battery", () => BatteryService.Read().ToString());
        }
        Console.WriteLine("SVC DONE");
    }
}
