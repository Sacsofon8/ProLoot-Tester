using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FlashCap;
using ProLootTester.Localization;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Камеры»: живое изображение с выбранной камеры (FlashCap), замер частоты кадров.</summary>
public sealed class CameraPage : UserControl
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
    };
    private readonly TextBlock _info = new() { FontSize = 13 };
    private readonly DispatcherTimer _fpsTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private List<CaptureDeviceDescriptor> _cameras = [];
    private VideoCharacteristics[] _characteristics = [];
    private int _cameraIndex;
    private CaptureDevice? _device;
    private int _pending;
    private int _framesShown;
    private int _framesArrived;
    private string _status = "";
    private bool _busy;

    public CameraPage()
    {
        _placeholder.Foreground = Palette.Dim;
        _info.Foreground = Palette.Muted;

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 24),
            Children = { Ui.IconBadge(Glyphs.Camera, 44), Ui.PageTitle("NavCameras", "CamerasSubtitle") },
        };

        _toggle = Ui.MakeButton("CameraStart", "", "accent");
        _toggle.Click += async (_, _) =>
        {
            if (_device != null) await StopAsync();
            else await StartAsync();
        };
        _modes.SelectionChanged += async (_, _) =>
        {
            if (_device != null) { await StopAsync(); await StartAsync(); }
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
        note.Margin = new Thickness(2, 12, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, Ui.Card(controls), note },
            },
        };

        _fpsTimer.Tick += (_, _) =>
        {
            var shown = Interlocked.Exchange(ref _framesShown, 0);
            var arrived = Interlocked.Exchange(ref _framesArrived, 0);
            if (_device != null) _info.Text = string.Format(Loc.T("CameraFpsFmt"), arrived, shown);
        };
        Loc.Changed += UpdateTexts;

        AttachedToVisualTree += (_, _) => LoadCameras();
        DetachedFromVisualTree += async (_, _) => await StopAsync();
        UpdateTexts();
    }

    // ---------- Список камер ----------

    private void LoadCameras()
    {
        if (_device != null) return;
        try
        {
            var devices = new CaptureDevices();
            _cameras = devices.EnumerateDescriptors()
                // VFW-драйвер дублирует камеры DirectShow, скрываем его
                .Where(d => !d.Name.Contains("WDM Image Capture", StringComparison.OrdinalIgnoreCase))
                .Where(d => d.Characteristics.Any(c => c.PixelFormat != PixelFormats.Unknown))
                .GroupBy(d => d.Name)
                .Select(g => g.First())
                .ToList();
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
                var wasRunning = _device != null;
                await StopAsync();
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
            _characteristics = [];
            _modes.ItemsSource = null;
            return;
        }

        // Самые крупные режимы сверху; по умолчанию — лучший не больше Full HD.
        _characteristics = _cameras[_cameraIndex].Characteristics
            .Where(c => c.PixelFormat != PixelFormats.Unknown)
            .GroupBy(c => c.ToString())
            .Select(g => g.First())
            .OrderByDescending(c => c.Width * c.Height)
            .ToArray();
        _modes.ItemsSource = _characteristics.Select(c => c.ToString()).ToList();
        var preferred = Array.FindIndex(_characteristics, c => c.Width <= 1920 && c.Height <= 1080);
        _modes.SelectedIndex = preferred >= 0 ? preferred : 0;
    }

    // ---------- Захват ----------

    private async Task StartAsync()
    {
        if (_busy || _device != null || _cameras.Count == 0) return;
        var modeIndex = _modes.SelectedIndex;
        if (modeIndex < 0 || modeIndex >= _characteristics.Length) return;

        _busy = true;
        _status = Loc.T("CameraOpening");
        UpdateTexts();
        try
        {
            var descriptor = _cameras[_cameraIndex];
            var mode = _characteristics[modeIndex];
            _device = await descriptor.OpenAsync(mode, OnFrame);
            await _device.StartAsync();
            _status = "";
            _fpsTimer.Start();
        }
        catch (Exception ex)
        {
            _device?.Dispose();
            _device = null;
            _status = $"{Loc.T("CameraError")}: {ex.Message}";
        }
        finally
        {
            _busy = false;
            UpdateTexts();
        }
    }

    private async Task StopAsync()
    {
        var device = _device;
        if (device == null) return;
        _device = null;
        _fpsTimer.Stop();
        try { await device.StopAsync(); } catch { /* ignore */ }
        device.Dispose();
        _status = "";
        UpdateTexts();
    }

    /// <summary>Кадр пришёл из потока захвата. Если предыдущий ещё не показан — пропускаем.</summary>
    private void OnFrame(PixelBufferScope scope)
    {
        Interlocked.Increment(ref _framesArrived);
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;

        byte[] image;
        try { image = scope.Buffer.CopyImage(); }
        catch { Interlocked.Exchange(ref _pending, 0); return; }

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_device == null) return;
                using var stream = new MemoryStream(image);
                var bitmap = new Bitmap(stream);
                var old = _preview.Source as Bitmap;
                _preview.Source = bitmap;
                old?.Dispose();
                _placeholder.IsVisible = false;
                Interlocked.Increment(ref _framesShown);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            finally
            {
                Interlocked.Exchange(ref _pending, 0);
            }
        });
    }

    private void UpdateTexts()
    {
        var label = ((StackPanel)_toggle.Content!).Children[1] as TextBlock;
        if (label != null) label.Text = Loc.T(_device != null ? "CameraStop" : "CameraStart");
        _toggle.IsEnabled = _cameras.Count > 0 && !_busy;

        if (_device == null)
        {
            var old = _preview.Source as Bitmap;
            _preview.Source = null;
            old?.Dispose();
            _placeholder.IsVisible = true;
            _placeholder.Text = _cameras.Count == 0 ? Loc.T("NoCameras") : Loc.T("CameraIdle");
            _info.Text = _status;
        }
        else if (_status.Length > 0)
        {
            _info.Text = _status;
        }
    }
}
