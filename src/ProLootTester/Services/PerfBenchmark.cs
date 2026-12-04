using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ProLootTester.Services;

/// <summary>Один подтест процессора: работа фиксированного объёма и коэффициент для перевода в баллы.</summary>
public sealed record CpuTest(string Key, double PointsPerUnit, Func<CpuWorkspace, long> Unit);

public sealed record CpuResult(string Key, double SingleScore, double MultiScore);

public sealed record MemoryResult(double ReadGBs, double WriteGBs, double CopyGBs, double LatencyNs);

/// <summary>Данные одного потока теста (у каждого потока свои, чтобы не мешать друг другу).</summary>
public sealed class CpuWorkspace
{
    public readonly ulong[] Ints = new ulong[4096];        // 32 КБ — помещается в L1
    public readonly float[] VecA = new float[4096];
    public readonly float[] VecB = new float[4096];
    public readonly int[] SortSource = new int[65536];
    public readonly int[] SortWork = new int[65536];

    public CpuWorkspace(int seed)
    {
        var rnd = new Random(seed);
        for (int i = 0; i < Ints.Length; i++) Ints[i] = (ulong)rnd.NextInt64();
        for (int i = 0; i < VecA.Length; i++) { VecA[i] = (float)rnd.NextDouble(); VecB[i] = (float)rnd.NextDouble(); }
        for (int i = 0; i < SortSource.Length; i++) SortSource[i] = rnd.Next();
    }
}

/// <summary>
/// Тесты производительности процессора и памяти.
/// Баллы пропорциональны скорости; коэффициенты подобраны так, чтобы современное ядро
/// давало порядка 1000 баллов на подтест (будут откалиброваны по эталонной системе).
/// </summary>
public static class PerfBenchmark
{
    /// <summary>Версии методик: результаты сравнимы только при совпадении версии.</summary>
    public const string CpuMethodology = "cpu-1";
    public const string MemoryMethodology = "mem-2";

    public static volatile int Sink;

    public static readonly CpuTest[] CpuTests =
    [
        // Методика cpu-1. Эталон: AMD Ryzen 7 7800X3D (заводские настройки, DDR5-6400) = 1000 баллов
        // на каждый подтест в 1 потоке. Коэффициент = 1000 / (единиц в секунду у эталона).
        new("CpuInteger", 1000.0 / 535_000, w => IntegerUnit(w.Ints)),
        new("CpuFloat", 1000.0 / 519.3, _ => MandelbrotUnit()),
        new("CpuSimd", 1000.0 / 797_400, w => SimdUnit(w.VecA, w.VecB)),
        new("CpuSort", 1000.0 / 435.2, w => SortUnit(w.SortSource, w.SortWork)),
    ];

    // ---------- Рабочие нагрузки ----------

    /// <summary>Целочисленное хеширование 32 КБ в 4 независимых потока данных.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long IntegerUnit(ulong[] data)
    {
        ulong a = 0x9E3779B97F4A7C15, b = 0xC2B2AE3D27D4EB4F, c = 0x165667B19E3779F9, d = 0xD6E8FEB86659FD93;
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            a = BitOperations.RotateLeft((a ^ data[i]) * 0x100000001B3UL, 13) + (ulong)i;
            b = BitOperations.RotateLeft((b ^ data[i + 1]) * 0x100000001B3UL, 17) ^ (b >> 7);
            c = BitOperations.RotateLeft((c ^ data[i + 2]) * 0x100000001B3UL, 29) + (c << 3);
            d = BitOperations.RotateLeft((d ^ data[i + 3]) * 0x100000001B3UL, 31) - (d >> 11);
        }
        return (long)(a ^ b ^ c ^ d);
    }

    /// <summary>Фрактал Мандельброта 128×128, до 256 итераций — вычисления с плавающей точкой.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long MandelbrotUnit()
    {
        const int size = 128, maxIter = 256;
        long total = 0;
        for (int py = 0; py < size; py++)
        {
            var y0 = -1.2 + 2.4 * py / size;
            for (int px = 0; px < size; px++)
            {
                var x0 = -2.1 + 3.0 * px / size;
                double x = 0, y = 0;
                int iter = 0;
                while (iter < maxIter && x * x + y * y <= 4)
                {
                    var xt = x * x - y * y + x0;
                    y = 2 * x * y + y0;
                    x = xt;
                    iter++;
                }
                total += iter;
            }
        }
        return total;
    }

    /// <summary>Векторные вычисления (SSE/AVX/AVX-512 — сколько поддерживает процессор).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long SimdUnit(float[] a, float[] b)
    {
        var acc1 = Vector<float>.Zero;
        var acc2 = Vector<float>.Zero;
        var scale = new Vector<float>(1.0001f);
        var va = MemoryMarshal.Cast<float, Vector<float>>(a.AsSpan());
        var vb = MemoryMarshal.Cast<float, Vector<float>>(b.AsSpan());
        for (int pass = 0; pass < 4; pass++)
        {
            for (int i = 0; i + 1 < va.Length; i += 2)
            {
                acc1 = acc1 * scale + va[i] * vb[i];
                acc2 = acc2 * scale + va[i + 1] * vb[i + 1];
            }
        }
        return (long)Vector.Sum(acc1 + acc2);
    }

    /// <summary>Сортировка 65 536 чисел — ветвления и работа с кэшем.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long SortUnit(int[] source, int[] work)
    {
        source.AsSpan().CopyTo(work);
        Array.Sort(work);
        return work[work.Length / 2];
    }

    // ---------- Запуск процессорных тестов ----------

    /// <summary>Сколько единиц работы в секунду выполняют threads потоков за duration.</summary>
    public static double RunCpu(CpuTest test, int threads, TimeSpan duration, CancellationToken ct)
    {
        var workspaces = Enumerable.Range(0, threads).Select(i => new CpuWorkspace(1000 + i)).ToArray();
        var counts = new long[threads * 16]; // разносим счётчики по разным строкам кэша
        using var ready = new CountdownEvent(threads);
        using var go = new ManualResetEventSlim(false);
        long warmupEnd = 0, measureEnd = 0;

        var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
        {
            var w = workspaces[t];
            long sink = 0;
            ready.Signal();
            go.Wait();
            // Прогрев: JIT, частота процессора, кэши
            while (Stopwatch.GetTimestamp() < warmupEnd) sink += test.Unit(w);
            long n = 0;
            while (Stopwatch.GetTimestamp() < measureEnd && !ct.IsCancellationRequested)
            {
                sink += test.Unit(w);
                n++;
            }
            counts[t * 16] = n;
            Sink = (int)sink;
        })
        { IsBackground = true, Name = $"CPU bench {t}" }).ToList();

        foreach (var w in workers) w.Start();
        ready.Wait(ct);
        var start = Stopwatch.GetTimestamp();
        warmupEnd = start + Stopwatch.Frequency / 2;
        measureEnd = warmupEnd + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        go.Set();
        foreach (var w in workers) w.Join();
        ct.ThrowIfCancellationRequested();

        long total = 0;
        for (int t = 0; t < threads; t++) total += counts[t * 16];
        return total / duration.TotalSeconds;
    }

    // ---------- Память ----------

    /// <summary>Скорость чтения, записи и копирования всеми потоками; задержка случайного доступа.</summary>
    public static MemoryResult RunMemory(TimeSpan durationPerTest, Action<string> stage, CancellationToken ct)
    {
        // Массив должен быть намного больше кэша L3: у Ryzen X3D он 96–128 МБ, и при 256 МБ
        // заметная часть чтений попадала в кэш, а результат выходил выше физического предела памяти.
        // Берём 2 ГБ на массив (меньше при малом объёме ОЗУ): доля кэша падает до нескольких процентов,
        // а системе остаётся запас — иначе macOS начинает сжимать память и замер теряет смысл.
        var ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long bytes = ram >= 24L << 30 ? 2048L << 20 : ram >= 12L << 30 ? 1024L << 20 : 512L << 20;
        var threads = Environment.ProcessorCount;
        var data = GC.AllocateUninitializedArray<long>((int)(bytes / 8));
        var copy = GC.AllocateUninitializedArray<long>((int)(bytes / 8));
        // Несжимаемое заполнение: одинаковые страницы macOS сжимает, Windows и Linux — дедуплицируют нулевые
        static void Noise(Span<long> s, long seed)
        {
            ulong x = (ulong)seed * 0x9E3779B97F4A7C15UL + 1;
            for (int i = 0; i < s.Length; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; s[i] = (long)x; }
        }
        Parallel.For(0, threads, t => Noise(Slice(data, t, threads), t));
        Parallel.For(0, threads, t => Noise(Slice(copy, t, threads), t + threads));

        stage("MemRead");
        // Прогрев: первые проходы после выделения памяти медленнее (подкачка страниц, виртуальные машины)
        Bandwidth(threads, TimeSpan.FromMilliseconds(500), ct, t => ReadSum(Slice(data, t, threads)), bytes);
        var read = Bandwidth(threads, durationPerTest, ct, t => ReadSum(Slice(data, t, threads)), bytes);
        stage("MemWrite");
        var write = Bandwidth(threads, durationPerTest, ct, t => { Slice(data, t, threads).Fill(t); return 0; }, bytes);
        stage("MemCopy");
        var copyRate = Bandwidth(threads, durationPerTest, ct, t => { Slice(data, t, threads).CopyTo(Slice(copy, t, threads)); return 0; }, bytes);

        copy = null!;
        stage("MemLatency");
        var latency = Latency(data, ct);
        return new MemoryResult(read, write, copyRate, latency);
    }

    private static Span<long> Slice(long[] array, int index, int count)
    {
        var len = array.Length / count;
        var start = index * len;
        return array.AsSpan(start, index == count - 1 ? array.Length - start : len);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long ReadSum(Span<long> span)
    {
        var v = MemoryMarshal.Cast<long, Vector<long>>(span);
        Vector<long> a = default, b = default, c = default, d = default;
        int i = 0;
        for (; i + 3 < v.Length; i += 4)
        {
            a += v[i]; b += v[i + 1]; c += v[i + 2]; d += v[i + 3];
        }
        return Vector.Sum(a + b + c + d);
    }

    /// <summary>Гигабайт в секунду: сколько раз все потоки прошли весь массив за время теста.</summary>
    private static double Bandwidth(int threads, TimeSpan duration, CancellationToken ct, Func<int, long> pass, long bytes)
    {
        var passes = new long[threads * 16];
        var end = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        var start = Stopwatch.GetTimestamp();
        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t =>
        {
            long sink = 0, n = 0;
            while (Stopwatch.GetTimestamp() < end && !ct.IsCancellationRequested)
            {
                sink += pass(t);
                n++;
            }
            passes[t * 16] = n;
            Sink = (int)sink;
        });
        ct.ThrowIfCancellationRequested();
        var seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;

        // Каждый поток проходит свою долю массива; суммарные байты = доля × проходы.
        double total = 0;
        for (int t = 0; t < threads; t++) total += passes[t * 16] * (bytes / (double)threads);
        return total / seconds / 1e9;
    }

    /// <summary>Задержка памяти: цепочка случайных переходов по строкам кэша (pointer chasing).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static double Latency(long[] data, CancellationToken ct)
    {
        const int stride = 8; // 8 × 8 байт = 64 байта, одна строка кэша
        var lines = data.Length / stride;

        // Случайный цикл по всем строкам (алгоритм Саттоло)
        var order = new int[lines];
        for (int i = 0; i < lines; i++) order[i] = i;
        var rnd = new Random(42);
        for (int i = lines - 1; i > 0; i--)
        {
            var j = rnd.Next(i);
            (order[i], order[j]) = (order[j], order[i]);
        }
        for (int i = 0; i < lines; i++)
            data[order[i] * stride] = (long)order[(i + 1) % lines] * stride;
        ct.ThrowIfCancellationRequested();

        long index = 0;
        for (int i = 0; i < 1_000_000; i++) index = data[index]; // прогрев

        const int steps = 20_000_000;
        var start = Stopwatch.GetTimestamp();
        for (int i = 0; i < steps; i++) index = data[index];
        var elapsed = Stopwatch.GetTimestamp() - start;
        Sink = (int)index;
        return elapsed / (double)Stopwatch.Frequency / steps * 1e9;
    }
}
