using System.Runtime.InteropServices;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>
/// Звук в macOS: список устройств (CoreAudio), тестовые сигналы и запись с микрофона (AudioQueue).
/// Повторяет возможности WASAPI-версии: тоны слева/справа, развёртки, бас, запись 5 с и воспроизведение.
/// </summary>
public unsafe class MacAudio : IDisposable
{
    private const string Toolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const int SampleRate = 48000;
    private const int BufferFrames = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private struct Asbd
    {
        public double SampleRate;
        public uint FormatId, FormatFlags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueBuffer
    {
        public uint Capacity;
        public IntPtr Data;
        public uint ByteSize;
        public IntPtr UserData;
        public uint PacketDescCapacity;
        public IntPtr PacketDescs;
        public uint PacketDescCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyAddress { public uint Selector, Scope, Element; }

    [DllImport(Toolbox)] private static extern int AudioQueueNewOutput(Asbd* format, IntPtr callback, IntPtr user, IntPtr runLoop, IntPtr mode, uint flags, out IntPtr queue);
    [DllImport(Toolbox)] private static extern int AudioQueueNewInput(Asbd* format, IntPtr callback, IntPtr user, IntPtr runLoop, IntPtr mode, uint flags, out IntPtr queue);
    [DllImport(Toolbox)] private static extern int AudioQueueAllocateBuffer(IntPtr queue, uint bytes, out QueueBuffer* buffer);
    [DllImport(Toolbox)] private static extern int AudioQueueEnqueueBuffer(IntPtr queue, QueueBuffer* buffer, uint packets, IntPtr descs);
    [DllImport(Toolbox)] private static extern int AudioQueueStart(IntPtr queue, IntPtr startTime);
    [DllImport(Toolbox)] private static extern int AudioQueueStop(IntPtr queue, byte immediate);
    [DllImport(Toolbox)] private static extern int AudioQueueDispose(IntPtr queue, byte immediate);
    [DllImport(Toolbox)] private static extern int AudioQueueSetProperty(IntPtr queue, uint id, void* data, uint size);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyDataSize(uint obj, PropertyAddress* addr, uint qualSize, void* qual, out uint size);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint obj, PropertyAddress* addr, uint qualSize, void* qual, uint* size, void* data);

    private static uint Fcc(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);

    // ---------- Устройства ----------

    public static List<AudioDevice> Devices(bool input)
    {
        var list = new List<AudioDevice>();
        try
        {
            var addr = new PropertyAddress { Selector = Fcc("dev#"), Scope = Fcc("glob"), Element = 0 };
            if (AudioObjectGetPropertyDataSize(1, &addr, 0, null, out var size) != 0) return list;
            var ids = new uint[size / 4];
            fixed (uint* p = ids)
                if (AudioObjectGetPropertyData(1, &addr, 0, null, &size, p) != 0) return list;

            var defAddr = new PropertyAddress { Selector = Fcc(input ? "dIn " : "dOut"), Scope = Fcc("glob"), Element = 0 };
            uint def = 0, defSize = 4;
            AudioObjectGetPropertyData(1, &defAddr, 0, null, &defSize, &def);

            foreach (var id in ids)
            {
                var streams = new PropertyAddress { Selector = Fcc("stm#"), Scope = Fcc(input ? "inpt" : "outp"), Element = 0 };
                if (AudioObjectGetPropertyDataSize(id, &streams, 0, null, out var ss) != 0 || ss == 0) continue;
                var uid = StringProp(id, "uid ");
                if (uid == null) continue;
                list.Add(new AudioDevice(uid, StringProp(id, "lnam") ?? uid, id == def));
            }
        }
        catch { /* ignore */ }
        return list.OrderByDescending(d => d.IsDefault).ToList();
    }

    private static string? StringProp(uint obj, string selector)
    {
        var addr = new PropertyAddress { Selector = Fcc(selector), Scope = Fcc("glob"), Element = 0 };
        IntPtr cf = IntPtr.Zero;
        uint size = (uint)IntPtr.Size;
        if (AudioObjectGetPropertyData(obj, &addr, 0, null, &size, &cf) != 0 || cf == IntPtr.Zero) return null;
        try { return CF.ToStr(cf); }
        finally { CF.CFRelease(cf); }
    }

    // ---------- Общая часть очередей ----------

    private GCHandle _self;
    private IntPtr _out, _in;
    private volatile ToneKind? _tone;
    private float[]? _playback;
    private int _playPos;
    private long _phaseFrames;
    private double _phase;
    private float _peak;
    private List<float>? _recording;
    private long _recordLeft;

    public float Volume { get; set; } = 0.3f;
    public event Action? RecordingFinished;
    public event Action? PlaybackFinished;
    public bool HasRecording => _recording is { Count: > 0 } && _recordLeft <= 0;
    public bool IsRecording => _recordLeft > 0;
    public float TakePeak() => Interlocked.Exchange(ref _peak, 0f);

    public MacAudio() => _self = GCHandle.Alloc(this);

    private static Asbd Format(uint channels) => new()
    {
        SampleRate = SampleRate,
        FormatId = Fcc("lpcm"),
        FormatFlags = 1 | 8, // float, packed
        BytesPerPacket = 4 * channels,
        FramesPerPacket = 1,
        BytesPerFrame = 4 * channels,
        Channels = channels,
        Bits = 32,
    };

    private static void SetDevice(IntPtr queue, string uid)
    {
        var cf = CF.Str(uid);
        try { AudioQueueSetProperty(queue, Fcc("aqcd"), &cf, (uint)IntPtr.Size); }
        finally { CF.CFRelease(cf); }
    }

    // ---------- Воспроизведение ----------

    [UnmanagedCallersOnly]
    private static void OutputCallback(IntPtr user, IntPtr queue, QueueBuffer* buffer)
    {
        try
        {
            if (GCHandle.FromIntPtr(user).Target is not MacAudio self || self._out != queue) return;
            var frames = (int)(buffer->Capacity / 8);
            var data = new Span<float>((void*)buffer->Data, frames * 2);
            var more = self.Fill(data);
            buffer->ByteSize = (uint)(frames * 8);
            AudioQueueEnqueueBuffer(queue, buffer, 0, IntPtr.Zero);
            if (!more) ThreadPool.QueueUserWorkItem(_ => { self.StopPlayback(); self.PlaybackFinished?.Invoke(); });
        }
        catch { /* исключение не должно уйти в CoreAudio */ }
    }

    /// <summary>Заполнить стерео-буфер. false — запись проиграна до конца.</summary>
    private bool Fill(Span<float> data)
    {
        var frames = data.Length / 2;
        var gain = Volume;
        if (_playback is { } rec)
        {
            for (int i = 0; i < frames; i++)
            {
                var v = _playPos < rec.Length ? rec[_playPos++] : 0f;
                data[2 * i] = data[2 * i + 1] = v;
            }
            return _playPos < rec.Length;
        }

        var kind = _tone ?? ToneKind.Both;
        for (int i = 0; i < frames; i++)
        {
            var t = _phaseFrames++ / (double)SampleRate;
            double freq = kind switch
            {
                // Логарифмическая развёртка: каждая октава звучит одинаковое время
                ToneKind.Sweep => 20 * Math.Pow(1000, t % 12 / 12),
                ToneKind.Rattle => 30 * Math.Pow(10, t % 15 / 15),
                ToneKind.Bass => 60,
                _ => 440,
            };
            _phase += 2 * Math.PI * freq / SampleRate;
            if (_phase > 2 * Math.PI) _phase -= 2 * Math.PI;
            var v = (float)(Math.Sin(_phase) * gain);
            data[2 * i] = kind == ToneKind.Right ? 0 : v;
            data[2 * i + 1] = kind == ToneKind.Left ? 0 : v;
        }
        return true;
    }

    private void StartOutput(string deviceId)
    {
        var fmt = Format(2);
        if (AudioQueueNewOutput(&fmt, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, QueueBuffer*, void>)&OutputCallback,
                GCHandle.ToIntPtr(_self), IntPtr.Zero, IntPtr.Zero, 0, out var q) != 0)
            throw new InvalidOperationException("AudioQueueNewOutput failed");
        SetDevice(q, deviceId);
        _out = q;
        for (int i = 0; i < 3; i++)
        {
            if (AudioQueueAllocateBuffer(q, BufferFrames * 8, out var b) != 0) continue;
            var span = new Span<float>((void*)b->Data, BufferFrames * 2);
            Fill(span);
            b->ByteSize = BufferFrames * 8;
            AudioQueueEnqueueBuffer(q, b, 0, IntPtr.Zero);
        }
        if (AudioQueueStart(q, IntPtr.Zero) != 0)
        {
            StopPlayback();
            throw new InvalidOperationException("AudioQueueStart failed");
        }
    }

    public void PlayTone(string deviceId, ToneKind kind)
    {
        StopPlayback();
        _playback = null;
        _tone = kind;
        _phaseFrames = 0;
        _phase = 0;
        StartOutput(deviceId);
    }

    public void PlayRecording(string deviceId)
    {
        StopPlayback();
        if (_recording == null || _recording.Count == 0) return;
        _playback = _recording.ToArray();
        _playPos = 0;
        StartOutput(deviceId);
    }

    public void StopPlayback()
    {
        var q = _out;
        _out = IntPtr.Zero;
        if (q == IntPtr.Zero) return;
        AudioQueueStop(q, 1);
        AudioQueueDispose(q, 1);
    }

    // ---------- Микрофон ----------

    [UnmanagedCallersOnly]
    private static void InputCallback(IntPtr user, IntPtr queue, QueueBuffer* buffer, IntPtr startTime, uint packets, IntPtr descs)
    {
        try
        {
            if (GCHandle.FromIntPtr(user).Target is not MacAudio self || self._in != queue) return;
            var samples = new ReadOnlySpan<float>((void*)buffer->Data, (int)(buffer->ByteSize / 4));
            float peak = 0;
            foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
            float current;
            do { current = self._peak; }
            while (peak > current && Interlocked.CompareExchange(ref self._peak, peak, current) != current);

            if (self._recordLeft > 0 && self._recording != null)
            {
                var take = (int)Math.Min(self._recordLeft, samples.Length);
                for (int i = 0; i < take; i++) self._recording.Add(samples[i]);
                self._recordLeft -= take;
                if (self._recordLeft <= 0) ThreadPool.QueueUserWorkItem(_ => self.RecordingFinished?.Invoke());
            }
            AudioQueueEnqueueBuffer(queue, buffer, 0, IntPtr.Zero);
        }
        catch { /* ignore */ }
    }

    public void StartCapture(string deviceId)
    {
        StopCapture();
        // Первый доступ к микрофону: macOS покажет запрос разрешения (текст — в Info.plist)
        try
        {
            var status = MacCamera.Authorization(audio: true);
            if (status == 0) _ = MacCamera.RequestAccess(audio: true);
            else if (status is 1 or 2) throw new UnauthorizedAccessException(Localization.Loc.T("MacMicDenied"));
        }
        catch (UnauthorizedAccessException) { throw; }
        catch { /* AVFoundation недоступна — пробуем без проверки */ }
        var fmt = Format(1);
        if (AudioQueueNewInput(&fmt, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, QueueBuffer*, IntPtr, uint, IntPtr, void>)&InputCallback,
                GCHandle.ToIntPtr(_self), IntPtr.Zero, IntPtr.Zero, 0, out var q) != 0)
            throw new InvalidOperationException("AudioQueueNewInput failed");
        SetDevice(q, deviceId);
        _in = q;
        for (int i = 0; i < 3; i++)
            if (AudioQueueAllocateBuffer(q, BufferFrames * 4, out var b) == 0)
                AudioQueueEnqueueBuffer(q, b, 0, IntPtr.Zero);
        if (AudioQueueStart(q, IntPtr.Zero) != 0)
        {
            StopCapture();
            throw new InvalidOperationException("AudioQueueStart failed");
        }
    }

    public void StopCapture()
    {
        var q = _in;
        _in = IntPtr.Zero;
        _recordLeft = 0;
        if (q == IntPtr.Zero) return;
        AudioQueueStop(q, 1);
        AudioQueueDispose(q, 1);
    }

    public void StartRecording(TimeSpan length)
    {
        if (_in == IntPtr.Zero) return;
        _recording = new List<float>((int)(SampleRate * length.TotalSeconds));
        _recordLeft = (long)(SampleRate * length.TotalSeconds);
    }

    public void Dispose()
    {
        StopPlayback();
        StopCapture();
        if (_self.IsAllocated) _self.Free();
    }
}
