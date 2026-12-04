using System.Diagnostics;
using System.Runtime.InteropServices;
using ProLootTester.Services.Platform.Mac;
using static ProLootTester.Services.GpuBenchmark;

namespace ProLootTester.Services;

/// <summary>
/// Методика gpu-1 на Metal (macOS): те же четыре ядра, что и в Direct3D-версии, с тем же объёмом
/// работы и подсчётом операций, поэтому баллы сравнимы с результатами Windows.
/// </summary>
internal static class MetalBenchmark
{
    private const string Header = "#include <metal_stdlib>\nusing namespace metal;\n";

    private static MtlSize S(uint x, uint y = 1) => new(x, y, 1);

    /// <summary>Отправок в секунду: прогрев 0,5 с с подбором пакета (~50 мс), затем замер.</summary>
    private static double Measure(MetalGpu gpu, Action<MetalGpu.Encoder> one, CancellationToken ct)
    {
        int batch = 1;
        var warm = Stopwatch.StartNew();
        while (warm.Elapsed.TotalSeconds < 0.5)
        {
            var t = Stopwatch.StartNew();
            var n = batch;
            gpu.Submit(e => { for (int i = 0; i < n; i++) one(e); });
            if (t.Elapsed.TotalMilliseconds < 50 && batch < 1 << 16) batch *= 2;
            ct.ThrowIfCancellationRequested();
        }

        long done = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Duration)
        {
            var n = batch;
            gpu.Submit(e => { for (int i = 0; i < n; i++) one(e); });
            done += batch;
            ct.ThrowIfCancellationRequested();
        }
        return done / clock.Elapsed.TotalSeconds;
    }

    public static GpuResult Run(Action<string> stage, CancellationToken ct)
    {
        using var gpu = new MetalGpu();
        var results = new List<GpuSubtestResult>();
        var outBuf = gpu.Buffer(Threads * 4, MetalGpu.StoragePrivate);

        stage("fp32");
        {
            var k = gpu.Pipeline(Header + $$"""
                kernel void k(device float* Out [[buffer(0)]], uint id [[thread_position_in_grid]])
                {
                    float x0 = id * 1.0e-7f, x1 = x0 + 0.1f, x2 = x0 + 0.2f, x3 = x0 + 0.3f;
                    float x4 = x0 + 0.4f, x5 = x0 + 0.5f, x6 = x0 + 0.6f, x7 = x0 + 0.7f;
                    const float a = 0.9999f, b = 0.0001f;
                    for (uint i = 0; i < {{FpIter}}u; i++)
                    {
                        x0 = fma(x0, a, b); x1 = fma(x1, a, b); x2 = fma(x2, a, b); x3 = fma(x3, a, b);
                        x4 = fma(x4, a, b); x5 = fma(x5, a, b); x6 = fma(x6, a, b); x7 = fma(x7, a, b);
                    }
                    Out[id] = x0 + x1 + x2 + x3 + x4 + x5 + x6 + x7;
                }
                """);
            var rate = Measure(gpu, e => e.Dispatch(k, [outBuf], S(Groups), S(256)), ct);
            results.Add(Make("fp32", rate * Threads * FpIter * 8 * 2 / 1e12));
        }

        stage("int32");
        {
            var k = gpu.Pipeline(Header + $$"""
                kernel void k(device uint* Out [[buffer(0)]], uint id [[thread_position_in_grid]])
                {
                    uint h0 = id, h1 = id ^ 0x9E3779B9u, h2 = id * 7u + 1u, h3 = ~id;
                    for (uint i = 0; i < {{IntIter}}u; i++)
                    {
                        h0 = (h0 ^ (h0 << 13)) * 0x5bd1e995u + i;
                        h1 = (h1 ^ (h1 >> 7)) * 0x27d4eb2du + i;
                        h2 = (h2 ^ (h2 << 17)) * 0x165667b1u + i;
                        h3 = (h3 ^ (h3 >> 5)) * 0x85ebca6bu + i;
                    }
                    Out[id] = h0 ^ h1 ^ h2 ^ h3;
                }
                """);
            var rate = Measure(gpu, e => e.Dispatch(k, [outBuf], S(Groups), S(256)), ct);
            results.Add(Make("int32", rate * Threads * IntIter * 4 * 4 / 1e12));
        }

        stage("memory");
        {
            uint bytes = gpu.Info.DedicatedBytes >= (2UL << 30) ? 256u << 20 : 64u << 20;
            uint count = bytes / 16;
            const uint memGroups = 8192;
            var src = gpu.Buffer(bytes, MetalGpu.StoragePrivate);
            var dst = gpu.Buffer(bytes, MetalGpu.StoragePrivate);
            var k = gpu.Pipeline(Header + $$"""
                kernel void k(device uint4* Src [[buffer(0)]], device uint4* Dst [[buffer(1)]], uint id [[thread_position_in_grid]])
                {
                    for (uint i = id; i < {{count}}u; i += {{memGroups * 256}}u)
                        Dst[i] = Src[i] + uint4(1, 1, 1, 1);
                }
                """);
            var rate = Measure(gpu, e => e.Dispatch(k, [src, dst], S(memGroups), S(256)), ct);
            results.Add(Make("memory", rate * bytes * 2.0 / 1e9));
            gpu.Free(src);
            gpu.Free(dst);
        }

        stage("mandelbrot");
        {
            var img = gpu.Buffer(MandelSize * MandelSize * 4, MetalGpu.StoragePrivate);
            var k = gpu.Pipeline(Header + $$"""
                kernel void k(device uint* Out [[buffer(0)]], uint2 id [[thread_position_in_grid]])
                {
                    float2 c = float2(-2.1f + 3.0f * id.x / {{MandelSize}}.0f, -1.2f + 2.4f * id.y / {{MandelSize}}.0f);
                    float2 z = float2(0, 0);
                    uint n = 0;
                    while (n < 512u && dot(z, z) <= 4.0f)
                    {
                        z = float2(z.x * z.x - z.y * z.y, 2.0f * z.x * z.y) + c;
                        n++;
                    }
                    Out[id.y * {{MandelSize}}u + id.x] = n;
                }
                """);
            var rate = Measure(gpu, e => e.Dispatch(k, [img], S(MandelSize / 16, MandelSize / 16), S(16, 16)), ct);
            results.Add(Make("mandelbrot", rate * MandelSize * MandelSize / 1e6));
        }

        var score = Math.Exp(results.Average(r => Math.Log(Math.Max(r.Score, 0.001))));
        return new GpuResult(gpu.Info, results, score);
    }

    /// <summary>Длительная нагрузка с проверкой результата каждые 2 с (как в Direct3D-версии).</summary>
    public static void Stress(double duty, Action<string, long, long> report, CancellationToken ct)
    {
        using var gpu = new MetalGpu();
        const uint groups = 4096;
        const uint threads = groups * 256;
        var outBuf = gpu.Buffer(threads * 4, MetalGpu.StorageShared);
        var k = gpu.Pipeline(Header + """
            kernel void k(device float* Out [[buffer(0)]], uint id [[thread_position_in_grid]])
            {
                float x0 = (id & 1023) * 1.0e-4f, x1 = x0 + 0.11f, x2 = x0 + 0.23f, x3 = x0 + 0.37f;
                float x4 = x0 + 0.41f, x5 = x0 + 0.53f, x6 = x0 + 0.67f, x7 = x0 + 0.79f;
                for (uint i = 0; i < 1024u; i++)
                {
                    x0 = fma(x0, 0.9999f, 0.0001f); x1 = fma(x1, 0.9998f, 0.0002f);
                    x2 = fma(x2, 0.9997f, 0.0003f); x3 = fma(x3, 0.9996f, 0.0004f);
                    x4 = fma(x4, x0, 0.0001f) * 0.5f + 0.25f; x5 = fma(x5, x1, 0.0002f) * 0.5f + 0.25f;
                    x6 = sqrt(fabs(x6 * x2) + 0.0001f); x7 = sqrt(fabs(x7 * x3) + 0.0002f);
                }
                Out[id] = x0 + x1 + x2 + x3 + x4 + x5 + x6 + x7;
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
            var n = batch;
            gpu.Submit(e => { for (int i = 0; i < n; i++) e.Dispatch(k, [outBuf], S(groups), S(256)); });
            done += batch;
            var ms = t.Elapsed.TotalMilliseconds;
            if (ms < 30 && batch < 1 << 14) batch *= 2;
            else if (ms > 80 && batch > 1) batch /= 2;

            if (check.Elapsed.TotalSeconds >= 2)
            {
                check.Restart();
                Marshal.Copy(MetalGpu.Contents(outBuf), current, 0, count);
                if (reference == null) reference = (float[])current.Clone();
                else
                    for (int i = 0; i < count; i++)
                        if (BitConverter.SingleToInt32Bits(current[i]) != BitConverter.SingleToInt32Bits(reference[i])) errors++;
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

    /// <summary>
    /// Проверка памяти, доступной видеокарте. У Apple Silicon она общая с системой, поэтому берём
    /// не больше половины рабочего набора Metal и оставляем системе запас.
    /// </summary>
    public static VramTestResult TestVram(Action<double> progress, CancellationToken ct)
    {
        using var gpu = new MetalGpu();
        const uint chunkBytes = 256u << 20;
        const uint chunkCount = chunkBytes / 4;
        const uint groups = 4096;
        var working = gpu.Info.DedicatedBytes;
        ulong target = gpu.Unified
            ? Math.Min(working / 2, working > (6UL << 30) ? working - (4UL << 30) : working / 2)
            : (ulong)(working * 0.9) - (512UL << 20);

        var chunks = new List<IntPtr>();
        while ((ulong)(chunks.Count + 1) * chunkBytes <= target && gpu.TryBuffer(chunkBytes, MetalGpu.StoragePrivate) is IntPtr b)
        {
            chunks.Add(b);
            ct.ThrowIfCancellationRequested();
        }
        if (chunks.Count == 0) throw new InvalidOperationException("Could not allocate GPU memory");

        var err = gpu.Buffer(4, MetalGpu.StorageShared);
        Marshal.WriteInt32(MetalGpu.Contents(err), 0);

        var patterns = VramPatterns;
        int step = 0, steps = patterns.Length * chunks.Count;
        for (int p = 0; p < patterns.Length; p++)
        {
            var seed = (uint)(0x1234567 * (p + 1));
            var write = gpu.Pipeline(Pattern(patterns[p], seed, chunkCount, groups, verify: false));
            var verify = gpu.Pipeline(Pattern(patterns[p], seed, chunkCount, groups, verify: true));
            foreach (var c in chunks)
            {
                gpu.Submit(e => e.Dispatch(write, [c], S(groups), S(256)));
                gpu.Submit(e => e.Dispatch(verify, [c, err], S(groups), S(256)));
                progress(++step / (double)steps);
                ct.ThrowIfCancellationRequested();
            }
        }
        var errors = (uint)Marshal.ReadInt32(MetalGpu.Contents(err));
        return new VramTestResult(gpu.Info.Name, (long)chunks.Count * (chunkBytes >> 20), errors, patterns.Length);
    }

    private static string Pattern(string pattern, uint seed, uint count, uint groups, bool verify)
    {
        var body = verify
            ? "if (Buf[i] != PATTERN(i)) atomic_fetch_add_explicit(Err, 1u, memory_order_relaxed);"
            : "Buf[i] = PATTERN(i);";
        var errParam = verify ? ", device atomic_uint* Err [[buffer(1)]]" : "";
        return Header + $$"""
            #define SEED {{seed}}u
            #define PATTERN(i) ({{pattern}})
            kernel void k(device uint* Buf [[buffer(0)]]{{errParam}}, uint id [[thread_position_in_grid]])
            {
                for (uint i = id; i < {{count}}u; i += {{groups * 256}}u)
                {
                    {{body}}
                }
            }
            """;
    }
}
