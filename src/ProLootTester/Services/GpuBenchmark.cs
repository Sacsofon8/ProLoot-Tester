using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using D3DMapFlags = Vortice.Direct3D11.MapFlags;

namespace ProLootTester.Services;

public sealed record GpuAdapterInfo(string Name, uint VendorId, ulong DedicatedBytes);

public sealed record GpuSubtestResult(string Id, double Value, string Unit, double Score);

public sealed record GpuResult(GpuAdapterInfo Adapter, List<GpuSubtestResult> Subtests, double Score);

public sealed record VramTestResult(string AdapterName, long TestedMb, long Errors, int Passes)
{
    public bool Passed => Errors == 0;
}

/// <summary>
/// Тест видеокарты через вычислительные шейдеры Direct3D 11 (методика gpu-1).
/// Работает вне экрана, поэтому не зависит от монитора и вертикальной синхронизации.
/// Каждый подтест: 0,5 с прогрева и 3 с замера; одна отправка работы — не дольше десятков мс,
/// чтобы Windows не сочла драйвер зависшим (TDR).
/// </summary>
public static class GpuBenchmark
{
    public const string Methodology = "gpu-1";

    // Методика gpu-1. Эталон: NVIDIA GeForce RTX 5070 Ti = 1000 баллов на подтест
    // (откалибровано по прогону эталонной карты в ProLoot Tester 0.8.0).
    private static readonly (string Id, string Unit, double Reference)[] Subtests =
    [
        ("fp32", "TFLOPS", 48.97),
        ("int32", "TIOPS", 27.20),
        ("memory", "GB/s", 753.0),
        ("mandelbrot", "Mpix/s", 13881.0),
    ];

    internal static readonly TimeSpan Duration = TimeSpan.FromSeconds(3);

    // ---------- Выбор видеокарты ----------

    /// <summary>Самая мощная аппаратная видеокарта: с наибольшей выделенной памятью.</summary>
    internal static IDXGIAdapter1 PickAdapter(out GpuAdapterInfo info)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? best = null;
        info = new GpuAdapterInfo("", 0, 0);
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            var desc = adapter.Description1;
            var software = (desc.Flags & AdapterFlags.Software) != 0 || desc.VendorId == 0x1414; // Microsoft Basic Render
            if (!software && (best == null || (ulong)desc.DedicatedVideoMemory > info.DedicatedBytes))
            {
                best?.Dispose();
                best = adapter;
                info = new GpuAdapterInfo(desc.Description.Trim(), desc.VendorId, (ulong)desc.DedicatedVideoMemory);
            }
            else
            {
                adapter.Dispose();
            }
        }
        return best ?? throw new InvalidOperationException("No hardware GPU adapter found");
    }

    private sealed class Gpu : IDisposable
    {
        public readonly ID3D11Device Device;
        public readonly ID3D11DeviceContext Context;
        public readonly GpuAdapterInfo Info;

        // Синхронизация: крошечный шейдер + чтение 4 байт (Map ждёт окончания всей работы).
        private readonly ID3D11ComputeShader _syncShader;
        private readonly ID3D11Buffer _syncBuffer;
        private readonly ID3D11UnorderedAccessView _syncView;
        private readonly ID3D11Buffer _syncStaging;

        public Gpu()
        {
            using var adapter = PickAdapter(out Info);
            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None,
                [FeatureLevel.Level_11_0], out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
            Device = device;
            Context = context;

            _syncShader = Compile("""
                RWStructuredBuffer<uint> Sync : register(u0);
                [numthreads(1, 1, 1)]
                void main() { Sync[0] = Sync[0] + 1; }
                """);
            _syncBuffer = CreateUavBuffer(4, 4);
            _syncView = Device.CreateUnorderedAccessView(_syncBuffer);
            _syncStaging = CreateStaging(4);
        }

        public ID3D11ComputeShader Compile(string source)
        {
            var bytecode = Compiler.Compile(source, "main", "bench.hlsl", "cs_5_0", ShaderFlags.OptimizationLevel3);
            return Device.CreateComputeShader(bytecode.Span);
        }

        public ID3D11Buffer CreateUavBuffer(uint bytes, uint stride) =>
            Device.CreateBuffer(new BufferDescription(bytes, BindFlags.UnorderedAccess, ResourceUsage.Default,
                CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, stride));

        public ID3D11Buffer CreateStaging(uint bytes) =>
            Device.CreateBuffer(new BufferDescription(bytes, BindFlags.None, ResourceUsage.Staging,
                CpuAccessFlags.Read, ResourceOptionFlags.None, 0));

        /// <summary>Дождаться выполнения всей отправленной работы.</summary>
        public void Wait()
        {
            Context.CSSetShader(_syncShader);
            Context.CSSetUnorderedAccessView(0, _syncView);
            Context.Dispatch(1, 1, 1);
            Context.CopyResource(_syncStaging, _syncBuffer);
            Context.Map(_syncStaging, 0, MapMode.Read, D3DMapFlags.None);
            Context.Unmap(_syncStaging, 0);
        }

        public uint ReadUInt(ID3D11Buffer buffer, ID3D11Buffer staging)
        {
            Context.CopyResource(staging, buffer);
            var mapped = Context.Map(staging, 0, MapMode.Read, D3DMapFlags.None);
            var value = (uint)Marshal.ReadInt32(mapped.DataPointer);
            Context.Unmap(staging, 0);
            return value;
        }

        public void Dispose()
        {
            _syncStaging.Dispose();
            _syncView.Dispose();
            _syncBuffer.Dispose();
            _syncShader.Dispose();
            Context.ClearState();
            Context.Dispose();
            Device.Dispose();
        }
    }

    /// <summary>
    /// Прогнать работу: dispatch() отправляет одну порцию; пакеты подбираются по ~100 мс,
    /// время меряется от отправки пакета до окончания его выполнения.
    /// Возвращает порций в секунду.
    /// </summary>
    private static double Measure(Gpu gpu, Action dispatch, CancellationToken ct)
    {
        // Прогрев и подбор размера пакета
        int batch = 1;
        var warm = Stopwatch.StartNew();
        while (warm.Elapsed.TotalSeconds < 0.5)
        {
            var t = Stopwatch.StartNew();
            for (int i = 0; i < batch; i++) dispatch();
            gpu.Wait();
            if (t.Elapsed.TotalMilliseconds < 50 && batch < 1 << 16) batch *= 2;
            ct.ThrowIfCancellationRequested();
        }

        long done = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Duration)
        {
            for (int i = 0; i < batch; i++) dispatch();
            gpu.Wait();
            done += batch;
            ct.ThrowIfCancellationRequested();
        }
        return done / clock.Elapsed.TotalSeconds;
    }

    // ---------- Подтесты ----------

    internal const uint Groups = 2048;
    internal const uint Threads = Groups * 256;
    internal const uint FpIter = 2048;
    internal const uint IntIter = 2048;
    internal const uint MandelSize = 1024;

    /// <summary>Тест видеокарты: Direct3D 11 в Windows, Metal в macOS (те же ядра и подсчёт).</summary>
    public static GpuResult Run(Action<string> stage, CancellationToken ct) =>
        OperatingSystem.IsMacOS() ? MetalBenchmark.Run(stage, ct) : RunD3D(stage, ct);

    public static void Stress(double duty, Action<string, long, long> report, CancellationToken ct)
    {
        if (OperatingSystem.IsMacOS()) MetalBenchmark.Stress(duty, report, ct);
        else StressD3D(duty, report, ct);
    }

    public static VramTestResult TestVram(Action<double> progress, CancellationToken ct) =>
        OperatingSystem.IsMacOS() ? MetalBenchmark.TestVram(progress, ct) : TestVramD3D(progress, ct);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static GpuResult RunD3D(Action<string> stage, CancellationToken ct)
    {
        using var gpu = new Gpu();
        var results = new List<GpuSubtestResult>();

        // Результаты пишутся в буфер, чтобы компилятор не выбросил вычисления.
        using var outBuf = gpu.CreateUavBuffer(Threads * 4, 4);
        using var outView = gpu.Device.CreateUnorderedAccessView(outBuf);

        // 1. FP32: 8 независимых цепочек умножения-сложения на поток
        stage("fp32");
        using (var fp = gpu.Compile($$"""
            RWStructuredBuffer<float> Out : register(u0);
            [numthreads(256, 1, 1)]
            void main(uint3 id : SV_DispatchThreadID)
            {
                float x0 = id.x * 1.0e-7f, x1 = x0 + 0.1f, x2 = x0 + 0.2f, x3 = x0 + 0.3f;
                float x4 = x0 + 0.4f, x5 = x0 + 0.5f, x6 = x0 + 0.6f, x7 = x0 + 0.7f;
                const float a = 0.9999f, b = 0.0001f;
                [loop] for (uint i = 0; i < {{FpIter}}; i++)
                {
                    x0 = mad(x0, a, b); x1 = mad(x1, a, b); x2 = mad(x2, a, b); x3 = mad(x3, a, b);
                    x4 = mad(x4, a, b); x5 = mad(x5, a, b); x6 = mad(x6, a, b); x7 = mad(x7, a, b);
                }
                Out[id.x] = x0 + x1 + x2 + x3 + x4 + x5 + x6 + x7;
            }
            """))
        {
            var rate = Measure(gpu, () =>
            {
                gpu.Context.CSSetShader(fp);
                gpu.Context.CSSetUnorderedAccessView(0, outView);
                gpu.Context.Dispatch(Groups, 1, 1);
            }, ct);
            var tflops = rate * Threads * FpIter * 8 * 2 / 1e12;
            results.Add(Make("fp32", tflops));
        }

        // 2. INT32: 4 цепочки сдвигов, xor и умножений на поток
        stage("int32");
        using (var ip = gpu.Compile($$"""
            RWStructuredBuffer<uint> Out : register(u0);
            [numthreads(256, 1, 1)]
            void main(uint3 id : SV_DispatchThreadID)
            {
                uint h0 = id.x, h1 = id.x ^ 0x9E3779B9u, h2 = id.x * 7u + 1u, h3 = ~id.x;
                [loop] for (uint i = 0; i < {{IntIter}}; i++)
                {
                    h0 = (h0 ^ (h0 << 13)) * 0x5bd1e995u + i;
                    h1 = (h1 ^ (h1 >> 7)) * 0x27d4eb2du + i;
                    h2 = (h2 ^ (h2 << 17)) * 0x165667b1u + i;
                    h3 = (h3 ^ (h3 >> 5)) * 0x85ebca6bu + i;
                }
                Out[id.x] = h0 ^ h1 ^ h2 ^ h3;
            }
            """))
        {
            var rate = Measure(gpu, () =>
            {
                gpu.Context.CSSetShader(ip);
                gpu.Context.CSSetUnorderedAccessView(0, outView);
                gpu.Context.Dispatch(Groups, 1, 1);
            }, ct);
            var tiops = rate * Threads * IntIter * 4 * 4 / 1e12; // 4 цепочки × (сдвиг, xor, умножение, сложение)
            results.Add(Make("int32", tiops));
        }

        // 3. Пропускная способность видеопамяти: копирование большого буфера
        stage("memory");
        {
            // 2 × 256 МиБ — заметно больше кэша L2 любой видеокарты; для слабых — 2 × 64 МиБ
            uint bytes = gpu.Info.DedicatedBytes >= (2UL << 30) ? 256u << 20 : 64u << 20;
            uint count = bytes / 16;
            using var src = gpu.CreateUavBuffer(bytes, 16);
            using var dst = gpu.CreateUavBuffer(bytes, 16);
            using var srcView = gpu.Device.CreateUnorderedAccessView(src);
            using var dstView = gpu.Device.CreateUnorderedAccessView(dst);
            const uint memGroups = 8192;
            using var cp = gpu.Compile($$"""
                RWStructuredBuffer<uint4> Src : register(u0);
                RWStructuredBuffer<uint4> Dst : register(u1);
                [numthreads(256, 1, 1)]
                void main(uint3 id : SV_DispatchThreadID)
                {
                    [loop] for (uint i = id.x; i < {{count}}u; i += {{memGroups * 256}}u)
                        Dst[i] = Src[i] + uint4(1, 1, 1, 1);
                }
                """);
            var rate = Measure(gpu, () =>
            {
                gpu.Context.CSSetShader(cp);
                gpu.Context.CSSetUnorderedAccessView(0, srcView);
                gpu.Context.CSSetUnorderedAccessView(1, dstView);
                gpu.Context.Dispatch(memGroups, 1, 1);
            }, ct);
            var gbs = rate * bytes * 2.0 / 1e9; // чтение + запись
            results.Add(Make("memory", gbs));
            gpu.Context.ClearState();
        }

        // 4. «Тяжёлый шейдер»: фрактал Мандельброта 1024×1024 с ветвлениями
        stage("mandelbrot");
        {
            using var img = gpu.CreateUavBuffer(MandelSize * MandelSize * 4, 4);
            using var imgView = gpu.Device.CreateUnorderedAccessView(img);
            using var mb = gpu.Compile($$"""
                RWStructuredBuffer<uint> Out : register(u0);
                [numthreads(16, 16, 1)]
                void main(uint3 id : SV_DispatchThreadID)
                {
                    float2 c = float2(-2.1f + 3.0f * id.x / {{MandelSize}}.0f, -1.2f + 2.4f * id.y / {{MandelSize}}.0f);
                    float2 z = float2(0, 0);
                    uint n = 0;
                    [loop] while (n < 512u && dot(z, z) <= 4.0f)
                    {
                        z = float2(z.x * z.x - z.y * z.y, 2.0f * z.x * z.y) + c;
                        n++;
                    }
                    Out[id.y * {{MandelSize}}u + id.x] = n;
                }
                """);
            var rate = Measure(gpu, () =>
            {
                gpu.Context.CSSetShader(mb);
                gpu.Context.CSSetUnorderedAccessView(0, imgView);
                gpu.Context.Dispatch(MandelSize / 16, MandelSize / 16, 1);
            }, ct);
            var mpix = rate * MandelSize * MandelSize / 1e6;
            results.Add(Make("mandelbrot", mpix));
        }

        var score = Math.Exp(results.Average(r => Math.Log(Math.Max(r.Score, 0.001))));
        return new GpuResult(gpu.Info, results, score);
    }

    internal static GpuSubtestResult Make(string id, double value)
    {
        var def = Subtests.First(s => s.Id == id);
        return new GpuSubtestResult(id, value, def.Unit, value / def.Reference * 1000);
    }

    // ---------- Стресс-тест ----------

    /// <summary>
    /// Длительная нагрузка на видеокарту: тяжёлый вычислительный шейдер, результат которого
    /// каждые 2 секунды сверяется с первым прогоном (несовпадения — вычислительные ошибки).
    /// duty &lt; 1 — частичная нагрузка (для теста батареи).
    /// report(имя видеокарты, отправок, ошибок) вызывается примерно раз в секунду.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void StressD3D(double duty, Action<string, long, long> report, CancellationToken ct)
    {
        using var gpu = new Gpu();
        const uint groups = 4096;
        const uint threads = groups * 256;
        using var outBuf = gpu.CreateUavBuffer(threads * 4, 4);
        using var outView = gpu.Device.CreateUnorderedAccessView(outBuf);
        using var staging = gpu.CreateStaging(threads * 4);
        using var shader = gpu.Compile("""
            RWStructuredBuffer<float> Out : register(u0);
            [numthreads(256, 1, 1)]
            void main(uint3 id : SV_DispatchThreadID)
            {
                float x0 = (id.x & 1023) * 1.0e-4f, x1 = x0 + 0.11f, x2 = x0 + 0.23f, x3 = x0 + 0.37f;
                float x4 = x0 + 0.41f, x5 = x0 + 0.53f, x6 = x0 + 0.67f, x7 = x0 + 0.79f;
                [loop] for (uint i = 0; i < 1024; i++)
                {
                    x0 = mad(x0, 0.9999f, 0.0001f); x1 = mad(x1, 0.9998f, 0.0002f);
                    x2 = mad(x2, 0.9997f, 0.0003f); x3 = mad(x3, 0.9996f, 0.0004f);
                    x4 = mad(x4, x0, 0.0001f) * 0.5f + 0.25f; x5 = mad(x5, x1, 0.0002f) * 0.5f + 0.25f;
                    x6 = sqrt(abs(x6 * x2) + 0.0001f); x7 = sqrt(abs(x7 * x3) + 0.0002f);
                }
                Out[id.x] = x0 + x1 + x2 + x3 + x4 + x5 + x6 + x7;
            }
            """);

        var count = (int)threads;
        float[]? reference = null;
        var current = new float[count];
        long done = 0, errors = 0;
        int batch = 1;
        var check = Stopwatch.StartNew();
        var tick = Stopwatch.StartNew();

        while (!ct.IsCancellationRequested)
        {
            var t = Stopwatch.StartNew();
            for (int i = 0; i < batch; i++)
            {
                gpu.Context.CSSetShader(shader);
                gpu.Context.CSSetUnorderedAccessView(0, outView);
                gpu.Context.Dispatch(groups, 1, 1);
            }
            gpu.Wait();
            done += batch;
            var ms = t.Elapsed.TotalMilliseconds;
            // Одна порция — 30–80 мс: видеокарта загружена, а Windows не считает драйвер зависшим
            if (ms < 30 && batch < 1 << 14) batch *= 2;
            else if (ms > 80 && batch > 1) batch /= 2;

            if (check.Elapsed.TotalSeconds >= 2)
            {
                check.Restart();
                gpu.Context.CopyResource(staging, outBuf);
                var mapped = gpu.Context.Map(staging, 0, MapMode.Read, D3DMapFlags.None);
                Marshal.Copy(mapped.DataPointer, current, 0, count);
                gpu.Context.Unmap(staging, 0);
                if (reference == null)
                {
                    reference = (float[])current.Clone();
                }
                else
                {
                    for (int i = 0; i < count; i++)
                        if (BitConverter.SingleToInt32Bits(current[i]) != BitConverter.SingleToInt32Bits(reference[i])) errors++;
                }
            }

            if (tick.Elapsed.TotalSeconds >= 1)
            {
                tick.Restart();
                report(gpu.Info.Name, done, errors);
            }

            if (duty < 0.999)
            {
                var rest = (int)Math.Round(ms * (1 - duty) / Math.Max(duty, 0.01));
                if (rest > 0) ct.WaitHandle.WaitOne(rest);
            }
        }
        report(gpu.Info.Name, done, errors);
    }

    // ---------- Проверка видеопамяти на ошибки ----------

    /// <summary>
    /// Заполняет до ~90 % видеопамяти блоками по 256 МиБ, записывает узоры и проверяет их.
    /// Ошибки считаются на видеокарте атомарным счётчиком.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static VramTestResult TestVramD3D(Action<double> progress, CancellationToken ct)
    {
        using var gpu = new Gpu();
        const uint chunkBytes = 256u << 20;
        const uint chunkCount = chunkBytes / 4;
        const uint groups = 4096;

        var target = gpu.Info.DedicatedBytes > (1UL << 30)
            ? (ulong)(gpu.Info.DedicatedBytes * 0.9) - (512UL << 20)
            : gpu.Info.DedicatedBytes / 2;
        var chunks = new List<(ID3D11Buffer Buffer, ID3D11UnorderedAccessView View)>();
        using var errBuf = gpu.CreateUavBuffer(4, 4);
        using var errView = gpu.Device.CreateUnorderedAccessView(errBuf);
        using var errStaging = gpu.CreateStaging(4);

        try
        {
            // Выделяем память блоками, пока не дойдём до цели или видеокарта не откажет
            while ((ulong)(chunks.Count + 1) * chunkBytes <= target)
            {
                try
                {
                    var b = gpu.CreateUavBuffer(chunkBytes, 4);
                    chunks.Add((b, gpu.Device.CreateUnorderedAccessView(b)));
                }
                catch { break; }
                ct.ThrowIfCancellationRequested();
            }
            if (chunks.Count == 0) throw new InvalidOperationException("Could not allocate video memory");

            // Узоры: зависящий от адреса, его инверсия, шахматки, псевдослучайный
            string[] patterns =
            [
                "(i * 2654435761u) ^ SEED",
                "~((i * 2654435761u) ^ SEED)",
                "0xAAAAAAAAu",
                "0x55555555u",
                "(i ^ (i >> 7) ^ (i << 11)) * 0x9E3779B9u + SEED",
            ];

            // Обнулить счётчик ошибок (содержимое нового буфера не гарантировано)
            using (var reset = gpu.Compile("""
                RWStructuredBuffer<uint> Err : register(u0);
                [numthreads(1, 1, 1)]
                void main() { Err[0] = 0; }
                """))
            {
                gpu.Context.CSSetShader(reset);
                gpu.Context.CSSetUnorderedAccessView(0, errView);
                gpu.Context.Dispatch(1, 1, 1);
                gpu.Wait();
            }

            long errors = 0;
            int step = 0, steps = patterns.Length * chunks.Count;
            for (int p = 0; p < patterns.Length; p++)
            {
                var seed = (uint)(0x1234567 * (p + 1));
                using var write = gpu.Compile(PatternShader(patterns[p], seed, chunkCount, groups, verify: false));
                using var verify = gpu.Compile(PatternShader(patterns[p], seed, chunkCount, groups, verify: true));

                for (int c = 0; c < chunks.Count; c++)
                {
                    var view = chunks[c].View;

                    gpu.Context.CSSetShader(write);
                    gpu.Context.CSSetUnorderedAccessView(0, view);
                    gpu.Context.Dispatch(groups, 1, 1);
                    gpu.Wait();

                    gpu.Context.CSSetShader(verify);
                    gpu.Context.CSSetUnorderedAccessView(0, view);
                    gpu.Context.CSSetUnorderedAccessView(1, errView);
                    gpu.Context.Dispatch(groups, 1, 1);
                    gpu.Wait();

                    progress(++step / (double)steps);
                    ct.ThrowIfCancellationRequested();
                }
                errors = gpu.ReadUInt(errBuf, errStaging);
            }

            return new VramTestResult(gpu.Info.Name, (long)chunks.Count * (chunkBytes >> 20), errors, patterns.Length);
        }
        finally
        {
            gpu.Context.ClearState();
            foreach (var (b, v) in chunks)
            {
                v.Dispose();
                b.Dispose();
            }
        }
    }

    internal static readonly string[] VramPatterns =
    [
        "(i * 2654435761u) ^ SEED",
        "~((i * 2654435761u) ^ SEED)",
        "0xAAAAAAAAu",
        "0x55555555u",
        "(i ^ (i >> 7) ^ (i << 11)) * 0x9E3779B9u + SEED",
    ];

    private static string PatternShader(string pattern, uint seed, uint count, uint groups, bool verify)
    {
        var body = verify
            ? "if (Buf[i] != PATTERN(i)) InterlockedAdd(Err[0], 1u);"
            : "Buf[i] = PATTERN(i);";
        return $$"""
            #define SEED {{seed}}u
            #define PATTERN(i) ({{pattern}})
            RWStructuredBuffer<uint> Buf : register(u0);
            {{(verify ? "RWStructuredBuffer<uint> Err : register(u1);" : "")}}
            [numthreads(256, 1, 1)]
            void main(uint3 id : SV_DispatchThreadID)
            {
                [loop] for (uint i = id.x; i < {{count}}u; i += {{groups * 256}}u)
                {
                    {{body}}
                }
            }
            """;
    }
}
