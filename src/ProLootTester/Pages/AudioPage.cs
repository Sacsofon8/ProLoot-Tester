using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Звук и микрофон»: каналы, развёртка частот, бас; уровень, запись и прослушивание.</summary>
public sealed class AudioPage : UserControl
{
    private readonly AudioEngine _engine = new();
    private readonly ComboBox _outputs = new() { MinWidth = 360 };
    private readonly ComboBox _inputs = new() { MinWidth = 360 };
    private List<AudioDevice> _outDevices = [];
    private List<AudioDevice> _inDevices = [];

    private readonly TextBlock _playing = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _volumeText = new() { FontSize = 13, Width = 48, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _meterFill = new() { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Border _meterTrack;
    private readonly TextBlock _meterText = new() { FontSize = 13, Width = 80, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _micStatus = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _record;
    private readonly Button _playRecord;
    private readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private double _level;
    private string? _playingKey;
    private DateTime _recordEnd;

    public AudioPage()
    {
        _playing.Foreground = Palette.Accent;
        _volumeText.Foreground = Palette.Muted;
        _meterText.Foreground = Palette.Muted;
        _micStatus.Foreground = Palette.Muted;
        _meterFill.Background = new SolidColorBrush(Palette.GoodColor);

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(0, 0, 0, 22),
            Children = { Ui.IconBadge(Glyphs.Audio, 44), Ui.PageTitle("NavAudio", "AudioSubtitle") },
        };

        // ---------- Динамики ----------
        var volume = new Slider { Minimum = 0, Maximum = 100, Value = 30, Width = 260, VerticalAlignment = VerticalAlignment.Center };
        volume.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            _engine.Volume = (float)(volume.Value / 100);
            _volumeText.Text = $"{volume.Value:0} %";
        };
        _volumeText.Text = "30 %";

        var tones = new WrapPanel();
        foreach (var (key, kind, glyph) in new[]
                 {
                     ("ToneLeft", ToneKind.Left, ""),
                     ("ToneRight", ToneKind.Right, ""),
                     ("ToneBoth", ToneKind.Both, ""),
                     ("ToneSweep", ToneKind.Sweep, ""),
                     ("ToneBass", ToneKind.Bass, ""),
                     ("ToneRattle", ToneKind.Rattle, "\uE7BA"),
                 })
        {
            var b = Ui.MakeButton(key, glyph, "pill");
            b.Margin = new Thickness(0, 0, 8, 8);
            b.Click += (_, _) => Play(kind, key);
            tones.Children.Add(b);
        }
        var stop = Ui.MakeButton("ToneStop", "", "ghost");
        stop.Margin = new Thickness(0, 0, 8, 8);
        stop.Click += (_, _) => StopTone();
        tones.Children.Add(stop);

        var speakers = Section("SpeakersTitle", Glyphs.Audio, "SpeakersDesc",
            Labeled("OutputDevice", _outputs),
            Labeled("Volume", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { volume, _volumeText } }),
            tones,
            _playing,
            Ui.ResultBar("audio.speakers"));

        // ---------- Микрофон ----------
        _meterTrack = new Border
        {
            Width = 360,
            Height = 14,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse("#15121C")),
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            Child = _meterFill,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _record = Ui.MakeButton("Record5", "", "accent");
        _record.Click += (_, _) => StartRecording();
        _playRecord = Ui.MakeButton("PlayRecording", "", "ghost");
        _playRecord.IsEnabled = false;
        _playRecord.Click += (_, _) => PlayRecording();

        var mic = Section("MicTitle", "", "MicDesc",
            Labeled("InputDevice", _inputs),
            Labeled("MicLevel", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _meterTrack, _meterText } }),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _record, _playRecord, _micStatus } },
            Ui.ResultBar("audio.mic"));

        var note = Ui.Text("AudioNote", 12, Palette.Dim);
        note.Margin = new Thickness(2, 14, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Spacing = 14,
                Children = { header, speakers, mic, note },
            },
        };

        _inputs.SelectionChanged += (_, _) => RestartCapture();
        _outputs.SelectionChanged += (_, _) => StopTone();
        _engine.RecordingFinished += () => Dispatcher.UIThread.Post(OnRecordingFinished);
        _engine.PlaybackFinished += () => Dispatcher.UIThread.Post(() => _micStatus.Text = "");
        _meterTimer.Tick += (_, _) => UpdateMeter();
        Loc.Changed += UpdatePlayingText;

        AttachedToVisualTree += (_, _) =>
        {
            LoadDevices();
            RestartCapture();
            _meterTimer.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _meterTimer.Stop();
            _engine.StopPlayback();
            _engine.StopCapture();
            _playingKey = null;
            UpdatePlayingText();
        };
    }

    // ---------- Устройства ----------

    private void LoadDevices()
    {
        _outDevices = AudioEngine.Devices(input: false);
        _inDevices = AudioEngine.Devices(input: true);
        _outputs.ItemsSource = _outDevices.Select(d => d.Name).ToList();
        _inputs.ItemsSource = _inDevices.Select(d => d.Name).ToList();
        _outputs.SelectedIndex = _outDevices.Count > 0 ? 0 : -1;
        _inputs.SelectedIndex = _inDevices.Count > 0 ? 0 : -1;
    }

    private string? OutputId => _outputs.SelectedIndex >= 0 && _outputs.SelectedIndex < _outDevices.Count ? _outDevices[_outputs.SelectedIndex].Id : null;

    private string? InputId => _inputs.SelectedIndex >= 0 && _inputs.SelectedIndex < _inDevices.Count ? _inDevices[_inputs.SelectedIndex].Id : null;

    // ---------- Динамики ----------

    private void Play(ToneKind kind, string key)
    {
        if (OutputId is not string id) return;
        try
        {
            _engine.PlayTone(id, kind);
            _playingKey = key;
        }
        catch (Exception ex)
        {
            _playingKey = null;
            _playing.Text = $"{Loc.T("AudioError")}: {ex.Message}";
            return;
        }
        UpdatePlayingText();
    }

    private void StopTone()
    {
        _engine.StopPlayback();
        _playingKey = null;
        UpdatePlayingText();
    }

    private void UpdatePlayingText() =>
        _playing.Text = _playingKey == null ? "" : $"{Loc.T("NowPlaying")}: {Loc.T(_playingKey)}";

    // ---------- Микрофон ----------

    private void RestartCapture()
    {
        _engine.StopCapture();
        if (InputId is not string id) return;
        try
        {
            _engine.StartCapture(id);
            _record.IsEnabled = true;
            _micStatus.Text = "";
        }
        catch (Exception ex)
        {
            _record.IsEnabled = false;
            _micStatus.Text = $"{Loc.T("AudioError")}: {ex.Message}";
        }
    }

    private void StartRecording()
    {
        StopTone();
        _engine.StartRecording(TimeSpan.FromSeconds(5));
        _recordEnd = DateTime.Now.AddSeconds(5);
        _record.IsEnabled = false;
        _playRecord.IsEnabled = false;
    }

    private void OnRecordingFinished()
    {
        _record.IsEnabled = true;
        _playRecord.IsEnabled = _engine.HasRecording;
        _micStatus.Text = Loc.T("RecordDone");
    }

    private void PlayRecording()
    {
        if (OutputId is not string id) return;
        try
        {
            _engine.PlayRecording(id);
            _playingKey = null;
            UpdatePlayingText();
            _micStatus.Text = Loc.T("PlayingRecording");
        }
        catch (Exception ex)
        {
            _micStatus.Text = $"{Loc.T("AudioError")}: {ex.Message}";
        }
    }

    private void UpdateMeter()
    {
        var peak = _engine.TakePeak();
        _level = Math.Max(peak, _level * 0.88);
        var width = _meterTrack.Width - 2;
        _meterFill.Width = Math.Clamp(_level, 0, 1) * width;
        _meterFill.Background = new SolidColorBrush(_level > 0.9 ? Palette.BadColor : _level > 0.6 ? Palette.WarnColor : Palette.GoodColor);
        _meterText.Text = _level > 0.00001 ? $"{20 * Math.Log10(_level):0} dB" : "−∞ dB";

        if (_engine.IsRecording)
        {
            var left = Math.Max(0, (_recordEnd - DateTime.Now).TotalSeconds);
            _micStatus.Text = $"{Loc.T("Recording")}… {left:0.0} s";
        }
    }

    // ---------- Разметка ----------

    private static Control Labeled(string key, Control control)
    {
        var label = Ui.Text(key, 13, Palette.Muted);
        label.Width = 150;
        label.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { Children = { label, control } };
    }

    private static Control Section(string titleKey, string glyph, string descKey, params Control[] rows)
    {
        var title = Ui.Text(titleKey, 16, weight: FontWeight.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        var desc = Ui.Text(descKey, 13, Palette.Muted);
        desc.MaxWidth = 900;
        desc.HorizontalAlignment = HorizontalAlignment.Left;

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge(glyph, 36), title },
        });
        body.Children.Add(desc);
        foreach (var r in rows) body.Children.Add(r);
        return Ui.Card(body);
    }
}
