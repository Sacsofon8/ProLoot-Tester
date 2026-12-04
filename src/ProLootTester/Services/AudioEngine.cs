using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ProLootTester.Services;

public sealed record AudioDevice(string Id, string Name, bool IsDefault);

public enum ToneKind { Left, Right, Both, Sweep, Bass, Rattle }

internal interface IAudioBackend : IDisposable
{
    float Volume { get; set; }
    event Action? RecordingFinished;
    event Action? PlaybackFinished;
    bool HasRecording { get; }
    bool IsRecording { get; }
    float TakePeak();
    void PlayTone(string deviceId, ToneKind kind);
    void PlayRecording(string deviceId);
    void StopPlayback();
    void StartCapture(string deviceId);
    void StopCapture();
    void StartRecording(TimeSpan length);
}

/// <summary>
/// Тестовые сигналы и запись с микрофона: WASAPI (NAudio) в Windows, AudioQueue в macOS.
/// Реализации создаются в отдельных методах, чтобы в macOS не загружалась NAudio.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private readonly IAudioBackend _impl = Create();

    public static bool Supported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    private static IAudioBackend Create() => OperatingSystem.IsMacOS() ? CreateMac() : CreateWindows();

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IAudioBackend CreateMac() => new MacAudioBackend();

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IAudioBackend CreateWindows() => new WasapiAudio();

    public static List<AudioDevice> Devices(bool input) =>
        OperatingSystem.IsMacOS() ? Platform.Mac.MacAudio.Devices(input) : WindowsDevices(input);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static List<AudioDevice> WindowsDevices(bool input) => WasapiAudio.Devices(input);

    public event Action? RecordingFinished { add => _impl.RecordingFinished += value; remove => _impl.RecordingFinished -= value; }
    public event Action? PlaybackFinished { add => _impl.PlaybackFinished += value; remove => _impl.PlaybackFinished -= value; }
    public bool HasRecording => _impl.HasRecording;
    public bool IsRecording => _impl.IsRecording;
    public float TakePeak() => _impl.TakePeak();
    public float Volume { get => _impl.Volume; set => _impl.Volume = value; }
    public void PlayTone(string deviceId, ToneKind kind) => _impl.PlayTone(deviceId, kind);
    public void PlayRecording(string deviceId) => _impl.PlayRecording(deviceId);
    public void StopPlayback() => _impl.StopPlayback();
    public void StartCapture(string deviceId) => _impl.StartCapture(deviceId);
    public void StopCapture() => _impl.StopCapture();
    public void StartRecording(TimeSpan length) => _impl.StartRecording(length);
    public void Dispose() => _impl.Dispose();
}

internal sealed class MacAudioBackend : Platform.Mac.MacAudio, IAudioBackend;

/// <summary>Воспроизведение тестовых сигналов и запись с микрофона через WASAPI (NAudio).</summary>
internal sealed class WasapiAudio : IAudioBackend
{
    private const int SampleRate = 48000;

    private WasapiOut? _output;
    private WasapiCapture? _capture;
    private SignalGenerator? _generator;
    private MemoryStream? _recording;
    private WaveFormat? _recordFormat;
    private long _recordBytesLeft;
    private float _peak;
    private float _volume = 0.3f;

    /// <summary>Вызывается из потока записи, когда запись нужной длины закончена.</summary>
    public event Action? RecordingFinished;

    /// <summary>Вызывается, когда воспроизведение остановилось само (конец записи).</summary>
    public event Action? PlaybackFinished;

    public bool HasRecording => _recording is { Length: > 0 };

    public bool IsRecording => _recordBytesLeft > 0;

    /// <summary>Пиковый уровень микрофона с момента прошлого чтения (0..1).</summary>
    public float TakePeak() => Interlocked.Exchange(ref _peak, 0f);

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = value;
            if (_generator != null) _generator.Gain = value;
        }
    }

    public static List<AudioDevice> Devices(bool input)
    {
        var list = new List<AudioDevice>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var flow = input ? DataFlow.Capture : DataFlow.Render;
            string? defaultId = null;
            try { defaultId = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID; }
            catch { /* нет устройства по умолчанию */ }

            foreach (var d in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                list.Add(new AudioDevice(d.ID, d.FriendlyName, d.ID == defaultId));
        }
        catch { /* ignore */ }
        return list.OrderByDescending(d => d.IsDefault).ToList();
    }

    private static MMDevice? Find(string id)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.GetDevice(id);
        }
        catch { return null; }
    }

    // ---------- Воспроизведение ----------

    public void PlayTone(string deviceId, ToneKind kind)
    {
        StopPlayback();
        var device = Find(deviceId) ?? throw new InvalidOperationException("Audio device not found");

        ISampleProvider provider;
        switch (kind)
        {
            case ToneKind.Left:
            case ToneKind.Right:
                _generator = new SignalGenerator(SampleRate, 1) { Type = SignalGeneratorType.Sin, Frequency = 440, Gain = _volume };
                provider = new PanningSampleProvider(_generator) { Pan = kind == ToneKind.Left ? -1f : 1f };
                break;
            case ToneKind.Sweep:
                _generator = new SignalGenerator(SampleRate, 2)
                {
                    Type = SignalGeneratorType.Sweep,
                    Frequency = 20,
                    FrequencyEnd = 20000,
                    SweepLengthSecs = 12,
                    Gain = _volume,
                };
                provider = _generator;
                break;
            case ToneKind.Rattle:
                // Медленная развёртка по низким частотам: на ней лучше всего слышны
                // хруст, дребезг корпуса и «хрип» повреждённого диффузора.
                _generator = new SignalGenerator(SampleRate, 2)
                {
                    Type = SignalGeneratorType.Sweep,
                    Frequency = 30,
                    FrequencyEnd = 300,
                    SweepLengthSecs = 15,
                    Gain = _volume,
                };
                provider = _generator;
                break;
            case ToneKind.Bass:
                _generator = new SignalGenerator(SampleRate, 2) { Type = SignalGeneratorType.Sin, Frequency = 60, Gain = _volume };
                provider = _generator;
                break;
            default:
                _generator = new SignalGenerator(SampleRate, 2) { Type = SignalGeneratorType.Sin, Frequency = 440, Gain = _volume };
                provider = _generator;
                break;
        }

        _output = new WasapiOut(device, AudioClientShareMode.Shared, true, 80);
        _output.Init(provider);
        _output.Play();
    }

    public void PlayRecording(string deviceId)
    {
        StopPlayback();
        if (_recording == null || _recordFormat == null) return;
        var device = Find(deviceId) ?? throw new InvalidOperationException("Audio device not found");

        var stream = new RawSourceWaveStream(new MemoryStream(_recording.ToArray()), _recordFormat);
        var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 80);
        output.PlaybackStopped += (_, _) => PlaybackFinished?.Invoke();
        output.Init(stream);
        output.Play();
        _output = output;
    }

    public void StopPlayback()
    {
        var output = _output;
        _output = null;
        _generator = null;
        if (output == null) return;
        try { output.Stop(); } catch { /* ignore */ }
        output.Dispose();
    }

    // ---------- Микрофон ----------

    /// <summary>Начать слушать микрофон (для индикатора уровня и записи).</summary>
    public void StartCapture(string deviceId)
    {
        StopCapture();
        var device = Find(deviceId) ?? throw new InvalidOperationException("Audio device not found");
        var capture = new WasapiCapture(device);
        capture.DataAvailable += OnData;
        capture.StartRecording();
        _capture = capture;
    }

    public void StopCapture()
    {
        var capture = _capture;
        _capture = null;
        _recordBytesLeft = 0;
        if (capture == null) return;
        capture.DataAvailable -= OnData;
        try { capture.StopRecording(); } catch { /* ignore */ }
        capture.Dispose();
    }

    public void StartRecording(TimeSpan length)
    {
        if (_capture == null) return;
        _recordFormat = _capture.WaveFormat;
        _recording = new MemoryStream();
        _recordBytesLeft = (long)(_recordFormat.AverageBytesPerSecond * length.TotalSeconds);
        _recordBytesLeft -= _recordBytesLeft % _recordFormat.BlockAlign;
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var format = _capture?.WaveFormat;
        if (format == null) return;

        // Пиковый уровень
        float peak = 0;
        if (format.BitsPerSample == 32 && format.Encoding is WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible)
        {
            for (int i = 0; i + 4 <= e.BytesRecorded; i += 4)
                peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(e.Buffer, i)));
        }
        else if (format.BitsPerSample == 16)
        {
            for (int i = 0; i + 2 <= e.BytesRecorded; i += 2)
                peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(e.Buffer, i) / 32768f));
        }
        float current;
        do { current = _peak; }
        while (peak > current && Interlocked.CompareExchange(ref _peak, peak, current) != current);

        // Запись
        if (_recordBytesLeft > 0 && _recording != null)
        {
            var take = (int)Math.Min(_recordBytesLeft, e.BytesRecorded);
            _recording.Write(e.Buffer, 0, take);
            _recordBytesLeft -= take;
            if (_recordBytesLeft <= 0) RecordingFinished?.Invoke();
        }
    }

    public void Dispose()
    {
        StopPlayback();
        StopCapture();
    }
}
