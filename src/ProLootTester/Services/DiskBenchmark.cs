using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProLootTester.Services;

public sealed record BenchTest(string Id, int BlockSize, int Queue, int Threads, bool Random);

public sealed record BenchMeasure(double MBps, double Iops, double LatencyUs);

/// <summary>
/// Тест скорости диска в духе CrystalDiskMark: чтение и запись в обход кэша Windows
/// (FILE_FLAG_NO_BUFFERING + WRITE_THROUGH), очередь запросов через асинхронный ввод-вывод.
/// </summary>
public static class DiskBenchmark
{
    public static readonly BenchTest[] Tests =
    [
        new("SEQ1M Q8T1", 1 << 20, 8, 1, false),
        new("SEQ1M Q1T1", 1 << 20, 1, 1, false),
        new("RND4K Q32T1", 4096, 32, 1, true),
        new("RND4K Q1T1", 4096, 1, 1, true),
        // Пиковая производительность (профиль «Peak» в CrystalDiskMark)
        new("RND4K Q32T16", 4096, 32, 16, true),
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

    /// <summary>
    /// Замер одного режима. Как в DiskSpd/CrystalDiskMark: «T» — число потоков, и каждый поток
    /// держит «Q» запросов в очереди. Все продолжения одного потока выполняются строго на нём
    /// (свой SynchronizationContext), поэтому T1 действительно однопоточный.
    /// При Q1 используется синхронный ввод-вывод — минимальные накладные расходы на операцию.
    /// </summary>
    private static async Task<BenchMeasure> MeasureAsync(string path, long size, BenchTest test, bool write, TimeSpan duration, CancellationToken ct)
    {
        var useAsync = test.Queue > 1;
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite,
            useAsync ? IoOptions : FileOptions.WriteThrough | NoBuffering);

        long blocks = size / test.BlockSize;
        long sequential = -1;
        long ops = 0;
        long latencyTicks = 0;
        var deadline = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        var start = Stopwatch.GetTimestamp();

        long NextOffset(System.Random rnd) =>
            (test.Random ? rnd.NextInt64(blocks) : Interlocked.Increment(ref sequential) % blocks) * test.BlockSize;

        bool TimeLeft() => Stopwatch.GetTimestamp() < deadline && !ct.IsCancellationRequested;

        void ThreadBody(int threadIndex)
        {
            var buffers = Enumerable.Range(0, test.Queue).Select(_ => new AlignedBuffer(test.BlockSize)).ToArray();
            try
            {
                foreach (var b in buffers) System.Random.Shared.NextBytes(b.GetSpan());

                if (!useAsync)
                {
                    // Q1: обычный синхронный ReadFile/WriteFile в цикле
                    var rnd = new System.Random(threadIndex * 7919 + 17);
                    var span = buffers[0].GetSpan();
                    long localOps = 0, localLatency = 0;
                    while (TimeLeft())
                    {
                        var offset = NextOffset(rnd);
                        var t0 = Stopwatch.GetTimestamp();
                        if (write) RandomAccess.Write(handle, span, offset);
                        else RandomAccess.Read(handle, span, offset);
                        localLatency += Stopwatch.GetTimestamp() - t0;
                        localOps++;
                    }
                    Interlocked.Add(ref ops, localOps);
                    Interlocked.Add(ref latencyTicks, localLatency);
                    return;
                }

                SingleThreadContext.Run(async () =>
                {
                    async Task Slot(int slot)
                    {
                        var rnd = new System.Random((threadIndex * 64 + slot) * 7919 + 17);
                        var memory = buffers[slot].Memory;
                        while (TimeLeft())
                        {
                            var offset = NextOffset(rnd);
                            var t0 = Stopwatch.GetTimestamp();
                            if (write) await RandomAccess.WriteAsync(handle, memory, offset);
                            else await RandomAccess.ReadAsync(handle, memory, offset);
                            // Мы снова в «своём» потоке — счётчики можно менять без блокировок,
                            // но потоков T несколько, поэтому общие суммы — через Interlocked.
                            Interlocked.Add(ref latencyTicks, Stopwatch.GetTimestamp() - t0);
                            Interlocked.Increment(ref ops);
                        }
                    }
                    await Task.WhenAll(Enumerable.Range(0, test.Queue).Select(Slot));
                });
            }
            finally
            {
                foreach (var b in buffers) ((IDisposable)b).Dispose();
            }
        }

        var threads = Enumerable.Range(0, test.Threads).Select(i =>
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { ThreadBody(i); tcs.SetResult(); }
                catch (Exception ex) { tcs.SetException(ex); }
            })
            { IsBackground = true, Name = $"Bench T{i}", Priority = ThreadPriority.AboveNormal };
            thread.Start();
            return tcs.Task;
        }).ToArray();

        await Task.WhenAll(threads);
        ct.ThrowIfCancellationRequested();

        var seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
        var mbps = ops * (double)test.BlockSize / 1_000_000 / seconds;
        var iops = ops / seconds;
        var latencyUs = ops > 0 ? latencyTicks / (double)ops / Stopwatch.Frequency * 1_000_000 : 0;
        return new BenchMeasure(mbps, iops, latencyUs);
    }

    /// <summary>Однопоточный SynchronizationContext: все продолжения await выполняются в текущем потоке.</summary>
    private sealed class SingleThreadContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

        public static void Run(Func<Task> body)
        {
            var previous = Current;
            var context = new SingleThreadContext();
            SetSynchronizationContext(context);
            try
            {
                var task = body();
                task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
                foreach (var (callback, state) in context._queue.GetConsumingEnumerable())
                    callback(state);
                task.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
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
