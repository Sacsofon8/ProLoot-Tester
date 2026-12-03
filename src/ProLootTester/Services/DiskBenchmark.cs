using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProLootTester.Services;

public sealed record BenchTest(string Id, int BlockSize, int Queue, bool Random);

public sealed record BenchMeasure(double MBps, double Iops, double LatencyUs);

/// <summary>
/// Тест скорости диска в духе CrystalDiskMark: чтение и запись в обход кэша Windows
/// (FILE_FLAG_NO_BUFFERING + WRITE_THROUGH), очередь запросов через асинхронный ввод-вывод.
/// </summary>
public static class DiskBenchmark
{
    public static readonly BenchTest[] Tests =
    [
        new("SEQ1M Q8T1", 1 << 20, 8, false),
        new("SEQ1M Q1T1", 1 << 20, 1, false),
        new("RND4K Q32T1", 4096, 32, true),
        new("RND4K Q1T1", 4096, 1, true),
    ];

    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    private const FileOptions IoOptions = FileOptions.Asynchronous | FileOptions.WriteThrough | NoBuffering;

    public static string TempFolder(string root) => Path.Combine(root, "ProLootTesterTemp");

    /// <summary>
    /// Запустить все тесты. prepare(доля 0..1) — подготовка файла;
    /// result(индекс теста, запись?, замер) и running(индекс, запись?) вызываются из фонового потока.
    /// </summary>
    public static async Task RunAsync(
        string root, long fileSize, TimeSpan duration,
        Action<double> prepare, Action<int, bool> running, Action<int, bool, BenchMeasure> result,
        CancellationToken ct)
    {
        var dir = TempFolder(root);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "bench.tmp");
        try
        {
            await PrepareAsync(path, fileSize, prepare, ct);

            for (int i = 0; i < Tests.Length; i++)
            {
                running(i, false);
                result(i, false, await MeasureAsync(path, fileSize, Tests[i], write: false, duration, ct));
                await Task.Delay(700, ct);
            }
            for (int i = 0; i < Tests.Length; i++)
            {
                running(i, true);
                result(i, true, await MeasureAsync(path, fileSize, Tests[i], write: true, duration, ct));
                await Task.Delay(700, ct);
            }
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
            try { Directory.Delete(dir); } catch { /* ignore */ }
        }
    }

    /// <summary>Создать тестовый файл и заполнить его случайными данными (несжимаемыми).</summary>
    private static async Task PrepareAsync(string path, long size, Action<double> progress, CancellationToken ct)
    {
        const int chunk = 8 << 20;
        using var handle = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, IoOptions, size);
        using var buffer = new AlignedBuffer(chunk);
        System.Random.Shared.NextBytes(buffer.GetSpan());

        for (long offset = 0; offset < size; offset += chunk)
        {
            ct.ThrowIfCancellationRequested();
            var len = (int)Math.Min(chunk, size - offset);
            await RandomAccess.WriteAsync(handle, buffer.Memory[..len], offset, ct);
            progress((double)(offset + len) / size);
        }
    }

    private static async Task<BenchMeasure> MeasureAsync(string path, long size, BenchTest test, bool write, TimeSpan duration, CancellationToken ct)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, IoOptions);
        var buffers = Enumerable.Range(0, test.Queue).Select(_ => new AlignedBuffer(test.BlockSize)).ToArray();
        try
        {
            foreach (var b in buffers) System.Random.Shared.NextBytes(b.GetSpan());

            long blocks = size / test.BlockSize;
            long sequential = -1;
            long ops = 0;
            long latencyTicks = 0;
            var clock = Stopwatch.StartNew();

            async Task Worker(int index)
            {
                var rnd = new System.Random(index * 7919 + 17);
                var memory = buffers[index].Memory;
                while (clock.Elapsed < duration && !ct.IsCancellationRequested)
                {
                    var block = test.Random ? rnd.NextInt64(blocks) : Interlocked.Increment(ref sequential) % blocks;
                    var offset = block * test.BlockSize;
                    var t0 = Stopwatch.GetTimestamp();
                    if (write) await RandomAccess.WriteAsync(handle, memory, offset, ct);
                    else await RandomAccess.ReadAsync(handle, memory, offset, ct);
                    Interlocked.Add(ref latencyTicks, Stopwatch.GetTimestamp() - t0);
                    Interlocked.Increment(ref ops);
                }
            }

            await Task.WhenAll(Enumerable.Range(0, test.Queue).Select(Worker));
            ct.ThrowIfCancellationRequested();

            var seconds = clock.Elapsed.TotalSeconds;
            var mbps = ops * (double)test.BlockSize / 1_000_000 / seconds;
            var iops = ops / seconds;
            var latencyUs = ops > 0 ? latencyTicks / (double)ops / Stopwatch.Frequency * 1_000_000 : 0;
            return new BenchMeasure(mbps, iops, latencyUs);
        }
        finally
        {
            foreach (var b in buffers) ((IDisposable)b).Dispose();
        }
    }

    /// <summary>Буфер, выровненный по 4096 байт — обязательное условие для FILE_FLAG_NO_BUFFERING.</summary>
    private sealed unsafe class AlignedBuffer : MemoryManager<byte>
    {
        private readonly byte* _ptr;
        private readonly int _length;
        private bool _disposed;

        public AlignedBuffer(int length)
        {
            _length = length;
            _ptr = (byte*)NativeMemory.AlignedAlloc((nuint)length, 4096);
        }

        public override Span<byte> GetSpan() => new(_ptr, _length);

        public override MemoryHandle Pin(int elementIndex = 0) => new(_ptr + elementIndex);

        public override void Unpin() { }

        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            NativeMemory.AlignedFree(_ptr);
        }
    }
}
