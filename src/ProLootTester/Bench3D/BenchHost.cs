using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProLootTester.Services.Input;

namespace ProLootTester.Bench3D;

/// <summary>
/// Процесс игрового теста: окно SDL на весь экран, пролёт камеры, замер каждого кадра, результат в JSON.
/// Запускается из ProLoot Tester той же программой с ключом --bench3d (отдельный процесс: окно и
/// графика не мешают основному интерфейсу, а сбой драйвера не роняет программу).
/// </summary>
public static unsafe class BenchHost
{
    public const double WarmupSeconds = 2;

    /// <summary>Отладочная строка в stderr: по ней в журнале сборки видно, на каком шаге упал запуск.</summary>
    internal static void Trace(string msg)
    {
        try { Console.Error.WriteLine("bench3d: " + msg); Console.Error.Flush(); } catch { }
    }

    public static int Run(string[] args)
    {
        var o = BenchOptions.Parse(args);
        var result = new JsonObject
        {
            ["methodology"] = "3d-1",
            ["api"] = BenchOptions.ApiArg(o.Api),
            ["api_name"] = BenchOptions.ApiName(o.Api),
            ["preset"] = o.Preset.Id,
            ["width"] = o.Preset.Width,
            ["height"] = o.Preset.Height,
        };
        IntPtr window = 0;
        IRenderer? renderer = null;
        try
        {
            Sdl.Load();
            Sdl.SDL_SetHint("SDL_WINDOWS_DPI_AWARENESS", "permonitorv2");
            Sdl.SDL_SetHint("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS", "0");
            if (Sdl.SDL_Init(Sdl.InitVideo | Sdl.InitEvents) != 0) throw new InvalidOperationException("SDL: " + Sdl.Error());

            uint flags = Sdl.WindowShown | Sdl.WindowAllowHighDpi | (o.Windowed ? 0 : Sdl.WindowFullscreenDesktop);
            if (o.Api == GfxApi.Metal) flags |= Sdl.WindowMetal;
            window = Sdl.SDL_CreateWindow("ProLoot Tester — 3D", Sdl.WindowPosCentered, Sdl.WindowPosCentered, o.WindowWidth, o.WindowHeight, flags);
            if (window == 0) throw new InvalidOperationException("SDL window: " + Sdl.Error());
            Sdl.SDL_ShowCursor(0);

            var native = Native(window, o.Api, out int outW, out int outH);

            var scene = Scene.Build(o.Preset);
            renderer = o.Api == GfxApi.D3D11 ? CreateD3D11() : o.Api == GfxApi.D3D12 ? CreateD3D12() : new WgpuRenderer(o.Api);
            renderer.Init(native, outW, outH, o.Preset, o.AllowSoftware);
            Trace("init ok: " + renderer.AdapterName);
            // Хватит ли видеопамяти на пресет: иначе драйвер уйдёт в системную память и результат будет нечестным
            ulong need = o.Preset.VramEstimate();
            const double GiB = 1024.0 * 1024 * 1024;
            result["vram_estimate_mb"] = need / (1024 * 1024);
            if (renderer.VideoMemory > 0 && need > renderer.VideoMemory * 1.02 && !o.AllowSoftware)
                throw new InvalidOperationException($"Пресету нужно около {need / GiB:0.0} ГБ видеопамяти, у видеокарты {renderer.VideoMemory / GiB:0.0} ГБ. Выберите пресет попроще.");
            // Панель показателей в реальном времени
            OverlayPainter? painter = o.Overlay ? new OverlayPainter(outH, o.Lang) : null;
            if (painter != null) renderer.ConfigureOverlay(painter.Width, painter.Height);
            OverlaySensors.StartListening();
            renderer.Upload(scene);
            Trace("upload ok");
            result["adapter"] = renderer.AdapterName;
            result["objects"] = scene.Instances.Length;
            result["lights"] = scene.Lights.Length;

            var frameTimes = new List<double>(20000);
            var clock = Stopwatch.StartNew();
            double last = 0;
            int frame = 0;
            bool aborted = false;
            var ev = stackalloc byte[64];
            FrameConstants fc = default;
            double nextOverlay = 0, windowStart = 0, windowMaxMs = 0;
            int windowFrames = 0;
            Task<byte[]>? painting = null;
            float margin = MathF.Round(16 * Math.Clamp(outH / 1080f, 0.75f, 2.5f));
            var overlayRect = painter != null ? new System.Numerics.Vector4(margin, margin, margin + painter.Width, margin + painter.Height) : default;
            while (true)
            {
                while (Sdl.SDL_PollEvent(ev) != 0)
                {
                    var type = *(uint*)ev;
                    // SDL_QUIT или Esc
                    if (type == 0x100 || (type == 0x300 && *(int*)(ev + 16) == 41)) aborted = true;
                }
                if (aborted) break;

                double now = clock.Elapsed.TotalSeconds;
                float t = o.MaxFrames is int mf ? frame / (float)Math.Max(1, mf - 1) : (float)(now / o.Duration);
                if (t > 1) break;
                fc = scene.Frame(t, (float)now, o.Preset.Width, o.Preset.Height, outW, outH, o.Preset, renderer.OutputSrgb);
                if (painting is { IsCompleted: true })
                {
                    if (painting.IsCompletedSuccessfully) renderer.UpdateOverlay(painting.Result);
                    painting = null;
                }
                if (painter != null && painting == null && now >= nextOverlay)
                {
                    // 4 раза в секунду; рисуем в фоне, чтобы не сбивать время кадров
                    double span = now - windowStart;
                    double fps = span > 0 && windowFrames > 0 ? windowFrames / span : 0;
                    var times = frameTimes.ToArray();
                    var sensors = OverlaySensors.Latest;
                    painter.PushFrameTime(windowMaxMs);
                    painting = Task.Run(() => painter.Paint(BenchOptions.ApiName(o.Api), fps, fps > 0 ? 1000 / fps : 0, OnePercentLow(times), sensors));
                    windowStart = now;
                    windowFrames = 0;
                    windowMaxMs = 0;
                    nextOverlay = now + 0.25;
                }
                fc.Overlay = overlayRect;
                renderer.Render(fc);
                if (frame == 0) Trace("first frame ok");
                frame++;
                double after = clock.Elapsed.TotalSeconds;
                if (now >= WarmupSeconds || o.MaxFrames != null) frameTimes.Add(after - last);
                windowMaxMs = Math.Max(windowMaxMs, (after - last) * 1000);
                windowFrames++;
                last = after;
                if (o.MaxFrames is int max && frame >= max) break;
            }

            try { painting?.Wait(); } catch { /* ignore */ }
            result["aborted"] = aborted;
            Stats(result, frameTimes);
            if (o.Screenshot != null)
            {
                // Снимок — в «характерный» момент маршрута (центр города), а не в последнем кадре
                var shot = scene.Frame(o.ShotAt, (float)(o.ShotAt * o.Duration), o.Preset.Width, o.Preset.Height, outW, outH, o.Preset, renderer.OutputSrgb);
                if (o.ShotOverlay && painter != null)
                {
                    var avg = frameTimes.Count > 0 ? frameTimes.Count / frameTimes.Sum() : 0;
                    renderer.UpdateOverlay(painter.Paint(BenchOptions.ApiName(o.Api), avg, avg > 0 ? 1000 / avg : 0, OnePercentLow(frameTimes.ToArray()), OverlaySensors.Latest));
                    shot.Overlay = overlayRect;
                }
                var px = renderer.Screenshot(shot, out var w, out var h);
                Png.Save(o.Screenshot, px, w, h);
                if (o.ShotOverlay && painter != null)
                {
                    // Панель отдельно в полном размере — для проверки читаемости
                    int ox = (int)overlayRect.X, oy = (int)overlayRect.Y, ow = Math.Min(painter.Width, w - ox), oh = Math.Min(painter.Height, h - oy);
                    var crop = new byte[ow * oh * 4];
                    for (int y = 0; y < oh; y++) Array.Copy(px, ((oy + y) * w + ox) * 4, crop, y * ow * 4, ow * 4);
                    Png.Save(Path.ChangeExtension(o.Screenshot, ".overlay.png"), crop, ow, oh);
                }
                // Уменьшенная копия (в 4 раза) — для журнала сборки
                int tw = w / 4, th = h / 4;
                var thumb = new byte[tw * th * 4];
                for (int y = 0; y < th; y++)
                    for (int x = 0; x < tw; x++)
                        for (int c = 0; c < 4; c++)
                        {
                            int sum = 0;
                            for (int dy = 0; dy < 4; dy++)
                                for (int dx = 0; dx < 4; dx++) sum += px[((y * 4 + dy) * w + x * 4 + dx) * 4 + c];
                            thumb[(y * tw + x) * 4 + c] = (byte)(sum / 16);
                        }
                Png.Save(Path.ChangeExtension(o.Screenshot, ".thumb.png"), thumb, tw, th);
                result["screenshot"] = o.Screenshot;
            }
            result["ok"] = !aborted;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["error"] = ex.Message;
            result["error_detail"] = ex.ToString();
        }
        finally
        {
            try { renderer?.Dispose(); } catch { /* ignore */ }
            if (window != 0) Sdl.SDL_DestroyWindow(window);
            try { Sdl.SDL_Quit(); } catch { /* ignore */ }
        }
        var json = result.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(o.Output, json);
        Console.WriteLine(json);
        return result["ok"]?.GetValue<bool>() == true ? 0 : 1;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IRenderer CreateD3D11() => new D3D11Renderer();

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IRenderer CreateD3D12() => new D3D12Renderer();

    /// <summary>Дескрипторы окна для графического API и размер в пикселях.</summary>
    private static NativeWindow Native(IntPtr window, GfxApi api, out int w, out int h)
    {
        int pw, ph;
        Sdl.SDL_GetWindowSizeInPixels(window, &pw, &ph);
        w = pw;
        h = ph;
        if (api == GfxApi.Metal)
        {
            var view = Sdl.SDL_Metal_CreateView(window);
            Sdl.SDL_Metal_GetDrawableSize(window, &pw, &ph);
            w = pw;
            h = ph;
            return new NativeWindow(MetalLayer: Sdl.SDL_Metal_GetLayer(view));
        }
        var info = stackalloc byte[256];
        new Span<byte>(info, 256).Clear();
        Sdl.SDL_GetVersion(info);
        if (Sdl.SDL_GetWindowWMInfo(window, info) == 0) throw new InvalidOperationException("SDL_GetWindowWMInfo: " + Sdl.Error());
        var subsystem = *(int*)(info + 4);
        var u = info + 8;
        return subsystem switch
        {
            1 => new NativeWindow(Hwnd: *(IntPtr*)u, Hinstance: *(IntPtr*)(u + 16)),
            2 => new NativeWindow(X11Display: *(IntPtr*)u, X11Window: *(ulong*)(u + 8)),
            6 => new NativeWindow(WaylandDisplay: *(IntPtr*)u, WaylandSurface: *(IntPtr*)(u + 8)),
            _ => throw new InvalidOperationException($"Unsupported window system {subsystem}"),
        };
    }

    /// <summary>FPS: средний, минимум и максимум, 1% и 0,1% low, рывки, баллы, график по 0,5 с.</summary>
    /// <summary>1% low: средний FPS по самому медленному 1% кадров.</summary>
    private static double OnePercentLow(double[] sorted)
    {
        if (sorted.Length < 20) return 0;
        Array.Sort(sorted);
        int n = Math.Max(1, sorted.Length / 100);
        double sum = 0;
        for (int i = sorted.Length - n; i < sorted.Length; i++) sum += sorted[i];
        return n / sum;
    }

    private static void Stats(JsonObject r, List<double> times)
    {
        if (times.Count < 2) return;
        var total = times.Sum();
        var sorted = times.OrderByDescending(x => x).ToList();
        double Low(double share)
        {
            int n = Math.Max(1, (int)Math.Round(times.Count * share));
            return n / sorted.Take(n).Sum();
        }
        var median = sorted[sorted.Count / 2];
        var avg = times.Count / total;
        r["frames"] = times.Count;
        r["seconds"] = Math.Round(total, 2);
        r["fps_avg"] = Math.Round(avg, 1);
        r["fps_min"] = Math.Round(1 / sorted[0], 1);
        r["fps_max"] = Math.Round(1 / sorted[^1], 1);
        r["fps_1low"] = Math.Round(Low(0.01), 1);
        r["fps_01low"] = Math.Round(Low(0.001), 1);
        r["frametime_median_ms"] = Math.Round(median * 1000, 2);
        r["stutters"] = times.Count(x => x > median * 2.5 && x > 0.02);
        r["score"] = (int)Math.Round(avg * 100);

        // График: средний FPS каждые полсекунды
        var graph = new JsonArray();
        double acc = 0;
        int cnt = 0;
        foreach (var t in times)
        {
            acc += t;
            cnt++;
            if (acc >= 0.5)
            {
                graph.Add(Math.Round(cnt / acc, 1));
                acc = 0;
                cnt = 0;
            }
        }
        r["fps_graph"] = graph;
    }
}
