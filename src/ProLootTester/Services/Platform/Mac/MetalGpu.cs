using System.Runtime.InteropServices;
using static ProLootTester.Services.Platform.Mac.ObjC;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>Видеокарта через Metal: компиляция ядер, буферы, отправка работы.</summary>
internal sealed class MetalGpu : IDisposable
{
    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern IntPtr MTLCreateSystemDefaultDevice();

    public const nuint StorageShared = 0, StoragePrivate = 0x20;

    public readonly IntPtr Device;
    private readonly IntPtr _queue;
    public readonly GpuAdapterInfo Info;
    public readonly bool Unified;
    private readonly List<IntPtr> _owned = [];

    public MetalGpu()
    {
        Device = MTLCreateSystemDefaultDevice();
        if (Device == IntPtr.Zero) throw new InvalidOperationException("Metal is not available");
        _queue = Msg(Device, Sel("newCommandQueue"));
        var name = ToStr(Msg(Device, Sel("name")))?.Trim() ?? "Apple GPU";
        Unified = MsgB(Device, Sel("hasUnifiedMemory")) != 0;
        var memory = (ulong)MsgU(Device, Sel("recommendedMaxWorkingSetSize"));
        var cores = MacInfo.GpuCores();
        // Число ядер GPU отличает, например, M3 Pro 14 и 18 ядер — для сравнения на сайте это разные видеокарты.
        Info = new GpuAdapterInfo(cores > 0 && Unified ? $"{name} ({cores}-core GPU)" : name, Unified ? 0x106Bu : 0u, memory);
    }

    /// <summary>Скомпилировать ядро «k» из исходника на Metal Shading Language.</summary>
    public IntPtr Pipeline(string source)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var options = New("MTLCompileOptions");
            IntPtr error = IntPtr.Zero;
            IntPtr lib;
            unsafe { lib = Msg(Device, Sel("newLibraryWithSource:options:error:"), Str(source), options, (IntPtr)(&error)); }
            Release(options);
            if (lib == IntPtr.Zero) throw new InvalidOperationException("Metal compile: " + ErrorText(error));
            var fn = Msg(lib, Sel("newFunctionWithName:"), Str("k"));
            IntPtr pso;
            error = IntPtr.Zero;
            unsafe { pso = Msg(Device, Sel("newComputePipelineStateWithFunction:error:"), fn, (IntPtr)(&error)); }
            Release(fn);
            Release(lib);
            if (pso == IntPtr.Zero) throw new InvalidOperationException("Metal pipeline: " + ErrorText(error));
            _owned.Add(pso);
            return pso;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    /// <summary>Буфер; null — память закончилась.</summary>
    public IntPtr? TryBuffer(ulong bytes, nuint storage)
    {
        var b = Msg(Device, Sel("newBufferWithLength:options:"), (nuint)bytes, storage);
        if (b == IntPtr.Zero) return null;
        _owned.Add(b);
        return b;
    }

    public IntPtr Buffer(ulong bytes, nuint storage = StorageShared) =>
        TryBuffer(bytes, storage) ?? throw new OutOfMemoryException($"Metal buffer {bytes >> 20} MiB");

    public void Free(IntPtr obj)
    {
        if (_owned.Remove(obj)) Release(obj);
    }

    public static IntPtr Contents(IntPtr buffer) => Msg(buffer, Sel("contents"));

    /// <summary>Одна отправка работы: набор вызовов ядер в одном командном буфере, ожидание окончания.</summary>
    public void Submit(Action<Encoder> encode)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var cb = Msg(_queue, Sel("commandBuffer"));
            var enc = Msg(cb, Sel("computeCommandEncoder"));
            encode(new Encoder(enc));
            Msg(enc, Sel("endEncoding"));
            Msg(cb, Sel("commit"));
            Msg(cb, Sel("waitUntilCompleted"));
            if (MsgI(cb, Sel("status")) == 5) // MTLCommandBufferStatusError
                throw new InvalidOperationException("Metal: " + ErrorText(Msg(cb, Sel("error"))));
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    public readonly struct Encoder(IntPtr enc)
    {
        public void Dispatch(IntPtr pipeline, ReadOnlySpan<IntPtr> buffers, MtlSize groups, MtlSize threadsPerGroup)
        {
            Msg(enc, Sel("setComputePipelineState:"), pipeline);
            for (int i = 0; i < buffers.Length; i++)
                Msg(enc, Sel("setBuffer:offset:atIndex:"), buffers[i], (nuint)0, (nuint)i);
            Msg(enc, Sel("dispatchThreadgroups:threadsPerThreadgroup:"), groups, threadsPerGroup);
        }
    }

    public void Dispose()
    {
        foreach (var o in _owned) Release(o);
        _owned.Clear();
        Release(_queue);
        Release(Device);
    }
}
