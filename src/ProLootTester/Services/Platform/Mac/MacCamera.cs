using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static ProLootTester.Services.Platform.Mac.ObjC;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>
/// Камеры Mac через AVFoundation: список камер и режимов, захват кадров BGRA.
/// Разрешение на доступ к камере и микрофону macOS спрашивает один раз (тексты — в Info.plist).
/// </summary>
public static unsafe class MacCamera
{
    public sealed record Mode(int Width, int Height, double MaxFps, IntPtr Format)
    {
        public override string ToString() => $"{Width} × {Height} · {MaxFps:0} fps";
    }

    public sealed record Camera(string Name, string Id, IntPtr Device, List<Mode> Modes);

    private const string CoreMedia = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
    private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    [StructLayout(LayoutKind.Sequential)] private struct Dimensions { public int Width, Height; }

    [DllImport(CoreMedia)] private static extern Dimensions CMVideoFormatDescriptionGetDimensions(IntPtr desc);
    [DllImport(CoreMedia)] private static extern IntPtr CMSampleBufferGetImageBuffer(IntPtr sample);
    [DllImport(CoreVideo)] private static extern int CVPixelBufferLockBaseAddress(IntPtr pb, ulong flags);
    [DllImport(CoreVideo)] private static extern int CVPixelBufferUnlockBaseAddress(IntPtr pb, ulong flags);
    [DllImport(CoreVideo)] private static extern IntPtr CVPixelBufferGetBaseAddress(IntPtr pb);
    [DllImport(CoreVideo)] private static extern nuint CVPixelBufferGetWidth(IntPtr pb);
    [DllImport(CoreVideo)] private static extern nuint CVPixelBufferGetHeight(IntPtr pb);
    [DllImport(CoreVideo)] private static extern nuint CVPixelBufferGetBytesPerRow(IntPtr pb);
    [DllImport(LibSystem)] private static extern IntPtr dispatch_queue_create(string label, IntPtr attr);

    private static bool _loaded;

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        // Классы AVFoundation появляются после загрузки фреймворка
        NativeLibrary.Load("/System/Library/Frameworks/AVFoundation.framework/AVFoundation");
    }

    // ---------- Разрешения ----------

    /// <summary>0 — не спрашивали, 1 — запрещено политикой, 2 — запрещено пользователем, 3 — разрешено.</summary>
    public static int Authorization(bool audio)
    {
        Load();
        return (int)MsgI(Class("AVCaptureDevice"), Sel("authorizationStatusForMediaType:"), Str(audio ? "soun" : "vide"));
    }

    [StructLayout(LayoutKind.Sequential)] private struct BlockDescriptor { public nuint Reserved, Size; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral
    {
        public IntPtr Isa;
        public int Flags, Reserved;
        public IntPtr Invoke;
        public BlockDescriptor* Descriptor;
    }

    private static BlockLiteral* _accessBlock;
    private static TaskCompletionSource<bool>? _accessResult;

    [UnmanagedCallersOnly]
    private static void OnAccess(IntPtr block, byte granted) => _accessResult?.TrySetResult(granted != 0);

    /// <summary>Спросить разрешение (показывает системный запрос, если ещё не спрашивали).</summary>
    public static Task<bool> RequestAccess(bool audio)
    {
        var status = Authorization(audio);
        if (status == 3) return Task.FromResult(true);
        if (status is 1 or 2) return Task.FromResult(false);
        if (_accessBlock == null)
        {
            // Глобальный блок без захваченных переменных: isa = _NSConcreteGlobalBlock, BLOCK_IS_GLOBAL
            var desc = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
            desc->Size = (nuint)sizeof(BlockLiteral);
            _accessBlock = (BlockLiteral*)NativeMemory.AllocZeroed((nuint)sizeof(BlockLiteral));
            _accessBlock->Isa = NativeLibrary.GetExport(NativeLibrary.Load(LibSystem), "_NSConcreteGlobalBlock");
            _accessBlock->Flags = 1 << 28;
            _accessBlock->Invoke = (IntPtr)(delegate* unmanaged<IntPtr, byte, void>)&OnAccess;
            _accessBlock->Descriptor = desc;
        }
        _accessResult = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Msg(Class("AVCaptureDevice"), Sel("requestAccessForMediaType:completionHandler:"), Str(audio ? "soun" : "vide"), (IntPtr)_accessBlock);
        return _accessResult.Task;
    }

    // ---------- Список камер ----------

    public static List<Camera> List()
    {
        Load();
        var result = new List<Camera>();
        var pool = objc_autoreleasePoolPush();
        try
        {
            var devices = Msg(Class("AVCaptureDevice"), Sel("devicesWithMediaType:"), Str("vide"));
            foreach (var d in Items(devices))
            {
                var modes = new List<Mode>();
                foreach (var f in Items(Msg(d, Sel("formats"))))
                {
                    var dim = CMVideoFormatDescriptionGetDimensions(Msg(f, Sel("formatDescription")));
                    double fps = 0;
                    foreach (var r in Items(Msg(f, Sel("videoSupportedFrameRateRanges"))))
                        fps = Math.Max(fps, MsgD(r, Sel("maxFrameRate")));
                    if (dim.Width > 0 && dim.Height > 0)
                        modes.Add(new Mode(dim.Width, dim.Height, fps, Retain(f)));
                }
                modes = modes.GroupBy(m => (m.Width, m.Height, Math.Round(m.MaxFps)))
                             .Select(g => g.First())
                             .OrderByDescending(m => m.Width * m.Height).ThenByDescending(m => m.MaxFps)
                             .ToList();
                result.Add(new Camera(ToStr(Msg(d, Sel("localizedName"))) ?? "Camera", ToStr(Msg(d, Sel("uniqueID"))) ?? "", Retain(d), modes));
            }
        }
        finally { objc_autoreleasePoolPop(pool); }
        return result;
    }

    // ---------- Захват ----------

    /// <summary>Получатель кадров: (BGRA, ширина, высота, байт в строке). Вызывается из потока захвата.</summary>
    public delegate void FrameHandler(IntPtr bgra, int width, int height, int stride);

    private static FrameHandler? _handler;
    private static IntPtr _delegateClass;

    [UnmanagedCallersOnly]
    private static void OnSample(IntPtr self, IntPtr sel, IntPtr output, IntPtr sample, IntPtr connection)
    {
        try
        {
            var handler = _handler;
            if (handler == null) return;
            var pb = CMSampleBufferGetImageBuffer(sample);
            if (pb == IntPtr.Zero || CVPixelBufferLockBaseAddress(pb, 1) != 0) return;
            try
            {
                handler(CVPixelBufferGetBaseAddress(pb), (int)CVPixelBufferGetWidth(pb), (int)CVPixelBufferGetHeight(pb), (int)CVPixelBufferGetBytesPerRow(pb));
            }
            finally { CVPixelBufferUnlockBaseAddress(pb, 1); }
        }
        catch { /* исключение не должно уйти в Objective-C */ }
    }

    private static IntPtr DelegateClass()
    {
        if (_delegateClass != IntPtr.Zero) return _delegateClass;
        var cls = objc_allocateClassPair(Class("NSObject"), "ProLootCameraDelegate", 0);
        if (cls == IntPtr.Zero) return _delegateClass = Class("ProLootCameraDelegate");
        class_addMethod(cls, Sel("captureOutput:didOutputSampleBuffer:fromConnection:"),
            (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnSample, "v@:@@@");
        var proto = objc_getProtocol("AVCaptureVideoDataOutputSampleBufferDelegate");
        if (proto != IntPtr.Zero) class_addProtocol(cls, proto);
        objc_registerClassPair(cls);
        return _delegateClass = cls;
    }

    public sealed class Session : IDisposable
    {
        private IntPtr _session, _delegate, _queue;

        public Session(Camera camera, Mode mode, FrameHandler onFrame)
        {
            Load();
            var pool = objc_autoreleasePoolPush();
            try
            {
                IntPtr error = IntPtr.Zero;
                var input = Msg(Class("AVCaptureDeviceInput"), Sel("deviceInputWithDevice:error:"), camera.Device, (IntPtr)(&error));
                if (input == IntPtr.Zero) throw new InvalidOperationException(ErrorText(error));

                _session = New("AVCaptureSession");
                Msg(_session, Sel("beginConfiguration"));
                Msg(_session, Sel("addInput:"), input);

                // Выбранный режим камеры (сессия сама переключится на AVCaptureSessionPresetInputPriority)
                error = IntPtr.Zero;
                if (MsgB(camera.Device, Sel("lockForConfiguration:"), (IntPtr)(&error)) != 0)
                {
                    Msg(camera.Device, Sel("setActiveFormat:"), mode.Format);
                    Msg(camera.Device, Sel("unlockForConfiguration"));
                }

                var output = New("AVCaptureVideoDataOutput");
                var key = *(IntPtr*)NativeLibrary.GetExport(NativeLibrary.Load(CoreVideo), "kCVPixelBufferPixelFormatTypeKey");
                var bgra = Msg(Class("NSNumber"), Sel("numberWithUnsignedInt:"), (nuint)0x42475241); // 'BGRA'
                var settings = Msg(Class("NSDictionary"), Sel("dictionaryWithObject:forKey:"), bgra, key);
                Msg(output, Sel("setVideoSettings:"), settings);
                MsgBool(output, Sel("setAlwaysDiscardsLateVideoFrames:"), 1);

                _delegate = Msg(Msg(DelegateClass(), Sel("alloc")), Sel("init"));
                _queue = dispatch_queue_create("store.proloot.camera", IntPtr.Zero);
                Msg(output, Sel("setSampleBufferDelegate:queue:"), _delegate, _queue);
                Msg(_session, Sel("addOutput:"), output);
                Release(output);
                Msg(_session, Sel("commitConfiguration"));

                _handler = onFrame;
                Msg(_session, Sel("startRunning"));
            }
            catch
            {
                Dispose();
                throw;
            }
            finally { objc_autoreleasePoolPop(pool); }
        }

        public void Dispose()
        {
            _handler = null;
            if (_session != IntPtr.Zero)
            {
                Msg(_session, Sel("stopRunning"));
                Release(_session);
                _session = IntPtr.Zero;
            }
            Release(_delegate);
            _delegate = IntPtr.Zero;
            // Очередь dispatch освобождается вместе с выводом; кадры после stopRunning не приходят
            _queue = IntPtr.Zero;
        }
    }
}
