using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Накопители»: состояние дисков (SMART) и тест скорости.</summary>
public sealed class StoragePage : UserControl
{
    private static readonly (string Label, long Bytes)[] Sizes =
    [
        ("256 MiB", 256L << 20),
        ("1 GiB", 1L << 30),
        ("4 GiB", 4L << 30),
    ];

    private readonly StackPanel _banners = new() { Spacing = 12, Margin = new Thickness(0, 0, 0, 12) };
    private readonly StackPanel _left = new() { Spacing = 12 };
    private readonly StackPanel _right = new() { Spacing = 12 };
    private readonly TextBlock _healthStatus = new() { FontSize = 14, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Button _refresh;
    private List<DiskHealth>? _disks;
    private bool _loading;

    // Тест скорости
    private readonly WrapPanel _driveButtons = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _sizeButtons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Button _startBench;
    private readonly TextBlock _benchStatus = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border[,] _cells = new Border[DiskBenchmark.Tests.Length, 2];
    private readonly TextBlock[,] _cellMain = new TextBlock[DiskBenchmark.Tests.Length, 2];
    private readonly TextBlock[,] _cellSub = new TextBlock[DiskBenchmark.Tests.Length, 2];
    private readonly Grid[,] _cellBar = new Grid[DiskBenchmark.Tests.Length, 2];
    private readonly BenchMeasure?[,] _results = new BenchMeasure?[DiskBenchmark.Tests.Length, 2];
    private string? _drive;
    private int _sizeIndex = 1;
    private CancellationTokenSource? _cts;

    public StoragePage()
    {
        _healthStatus.Foreground = Palette.Muted;
        _benchStatus.Foreground = Palette.Muted;

        _refresh = Ui.MakeButton("Refresh", Glyphs.Refresh, "ghost");
        _refresh.VerticalAlignment = VerticalAlignment.Center;
        _refresh.Click += async (_, _) => await LoadHealthAsync();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        DockPanel.SetDock(_refresh, Dock.Right);
        header.Children.Add(_refresh);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge(Glyphs.Storage, 44), Ui.PageTitle("NavStorage", "StorageSubtitle") },
        });

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        Grid.SetColumn(_right, 2);
        columns.Children.Add(_left);
        columns.Children.Add(_right);

        _startBench = Ui.MakeButton("BenchStart", "", "accent");
        _startBench.Click += async (_, _) => await ToggleBenchAsync();

        var benchTitle = Ui.Text("BenchTitle", 20, weight: FontWeight.Medium);
        benchTitle.Margin = new Thickness(0, 24, 0, 4);
        var benchSubtitle = Ui.Text("BenchSubtitle", 13, Palette.Muted);
        benchSubtitle.Margin = new Thickness(0, 0, 0, 12);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, _banners, _healthStatus, columns, benchTitle, benchSubtitle, BuildBenchCard() },
            },
        };

        Loc.Bind(_healthStatus, "StorageLoading");
        Loc.Changed += () => { BuildBanners(); RenderHealth(); RenderBench(); BuildDriveButtons(); };
        AttachedToVisualTree += async (_, _) =>
        {
            BuildBanners();
            BuildDriveButtons();
            if (_disks == null && !_loading) await LoadHealthAsync();
        };
    }

    // ---------- Состояние дисков ----------

    private async Task LoadHealthAsync()
    {
        if (_loading) return;
        _loading = true;
        _refresh.IsEnabled = false;
        _healthStatus.IsVisible = true;
        try
        {
            await SensorService.Instance.OpenAsync();
            _disks = await Task.Run(StorageService.Collect);
        }
        finally
        {
            _loading = false;
            _refresh.IsEnabled = true;
            _healthStatus.IsVisible = false;
        }
        RenderHealth();
        BuildDriveButtons();
    }

    private void RenderHealth()
    {
        _left.Children.Clear();
        _right.Children.Clear();
        if (_disks == null) return;

        int leftRows = 0, rightRows = 0;
        foreach (var d in _disks)
        {
            var section = DiskSection(d);
            var card = Ui.InfoCard(section);
            var weight = section.Rows.Count + 2;
            if (leftRows <= rightRows) { _left.Children.Add(card); leftRows += weight; }
            else { _right.Children.Add(card); rightRows += weight; }
        }
    }

    private static InfoSection DiskSection(DiskHealth d)
    {
        var c = CultureInfo.CurrentCulture;
        var (verdict, reasons) = d.Evaluate();
        var s = new InfoSection(d.Name, Glyphs.Storage);

        s.Add("Verdict", () => Loc.T(verdict switch
        {
            Health.Bad => "VerdictBad",
            Health.Warn => "VerdictWarn",
            _ => "VerdictGood",
        }), verdict == Health.None ? Health.Good : verdict);
        if (reasons.Count > 0)
            s.Add("Reasons", () => string.Join("; ", reasons.Select(Loc.T)));

        s.Add("Type", () => $"{(d.IsSsd ? Loc.T("DiskSsd") : d.MediaType == 3 ? Loc.T("DiskHdd") : Loc.T("Unknown"))}{(d.Bus.Length > 0 ? " · " + d.Bus : "")}");
        if (d.Link is { } link)
            s.Add("Interface", () => link.Text(Loc.T("LinkSupports")) + (link.Degraded ? " · " + Loc.T("LinkSlower") : ""), link.Degraded ? Health.Warn : Health.None);
        if (d.Size > 0) s.Add("Capacity", () => Fmt.DiskSize(d.Size));
        if (d.Volumes.Count > 0) s.Add("Volumes", () => string.Join(", ", d.Volumes));
        s.AddText("SerialNumber", d.Serial);
        s.AddText("Firmware", d.Firmware);
        if (d.WindowsHealth != Health.None)
            s.Add("WindowsHealth", () => Fmt.HealthText(d.WindowsHealth), d.WindowsHealth);

        if (d.Life is double life)
            s.Add("LifeLeft", () => $"{life:0} %", life <= 10 ? Health.Bad : life <= 30 ? Health.Warn : Health.Good);
        if (d.AvailableSpare is double spare)
            s.Add("SpareLeft", () => d.SpareThreshold is double thr && thr > 0 ? $"{spare:0} %  ({Loc.T("Threshold")} {thr:0} %)" : $"{spare:0} %");

        var temp = d.LiveTemperature ?? d.Temperature;
        if (temp is double t)
            s.Add("DiskTemp", () => d.TemperatureMax is double tm ? $"{t:0} °C  ({Loc.T("MaxRecorded")} {tm:0} °C)" : $"{t:0} °C");

        if (d.PowerOnHours is double h && h > 0)
            s.Add("PowerOnHours", () => $"{h.ToString("N0", c)} {Loc.T("UnitHours")}  (≈ {(h / 24).ToString("N0", c)} {Loc.T("UnitDays")})");
        if (d.StartStopCycles is double ss && ss > 0)
            s.Add("PowerCycles", () => ss.ToString("N0", c));
        if (d.DataWrittenGb is double w)
            s.Add("DataWritten", () => TbOrGb(w));
        if (d.DataReadGb is double r)
            s.Add("DataRead", () => TbOrGb(r));

        if (d.ReadErrorsTotal != null || d.WriteErrorsTotal != null)
        {
            var unc = (d.ReadErrorsUncorrected ?? 0) + (d.WriteErrorsUncorrected ?? 0);
            var total = (d.ReadErrorsTotal ?? 0) + (d.WriteErrorsTotal ?? 0);
            s.Add("IoErrors", () => string.Format(Loc.T("IoErrorsFmt"), total.ToString("N0", c), unc.ToString("N0", c)),
                unc > 0 ? Health.Warn : Health.Good);
        }
        return s;
    }

    private static string TbOrGb(double gb) =>
        gb >= 1000 ? $"{gb / 1000:0.00} {Loc.T("UnitTB")}" : $"{gb:0} {Loc.T("UnitGB")}";

    private void BuildBanners()
    {
        _banners.Children.Clear();
        if (!OperatingSystem.IsWindows() || SensorService.IsAdmin) return;

        var b = Ui.MakeButton("RestartAdmin", "", "ghost");
        b.VerticalAlignment = VerticalAlignment.Center;
        b.Click += (_, _) =>
        {
            if (SensorService.RestartAsAdmin())
                (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        };
        var title = Ui.Text("BannerStorageTitle", 15, new SolidColorBrush(Palette.WarnColor), FontWeight.Medium);
        var text = Ui.Text("BannerStorageText", 13, Palette.Muted);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var info = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 16, 0), Children = { title, text } };
        Grid.SetColumn(b, 1);
        grid.Children.Add(info);
        grid.Children.Add(b);
        var card = Ui.Card(grid);
        card.BorderBrush = new SolidColorBrush(Palette.WarnColor, 0.6);
        card.Background = new SolidColorBrush(Palette.WarnColor, 0.07);
        _banners.Children.Add(card);
    }

    // ---------- Тест скорости ----------

    private Control BuildBenchCard()
    {
        // Выбор диска и размера
        var driveLabel = Ui.Text("BenchDrive", 13, Palette.Muted);
        driveLabel.VerticalAlignment = VerticalAlignment.Center;
        driveLabel.Width = 110;
        var sizeLabel = Ui.Text("BenchSize", 13, Palette.Muted);
        sizeLabel.VerticalAlignment = VerticalAlignment.Center;
        sizeLabel.Width = 110;

        for (int i = 0; i < Sizes.Length; i++)
        {
            var index = i;
            var b = new Button { Content = Sizes[i].Label };
            b.Classes.Add("pill");
            Ui.SetClass(b, "active", i == _sizeIndex);
            b.Click += (_, _) =>
            {
                if (_cts != null) return;
                _sizeIndex = index;
                foreach (var c in _sizeButtons.Children.OfType<Button>()) Ui.SetClass(c, "active", ReferenceEquals(c, b));
            };
            _sizeButtons.Children.Add(b);
        }

        var controls = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new DockPanel { Children = { driveLabel, _driveButtons } },
                new StackPanel { Orientation = Orientation.Horizontal, Children = { sizeLabel, _sizeButtons } },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 16,
                    Margin = new Thickness(0, 6, 0, 0),
                    Children = { _startBench, _benchStatus },
                },
            },
        };

        // Таблица результатов
        var table = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("160,*,*"),
            Margin = new Thickness(0, 16, 0, 0),
        };
        for (int r = 0; r <= DiskBenchmark.Tests.Length; r++)
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        var readHead = Ui.Text("BenchRead", 13, Palette.Muted, FontWeight.Medium);
        var writeHead = Ui.Text("BenchWrite", 13, Palette.Muted, FontWeight.Medium);
        readHead.Margin = writeHead.Margin = new Thickness(12, 0, 0, 8);
        Grid.SetColumn(readHead, 1);
        Grid.SetColumn(writeHead, 2);
        table.Children.Add(readHead);
        table.Children.Add(writeHead);

        for (int i = 0; i < DiskBenchmark.Tests.Length; i++)
        {
            var label = new TextBlock
            {
                Text = DiskBenchmark.Tests[i].Id,
                FontSize = 13,
                FontFamily = Palette.Mono,
                Foreground = Palette.Text,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(label, i + 1);
            table.Children.Add(label);

            for (int w = 0; w < 2; w++)
            {
                // Строка таблицы: значение, подпись и тонкая полоса относительно лучшего результата прогона
                var main = new TextBlock { FontSize = 20, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono };
                var sub = new TextBlock { FontSize = 12, Foreground = Palette.Dim, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 2) };
                var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { main, sub } };
                var bar = new Grid
                {
                    Height = 4,
                    ColumnDefinitions = new ColumnDefinitions("0*,1*"),
                    Children = { new Border { Background = new SolidColorBrush(Palette.TextColor, 0.6), CornerRadius = new CornerRadius(2) } },
                };
                var track = new Border { Background = Palette.Raised, CornerRadius = new CornerRadius(2), Child = bar };
                var cell = new Border
                {
                    Margin = new Thickness(4, 0),
                    Padding = new Thickness(8, 12),
                    CornerRadius = new CornerRadius(8),
                    Child = new StackPanel { Spacing = 8, Children = { head, track } },
                };
                _cells[i, w] = cell;
                _cellMain[i, w] = main;
                _cellSub[i, w] = sub;
                _cellBar[i, w] = bar;
                Grid.SetRow(cell, i + 1);
                Grid.SetColumn(cell, w + 1);
                table.Children.Add(cell);
            }
        }

        var note = Ui.Text("BenchNote", 12, Palette.Dim);
        note.Margin = new Thickness(0, 12, 0, 0);

        RenderBench();
        return Ui.Card(new StackPanel { Children = { controls, table, note } });
    }

    /// <summary>
    /// В macOS и Linux DriveInfo перечисляет и служебные разделы (/System/Volumes/…, /boot, /snap…).
    /// Оставляем системный раздел и подключённые пользователем диски.
    /// </summary>
    private static bool UserMount(DriveInfo d)
    {
        if (OperatingSystem.IsWindows()) return true;
        try { if (d.TotalSize < 1L << 30) return false; } catch { return false; }
        var n = d.Name;
        return n == "/"
            || (OperatingSystem.IsMacOS() && n.StartsWith("/Volumes/", StringComparison.Ordinal))
            || (OperatingSystem.IsLinux() && (n.StartsWith("/media/", StringComparison.Ordinal) || n.StartsWith("/run/media/", StringComparison.Ordinal)
                || n.StartsWith("/mnt/", StringComparison.Ordinal) || n == "/home"));
    }

    private void BuildDriveButtons()
    {
        _driveButtons.Children.Clear();
        var drives = DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable && UserMount(d))
            .ToList();
        if (_drive == null || drives.All(d => d.Name != _drive)) _drive = drives.FirstOrDefault()?.Name;

        foreach (var d in drives)
        {
            var name = d.Name;
            var letter = name.TrimEnd('\\');
            // Какой физический накопитель стоит за буквой раздела
            var disk = _disks?.FirstOrDefault(x => x.Volumes.Contains(letter, StringComparer.OrdinalIgnoreCase))?.Name;
            var title = new TextBlock
            {
                Text = disk != null ? $"{letter}  ·  {disk}" : letter,
                FontSize = 13,
                FontWeight = FontWeight.Medium,
            };
            var free = new TextBlock
            {
                Text = string.Format(Loc.T("FreeOfFmt"), Fmt.DiskSize(d.AvailableFreeSpace), Fmt.DiskSize(d.TotalSize)),
                FontSize = 11,
                Opacity = 0.75,
            };
            var b = new Button { Content = new StackPanel { Spacing = 1, Children = { title, free } } };
            ToolTip.SetTip(b, string.IsNullOrEmpty(d.VolumeLabel) ? letter : $"{letter} {d.VolumeLabel}");
            b.Classes.Add("pill");
            b.Margin = new Thickness(0, 0, 8, 8);
            Ui.SetClass(b, "active", name == _drive);
            b.Click += (_, _) =>
            {
                if (_cts != null) return;
                _drive = name;
                foreach (var c in _driveButtons.Children.OfType<Button>()) Ui.SetClass(c, "active", ReferenceEquals(c, b));
            };
            _driveButtons.Children.Add(b);
        }
    }

    private int _runningIndex = -1;
    private bool _runningWrite;

    private void RenderBench()
    {
        for (int i = 0; i < DiskBenchmark.Tests.Length; i++)
            for (int w = 0; w < 2; w++)
            {
                var cell = _cells[i, w];
                if (cell == null) continue;
                var active = _cts != null && _runningIndex == i && _runningWrite == (w == 1);
                cell.Background = active ? Palette.Raised : Brushes.Transparent;
                double best = 0;
                foreach (var r in _results) if (r != null) best = Math.Max(best, r.MBps);
                double f = _results[i, w] is { } rr && best > 0 ? Math.Clamp(rr.MBps / best, 0.005, 1) : 0;
                var bar = _cellBar[i, w];
                bar.ColumnDefinitions[0].Width = new GridLength(f, GridUnitType.Star);
                bar.ColumnDefinitions[1].Width = new GridLength(1 - f, GridUnitType.Star);
                // Акцент — только у последовательного чтения, главной цифры накопителя
                if (bar.Children[0] is Border fill)
                    fill.Background = i == 0 && w == 0 ? Palette.Accent : new SolidColorBrush(Palette.TextColor, 0.6);

                var m = _results[i, w];
                if (m == null)
                {
                    _cellMain[i, w].Text = active ? "…" : "—";
                    _cellMain[i, w].Foreground = Palette.Dim;
                    _cellSub[i, w].Text = Loc.T("UnitMBsLong");
                }

                else
                {
                    _cellMain[i, w].Text = m.MBps.ToString(m.MBps >= 100 ? "N0" : "N2", CultureInfo.CurrentCulture);
                    _cellMain[i, w].Foreground = Palette.Text;
                    _cellSub[i, w].Text = DiskBenchmark.Tests[i].Random
                        ? $"{m.Iops.ToString("N0", CultureInfo.CurrentCulture)} IOPS · {m.LatencyUs:0} µs"
                        : Loc.T("UnitMBsLong");
                }
            }
        var label = ((StackPanel)_startBench.Content!).Children[1] as TextBlock;
        if (label != null) label.Text = Loc.T(_cts != null ? "BenchStop" : "BenchStart");
    }

    private async Task ToggleBenchAsync()
    {
        if (_cts != null)
        {
            _cts.Cancel();
            return;
        }
        if (_drive == null) return;

        var size = Sizes[_sizeIndex].Bytes;
        var drive = new DriveInfo(_drive);
        if (drive.AvailableFreeSpace < size + (256L << 20))
        {
            _benchStatus.Text = Loc.T("BenchNoSpace");
            return;
        }

        Array.Clear(_results);
        _cts = new CancellationTokenSource();
        _runningIndex = -1;
        RenderBench();

        var root = _drive;
        var ct = _cts.Token;
        var collected = new BenchMeasure?[DiskBenchmark.Tests.Length, 2];
        try
        {
            await Task.Run(() => DiskBenchmark.RunAsync(
                root, size, TimeSpan.FromSeconds(5),
                prepare: p => Dispatcher.UIThread.Post(() => _benchStatus.Text = $"{Loc.T("BenchPreparing")} {p * 100:0} %"),
                running: (i, w) => Dispatcher.UIThread.Post(() =>
                {
                    _runningIndex = i;
                    _runningWrite = w;
                    _benchStatus.Text = $"{Loc.T(w ? "BenchWrite" : "BenchRead")}: {DiskBenchmark.Tests[i].Id}…";
                    RenderBench();
                }),
                result: (i, w, m) =>
                {
                    collected[i, w ? 1 : 0] = m;
                    Dispatcher.UIThread.Post(() =>
                    {
                        _results[i, w ? 1 : 0] = m;
                        RenderBench();
                    });
                },
                ct), ct);
            _benchStatus.Text = Loc.T("BenchDone");

            // Полный прогон запоминаем для отправки в рейтинг (без буквы раздела — только модель диска).
            var letter = root.TrimEnd('\\');
            DiskRunStore.Last = new DiskRun(
                _disks?.FirstOrDefault(x => x.Volumes.Contains(letter, StringComparer.OrdinalIgnoreCase))?.Name,
                (int)(size >> 20),
                collected);
        }
        catch (OperationCanceledException)
        {
            _benchStatus.Text = Loc.T("BenchCancelled");
        }
        catch (UnauthorizedAccessException)
        {
            _benchStatus.Text = Loc.T("BenchNoAccess");
        }
        catch (Exception ex)
        {
            _benchStatus.Text = $"{Loc.T("BenchError")}: {ex.Message}";
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _runningIndex = -1;
            RenderBench();
            BuildDriveButtons();
        }
    }
}
