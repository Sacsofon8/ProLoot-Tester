using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services.Platform.Mac;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Камеры» в macOS: AVFoundation, живое изображение и замер частоты кадров.</summary>
public sealed class MacCameraPage : UserControl
{
    private readonly WrapPanel _cameraButtons = new();
    private readonly ComboBox _modes = new() { MinWidth = 360 };
    private readonly Button _toggle;
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _placeholder = new()
    {
        FontSize = 14,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly TextBlock _info = new() { FontSize = 13 };
    private readonly DispatcherTimer _fpsTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private List<MacCamera.Camera> _cameras = [];
    private int _cameraIndex;
    private MacCamera.Session? _session;
    private WriteableBitmap? _bitmap;
    private byte[] _frame = [];
    private int _frameW, _frameH;
    private int _pending, _framesShown, _framesArrived;
    private string _status = "";
    private bool _busy, _denied;

    public MacCameraPage()
    {
        _placeholder.Foreground = Palette.Dim;
        _info.Foreground = Palette.Muted;

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(0, 0, 0, 22),
            Children = { Ui.IconBadge(Glyphs.Camera, 44), Ui.PageTitle("NavCameras", "CamerasSubtitle") },
        };

        _toggle = Ui.MakeButton("CameraStart", "", "accent");
        _toggle.Click += async (_, _) =>
        {
            if (_session != null) Stop();
            else await StartAsync();
        };
        _modes.SelectionChanged += async (_, _) =>
        {
            if (_session != null) { Stop(); await StartAsync(); }
        };

        var cameraLabel = Ui.Text("Camera", 13, Palette.Muted);
        cameraLabel.Width = 150;
        cameraLabel.VerticalAlignment = VerticalAlignment.Center;
        var modeLabel = Ui.Text("CameraMode", 13, Palette.Muted);
        modeLabel.Width = 150;
        modeLabel.VerticalAlignment = VerticalAlignment.Center;

        var previewBox = new Border
        {
            Background = Brushes.Black,
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Height = 540,
            Margin = new Thickness(0, 6, 0, 0),
            Child = new Grid { Children = { _placeholder, _preview } },
        };

        var controls = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new DockPanel { Children = { cameraLabel, _cameraButtons } },
                new DockPanel { Children = { modeLabel, _modes } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _toggle, _info } },
                previewBox,
                Ui.ResultBar("cameras"),
            },
        };

        var note = Ui.Text("CamerasNote", 12, Palette.Dim);
        note.Margin = new Thickness(2, 14, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Children = { header, Ui.Card(controls), note },
            },
        };

        _fpsTimer.Tick += (_, _) =>
        {
            var shown = Interlocked.Exchange(ref _framesShown, 0);
            var arrived = Interlocked.Exchange(ref _framesArrived, 0);
            if (_session != null) _info.Text = string.Format(Loc.T("CameraFpsFmt"), arrived, shown);
        };
        Loc.Changed += UpdateTexts;

        AttachedToVisualTree += (_, _) => LoadCameras();
        DetachedFromVisualTree += (_, _) => Stop();
        UpdateTexts();
    }

    private void LoadCameras()
    {
        if (_session != null) return;
        try
        {
            _denied = MacCamera.Authorization(audio: false) is 1 or 2;
            _cameras = MacCamera.List().Where(c => c.Modes.Count > 0).ToList();
        }
        catch (Exception ex)
        {
            _cameras = [];
            _status = $"{Loc.T("CameraError")}: {ex.Message}";
        }

        if (_cameraIndex >= _cameras.Count) _cameraIndex = 0;
        _cameraButtons.Children.Clear();
        for (int i = 0; i < _cameras.Count; i++)
        {
            var index = i;
            var b = new Button { Content = _cameras[i].Name, Margin = new Thickness(0, 0, 8, 8) };
            b.Classes.Add("pill");
            Ui.SetClass(b, "active", i == _cameraIndex);
            b.Click += async (_, _) =>
            {
                if (_busy) return;
                var wasRunning = _session != null;
                Stop();
                _cameraIndex = index;
                foreach (var c in _cameraButtons.Children.OfType<Button>()) Ui.SetClass(c, "active", ReferenceEquals(c, b));
                LoadModes();
                if (wasRunning) await StartAsync();
            };
            _cameraButtons.Children.Add(b);
        }
        LoadModes();
        UpdateTexts();
    }

    private void LoadModes()
    {
        if (_cameras.Count == 0)
        {
            _modes.ItemsSource = null;
            return;
        }
        var modes = _cameras[_cameraIndex].Modes;
        _modes.ItemsSource = modes.Select(m => m.ToString()).ToList();
        var preferred = modes.FindIndex(m => m.Width <= 1920 && m.Height <= 1080);
        _modes.SelectedIndex = preferred >= 0 ? preferred : 0;
    }

    private async Task StartAsync()
    {
        if (_busy || _session != null || _cameras.Count == 0) return;
        var modes = _cameras[_cameraIndex].Modes;
        var modeIndex = _modes.SelectedIndex;
        if (modeIndex < 0 || modeIndex >= modes.Count) return;

        _busy = true;
        _status = Loc.T("CameraOpening");
        UpdateTexts();
        try
        {
            if (!await MacCamera.RequestAccess(audio: false))
            {
                _denied = true;
                _status = Loc.T("MacCameraDenied");
                return;
            }
            _session = new MacCamera.Session(_cameras[_cameraIndex], modes[modeIndex], OnFrame);
            _status = "";
            _fpsTimer.Start();
        }
        catch (Exception ex)
        {
            _session?.Dispose();
            _session = null;
            _status = $"{Loc.T("CameraError")}: {ex.Message}";
        }
        finally
        {
            _busy = false;
            UpdateTexts();
        }
    }

    private void Stop()
    {
        var s = _session;
        if (s == null) return;
        _session = null;
        _fpsTimer.Stop();
        try { s.Dispose(); } catch { /* ignore */ }
        _status = "";
        UpdateTexts();
    }

    /// <summary>Кадр из потока захвата: копируем BGRA; если прошлый кадр ещё не показан — пропускаем.</summary>
    private void OnFrame(IntPtr bgra, int width, int height, int stride)
    {
        Interlocked.Increment(ref _framesArrived);
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        var size = width * height * 4;
        if (_frame.Length != size) _frame = new byte[size];
        for (int y = 0; y < height; y++)
            Marshal.Copy(bgra + y * stride, _frame, y * width * 4, width * 4);
        _frameW = width;
        _frameH = height;

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_session == null) return;
                if (_bitmap == null || _bitmap.PixelSize.Width != _frameW || _bitmap.PixelSize.Height != _frameH)
                {
                    _bitmap = new WriteableBitmap(new PixelSize(_frameW, _frameH), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                }
                using (var fb = _bitmap.Lock())
                {
                    for (int y = 0; y < _frameH; y++)
                        Marshal.Copy(_frame, y * _frameW * 4, fb.Address + y * fb.RowBytes, _frameW * 4);
                }
                _preview.Source = null;
                _preview.Source = _bitmap;
                _placeholder.IsVisible = false;
                Interlocked.Increment(ref _framesShown);
            }
            catch { /* ignore */ }
            finally { Interlocked.Exchange(ref _pending, 0); }
        });
    }

    private void UpdateTexts()
    {
        var label = ((StackPanel)_toggle.Content!).Children[1] as TextBlock;
        if (label != null) label.Text = Loc.T(_session != null ? "CameraStop" : "CameraStart");
        _toggle.IsEnabled = _cameras.Count > 0 && !_busy;

        if (_session == null)
        {
            _preview.Source = null;
            _bitmap = null;
            _placeholder.IsVisible = true;
            _placeholder.Text = _denied ? Loc.T("MacCameraDenied") : _cameras.Count == 0 ? Loc.T("NoCameras") : Loc.T("CameraIdle");
            _info.Text = _status;
        }
        else if (_status.Length > 0)
        {
            _info.Text = _status;
        }
    }
}
