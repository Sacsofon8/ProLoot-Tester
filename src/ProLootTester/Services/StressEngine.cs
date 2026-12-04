using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ProLootTester.Services;

/// <summary>
/// Нагрузка на процессор с проверкой результата: каждый поток снова и снова считает
/// одну и ту же задачу (векторные FMA-подобные вычисления + целочисленное хеширование)
/// и сверяет ответ с эталоном. Расхождение — признак нестабильности (разгон, перегрев, питание).
/// duty &lt; 1 — частичная нагрузка (для теста батареи): поток работает долю каждого интервала.
/// </summary>
public sealed class CpuStress
{
    private long _iterations;
    private long _errors;
    private readonly List<Thread> _threads = [];

    public long Iterations => Interlocked.Read(ref _iterations);
    public long Errors => Interlocked.Read(ref _errors);
    public int ThreadCount => _threads.Count;

    private sealed class Data
    {
        public readonly float[] A = new float[4096];
        public readonly float[] B = new float[4096];
        public readonly ulong[] Ints = new ulong[4096];

        public Data()
        {
            var rnd = new Random(20261204);
            for (int i = 0; i < A.Length; i++) { A[i] = (float)rnd.NextDouble(); B[i] = (float)(rnd.NextDouble() * 0.001); }
            for (int i = 0; i < Ints.Length; i++) Ints[i] = (ulong)rnd.NextInt64();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
    private static ulong Unit(Data d)
    {
        // Векторная часть (SSE/AVX/AVX-512): 8 независимых аккумуляторов загружают все конвейеры
        var va = MemoryMarshal.Cast<float, Vector<float>>(d.A.AsSpan());
        var vb = MemoryMarshal.Cast<float, Vector<float>>(d.B.AsSpan());
        var k = new Vector<float>(0.999f);
        Vector<float> a0 = default, a1 = default, a2 = default, a3 = default, a4 = default, a5 = default, a6 = default, a7 = default;
        for (int pass = 0; pass < 16; pass++)
        {
            for (int i = 0; i + 7 < va.Length; i += 8)
            {
                a0 = a0 * k + va[i] * vb[i];
                a1 = a1 * k + va[i + 1] * vb[i + 1];
                a2 = a2 * k + va[i + 2] * vb[i + 2];
                a3 = a3 * k + va[i + 3] * vb[i + 3];
                a4 = a4 * k + va[i + 4] * vb[i + 4];
                a5 = a5 * k + va[i + 5] * vb[i + 5];
                a6 = a6 * k + va[i + 6] * vb[i + 6];
                a7 = a7 * k + va[i + 7] * vb[i + 7];
            }
        }
        var sum = ((a0 + a1) + (a2 + a3)) + ((a4 + a5) + (a6 + a7));
        ulong h = 0;
        for (int i = 0; i < Vector<float>.Count; i++) h = h * 31 + BitConverter.SingleToUInt32Bits(sum[i]);

        // Целочисленная часть
        ulong x = 0x9E3779B97F4A7C15, y = 0xC2B2AE3D27D4EB4F;
        var ints = d.Ints;
        for (int pass = 0; pass < 4; pass++)
            for (int i = 0; i + 1 < ints.Length; i += 2)
            {
                x = BitOperations.RotateLeft((x ^ ints[i]) * 0x100000001B3UL, 13) + (ulong)i;
                y = BitOperations.RotateLeft((y ^ ints[i + 1]) * 0x100000001B3UL, 29) ^ (y >> 7);
            }
        return h ^ x ^ (y << 1);
    }

    /// <summary>Запустить threads потоков. Остановка — через ct.</summary>
    public void Start(int threads, double duty, CancellationToken ct)
    {
        var data = new Data();
        var expected = Unit(data);
        for (int t = 0; t < threads; t++)
        {
            var thread = new Thread(() =>
            {
                var local = new Data(); // свои данные у каждого потока, но те же значения
                var sw = new Stopwatch();
                while (!ct.IsCancellationRequested)
                {
                    sw.Restart();
                    // ~20 мс работы
                    while (sw.ElapsedTicks < Stopwatch.Frequency / 50 && !ct.IsCancellationRequested)
                    {
                        if (Unit(local) != expected) Interlocked.Increment(ref _errors);
                        Interlocked.Increment(ref _iterations);
                    }
                    if (duty < 0.999)
                    {
                        var work = sw.Elapsed.TotalMilliseconds;
                        var rest = (int)Math.Round(work * (1 - duty) / Math.Max(duty, 0.01));
                        if (rest > 0) ct.WaitHandle.WaitOne(rest);
                    }
                }
            })
            { IsBackground = true, Name = $"Stress CPU {t}", Priority = ThreadPriority.BelowNormal };
            _threads.Add(thread);
            thread.Start();
        }
    }

    public void Join()
    {
        foreach (var t in _threads) t.Join();
    }
}

/// <summary>
/// Проверка оперативной памяти под нагрузкой: заполняет большую часть свободной памяти
/// узорами, зависящими от адреса и номера прохода, и проверяет их всеми потоками.
/// </summary>
public sealed class MemoryStress
{
    private long _errors;
    private long _passes;
    private long _allocatedMb;
    private readonly List<Thread> _threads = [];

    public long Errors => Interlocked.Read(ref _errors);
    /// <summary>Проходов «запись + проверка» по всему объёму (сумма по потокам / число потоков).</summary>
    public double Passes => _threads.Count == 0 ? 0 : Interlocked.Read(ref _passes) / (double)_threads.Count;
    public long AllocatedMb => Interlocked.Read(ref _allocatedMb);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>Сколько памяти можно взять: свободная минус запас для системы.</summary>
    public static long PlanBytes(double share)
    {
        long avail = 2L << 30;
        if (OperatingSystem.IsWindows())
        {
            var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref s)) avail = (long)s.AvailPhys;
        }
        else if (OperatingSystem.IsLinux())
        {
            var m = System.Text.RegularExpressions.Regex.Match(Platform.Posix.Read("/proc/meminfo") ?? "", @"MemAvailable:\s*(\d+)\s*kB");
            if (m.Success) avail = long.Parse(m.Groups[1].Value) * 1024;
        }
        else if (OperatingSystem.IsMacOS() && Platform.Mac.MacSensors.AvailableBytes() is long macAvail)
        {
            avail = macAvail;
        }
        else if (Platform.Posix.MemoryTotalGb() is double total)
        {
            avail = (long)(total * 0.5 * 1073741824);
        }
        var bytes = (long)((avail - (1536L << 20)) * share);
        return Math.Max(256L << 20, bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Pattern(ulong index, ulong pass)
    {
        var z = index * 0x9E3779B97F4A7C15UL + pass * 0xD1B54A32D192ED03UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        // Чередуем случайные значения с инверсией: соседние ячейки получают противоположные биты
        return (pass & 1) == 0 ? z : ~z;
    }

    public void Start(long bytes, int threads, CancellationToken ct)
    {
        const int chunkLongs = 8 << 20; // 64 МиБ
        var chunks = new List<ulong[]>();
        try
        {
            long have = 0;
            while (have < bytes && !ct.IsCancellationRequested)
            {
                chunks.Add(GC.AllocateUninitializedArray<ulong>(chunkLongs));
                have += (long)chunkLongs * 8;
                Interlocked.Exchange(ref _allocatedMb, have >> 20);
            }
        }
        catch (OutOfMemoryException) { /* берём сколько дали */ }
        if (chunks.Count == 0) throw new OutOfMemoryException();

        threads = Math.Max(1, Math.Min(threads, chunks.Count));
        for (int t = 0; t < threads; t++)
        {
            var mine = chunks.Where((_, i) => i % threads == t).Select(c => (Array: c, Base: (ulong)chunks.IndexOf(c) * chunkLongs)).ToList();
            var thread = new Thread(() =>
            {
                ulong pass = 0;
                while (!ct.IsCancellationRequested)
                {
                    foreach (var (arr, baseIndex) in mine)
                    {
                        for (int i = 0; i < arr.Length; i++) arr[i] = Pattern(baseIndex + (ulong)i, pass);
                        if (ct.IsCancellationRequested) return;
                    }
                    foreach (var (arr, baseIndex) in mine)
                    {
                        long bad = 0;
                        for (int i = 0; i < arr.Length; i++)
                            if (arr[i] != Pattern(baseIndex + (ulong)i, pass)) bad++;
                        if (bad > 0) Interlocked.Add(ref _errors, bad);
                        if (ct.IsCancellationRequested) return;
                    }
                    pass++;
                    Interlocked.Increment(ref _passes);
                }
            })
            { IsBackground = true, Name = $"Stress RAM {t}", Priority = ThreadPriority.BelowNormal };
            _threads.Add(thread);
            thread.Start();
        }
    }

    public void Join()
    {
        foreach (var t in _threads) t.Join();
        _threads.Clear();
        GC.Collect();
    }
}
