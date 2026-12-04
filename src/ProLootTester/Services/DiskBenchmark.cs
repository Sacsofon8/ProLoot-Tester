using System.Buffers;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ProLootTester.Services;

public sealed record BenchTest(string Id, int BlockSize, int Queue, int Threads, bool Random);

public sealed record BenchMeasure(double MBps, double Iops, double LatencyUs);

/// <summary>
/// Тест скорости диска в духе CrystalDiskMark: чтение и запись в обход кэша Windows
/// (FILE_FLAG_NO_BUFFERING + WRITE_THROUGH), очередь запросов через асинхронный ввод-вывод.
/// </summary>
public static class DiskBenchmark
{
    /// <summary>Версия методики теста накопителей.</summary>
    public const string Methodology = "disk-1";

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

    public static string TempFolder(string root) => Path.Combine(WorkRoot(root), "ProLootTesterTemp");

    /// <summary>
    /// Куда писать тестовый файл. В Windows — корень выбранного раздела. В macOS и Linux корень
    /// системного раздела закрыт для записи, поэтому для «/» берётся домашняя папка (тот же накопитель).
    /// </summary>
    public static string WorkRoot(string mount) =>
        OperatingSystem.IsWindows() || mount != "/" ? mount : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // ---------- macOS и Linux: чтение и запись в обход кэша ОС ----------

    // open и fcntl — функции с переменным числом аргументов. На Apple arm64 такие аргументы передаются
    // через стек, а не регистры, поэтому: open вызываем без третьего аргумента (файл создаёт .NET),
    // а у fcntl шесть фиктивных аргументов занимают регистры x2–x7 и настоящий попадает в стек.
    [DllImport("libc", SetLastError = true, EntryPoint = "open")]
    private static extern int PosixOpen(string path, int flags);

    [DllImport("libc", SetLastError = true, EntryPoint = "fcntl")]
    private static extern int Fcntl(int fd, int cmd, int arg);

    [DllImport("libc", SetLastError = true, EntryPoint = "fcntl")]
    private static extern int FcntlVarArgArm64(int fd, int cmd, long r2, long r3, long r4, long r5, long r6, long r7, long arg);

    private static int SetNoCache(int fd) =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? FcntlVarArgArm64(fd, 48, 0, 0, 0, 0, 0, 0, 1)
            : Fcntl(fd, 48, 1);

    /// <summary>
    /// Открыть файл без кэша: в macOS — F_NOCACHE, в Linux — O_DIRECT (буферы и смещения выровнены по 4 КиБ).
    /// </summary>
    private static SafeFileHandle OpenDirect(string path, bool create)
    {
        const int ORdwr = 2;
        int flags = ORdwr;
        if (create) File.Create(path).Dispose();
        if (OperatingSystem.IsLinux())
            flags |= RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? 0x10000 : 0x4000; // O_DIRECT
        var fd = PosixOpen(path, flags);
        if (fd < 0) throw new IOException($"open: errno {Marshal.GetLastPInvokeError()}");
        if (OperatingSystem.IsMacOS() && SetNoCache(fd) == -1) // F_NOCACHE
        {
            var err = Marshal.GetLastPInvokeError();
            new SafeFileHandle(fd, true).Dispose();
            throw new IOException($"F_NOCACHE: errno {err}");
        }
        return new SafeFileHandle(fd, true);
    }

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
        using var handle = OperatingSystem.IsWindows()
            ? File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, IoOptions, size)
            : OpenDirect(path, create: true);
        using var buffer = new AlignedBuffer(chunk);
        System.Random.Shared.NextBytes(buffer.GetSpan());

        for (long offset = 0; offset < size; offset += chunk)
        {
            ct.ThrowIfCancellationRequested();
            var len = (int)Math.Min(chunk, size - offset);
            if (OperatingSystem.IsWindows()) await RandomAccess.WriteAsync(handle, buffer.Memory[..len], offset, ct);
            else RandomAccess.Write(handle, buffer.GetSpan()[..len], offset);
            progress((double)(offset + len) / size);
        }
    }

    /// <summary>
    /// Замер одного режима. Как в DiskSpd/CrystalDiskMark: «T» — число потоков, и каждый поток
    /// держит «Q» запросов в очереди через собственный порт завершения Windows (IOCP):
    /// ReadFile/WriteFile с OVERLAPPED и GetQueuedCompletionStatus в том же потоке.
    /// При Q1 используется синхронный ввод-вывод — минимальные накладные расходы на операцию.
    /// </summary>
    private static async Task<BenchMeasure> MeasureAsync(string path, long size, BenchTest test, bool write, TimeSpan duration, CancellationToken ct)
    {
        // В macOS и Linux нет IOCP: очередь глубиной Q держат Q потоков с синхронным pread/pwrite
        // на одном файле без кэша (как fio с ioengine=psync и numjobs=Q).
        var posix = !OperatingSystem.IsWindows();
        var useAsync = test.Queue > 1 && !posix;
        using var handle = useAsync
            ? null
            : posix ? OpenDirect(path, create: false)
            : File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, FileOptions.WriteThrough | NoBuffering);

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
            var buffers = Enumerable.Range(0, posix ? 1 : test.Queue).Select(_ => new AlignedBuffer(test.BlockSize)).ToArray();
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
                        if (write) RandomAccess.Write(handle!, span, offset);
                        else RandomAccess.Read(handle!, span, offset);
                        localLatency += Stopwatch.GetTimestamp() - t0;
                        localOps++;
                    }
                    Interlocked.Add(ref ops, localOps);
                    Interlocked.Add(ref latencyTicks, localLatency);
                    return;
                }

                var seed = threadIndex * 7919 + 17;
                var rndQ = new System.Random(seed);
                var (threadOps, threadLatency) = IocpLoop(path, buffers, test.BlockSize, write, () => NextOffset(rndQ), TimeLeft);
                Interlocked.Add(ref ops, threadOps);
                Interlocked.Add(ref latencyTicks, threadLatency);
            }
            finally
            {
                foreach (var b in buffers) ((IDisposable)b).Dispose();
            }
        }

        // Q32T16 = 512 запросов; больше 128 потоков ничего не добавляет, только накладные расходы.
        var threadCount = posix ? Math.Min(test.Threads * test.Queue, 128) : test.Threads;
        var threads = Enumerable.Range(0, threadCount).Select(i =>
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { ThreadBody(i); tcs.SetResult(); }
                catch (Exception ex) { tcs.SetException(ex); }
            }, 256 * 1024)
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

    // ---------- Прямой асинхронный ввод-вывод Windows (как в DiskSpd) ----------

    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x1 | 0x2;
    private const uint OpenExisting = 3;
    private const uint FlagOverlapped = 0x40000000, FlagNoBuffering = 0x20000000, FlagWriteThrough = 0x80000000;
    private const int ErrorIoPending = 997;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateIoCompletionPort(SafeFileHandle file, IntPtr existingPort, UIntPtr key, uint threads);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool ReadFile(SafeFileHandle file, byte* buffer, uint length, IntPtr read, NativeOverlapped* overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool WriteFile(SafeFileHandle file, byte* buffer, uint length, IntPtr written, NativeOverlapped* overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool GetQueuedCompletionStatus(IntPtr port, out uint bytes, out UIntPtr key,
        NativeOverlapped** overlapped, uint timeout);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Один поток держит buffers.Length запросов в очереди: отправляет все сразу, затем
    /// забирает завершения из своего IOCP и тут же отправляет следующий запрос в ту же ячейку.
    /// </summary>
    private static unsafe (long Ops, long LatencyTicks) IocpLoop(
        string path, AlignedBuffer[] buffers, int blockSize, bool write, Func<long> nextOffset, Func<bool> timeLeft)
    {
        using var file = CreateFileW(path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting,
            FlagOverlapped | FlagNoBuffering | FlagWriteThrough, IntPtr.Zero);
        if (file.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

        var port = CreateIoCompletionPort(file, IntPtr.Zero, UIntPtr.Zero, 1);
        if (port == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

        var queue = buffers.Length;
        var overlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)(sizeof(NativeOverlapped) * queue));
        var started = new long[queue];
        long ops = 0, latency = 0;
        int outstanding = 0;
        try
        {
            for (int slot = 0; slot < queue; slot++)
            {
                started[slot] = Stopwatch.GetTimestamp();
                Issue(file, overlapped + slot, buffers[slot].Pointer, (uint)blockSize, nextOffset(), write);
                outstanding++; // даже при мгновенном завершении результат придёт в порт
            }

            while (outstanding > 0)
            {
                NativeOverlapped* done;
                var ok = GetQueuedCompletionStatus(port, out _, out _, &done, 0xFFFFFFFF);
                if (done == null) throw new Win32Exception(Marshal.GetLastWin32Error());
                outstanding--;
                if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());

                var slot = (int)(done - overlapped);
                latency += Stopwatch.GetTimestamp() - started[slot];
                ops++;
                if (timeLeft())
                {
                    started[slot] = Stopwatch.GetTimestamp();
                    Issue(file, overlapped + slot, buffers[slot].Pointer, (uint)blockSize, nextOffset(), write);
                    outstanding++;
                }
            }
        }
        finally
        {
            // Если запросы ещё в полёте (после ошибки), дождёмся их, прежде чем освобождать память.
            while (outstanding > 0)
            {
                NativeOverlapped* done;
                GetQueuedCompletionStatus(port, out _, out _, &done, 5000);
                if (done == null) break;
                outstanding--;
            }
            CloseHandle(port);
            NativeMemory.Free(overlapped);
        }
        return (ops, latency);
    }

    private static unsafe void Issue(SafeFileHandle file, NativeOverlapped* ov, byte* buffer, uint length, long offset, bool write)
    {
        *ov = default;
        ov->OffsetLow = (int)(offset & 0xFFFFFFFF);
        ov->OffsetHigh = (int)(offset >> 32);
        var ok = write
            ? WriteFile(file, buffer, length, IntPtr.Zero, ov)
            : ReadFile(file, buffer, length, IntPtr.Zero, ov);
        if (ok) return;
        var error = Marshal.GetLastWin32Error();
        if (error != ErrorIoPending) throw new Win32Exception(error);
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

        public byte* Pointer => _ptr;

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
