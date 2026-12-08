using System.Globalization;

namespace ProLootTester.Bench3D;

public enum GfxApi { D3D11, D3D12, Vulkan, Metal }

/// <summary>Пресет качества: разрешение отрисовки и всё, что нагружает видеокарту.</summary>
public sealed record BenchPreset(
    string Id,
    int Width,
    int Height,
    int ShadowSize,      // сторона карты теней
    int ShadowTaps,      // выборок на пиксель при мягких тенях
    int Lights,          // точечных источников света на каждый пиксель
    int TextureSize,     // сторона текстур материалов (создаются видеокартой)
    float Density,       // множитель числа объектов сцены
    int Chunks)          // уникальных вариантов материалов — основной расход видеопамяти
{
    public static readonly BenchPreset[] All =
    [
        new("1080p-medium", 1920, 1080, 2048, 8, 48, 1024, 0.6f, 2),
        new("1080p-high", 1920, 1080, 4096, 16, 96, 2048, 1f, 4),
        new("1440p-high", 2560, 1440, 4096, 16, 96, 2048, 1f, 6),
        new("4k-optimized", 3840, 2160, 4096, 16, 128, 4096, 1f, 3),
        new("8k-optimized", 7680, 4320, 4096, 16, 128, 4096, 1f, 4),
        new("vram-16", 3840, 2160, 8192, 24, 192, 4096, 1f, 7),
    ];

    /// <summary>Оценка занятой видеопамяти, байт: варианты материалов, цели отрисовки, тени, исходные текстуры.</summary>
    public ulong VramEstimate()
    {
        ulong tex = MaterialVariants.BytesPerChunk(TextureSize, 8) * (ulong)Chunks;
        ulong src = MaterialVariants.BytesPerChunk(1024, 8);
        ulong targets = (ulong)Width * (ulong)Height * (8 + 4 + 4);   // HDR + глубина + снимок/вывод
        ulong shadow = (ulong)ShadowSize * (ulong)ShadowSize * 4;
        return tex + src + targets + shadow + 64UL * 1024 * 1024;     // + сетки, буферы, запас
    }

    public static BenchPreset Get(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[1];
}

/// <summary>Параметры запуска игрового теста (командная строка: --bench3d ...).</summary>
public sealed class BenchOptions
{
    public GfxApi Api = OperatingSystem.IsMacOS() ? GfxApi.Metal : OperatingSystem.IsWindows() ? GfxApi.D3D12 : GfxApi.Vulkan;
    public BenchPreset Preset = BenchPreset.All[1];
    public double Duration = 45;          // секунд пролёта
    public bool Windowed;                  // окно вместо полного экрана
    public int WindowWidth = 1280, WindowHeight = 720;
    public int? MaxFrames;                 // самопроверка: остановиться после N кадров
    public string? Screenshot;             // самопроверка: сохранить кадр в PNG
    public float ShotAt = 0.29f;           // момент маршрута для снимка (0..1)
    public string Output = Path.Combine(Path.GetTempPath(), "proloot-bench3d.json");
    public bool AllowSoftware;             // самопроверка без видеокарты (WARP, lavapipe)
    public bool Overlay = true;            // панель показателей поверх кадра
    public bool ShotOverlay;               // самопроверка: панель и на снимке
    public string Lang = "ru";             // язык подписей панели

    public static BenchOptions Parse(string[] args)
    {
        var o = new BenchOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (args[i])
            {
                case "--api":
                    o.Api = Next().ToLowerInvariant() switch
                    {
                        "dx11" or "d3d11" => GfxApi.D3D11,
                        "dx12" or "d3d12" => GfxApi.D3D12,
                        "vulkan" or "vk" => GfxApi.Vulkan,
                        "metal" => GfxApi.Metal,
                        _ => o.Api,
                    };
                    break;
                case "--preset": o.Preset = BenchPreset.Get(Next()); break;
                case "--duration": o.Duration = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--windowed": o.Windowed = true; break;
                case "--size":
                    var wh = Next().Split('x');
                    o.WindowWidth = int.Parse(wh[0], CultureInfo.InvariantCulture);
                    o.WindowHeight = int.Parse(wh[1], CultureInfo.InvariantCulture);
                    break;
                case "--frames": o.MaxFrames = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--screenshot": o.Screenshot = Next(); break;
                case "--shot-at": o.ShotAt = float.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--out": o.Output = Next(); break;
                case "--software": o.AllowSoftware = true; break;
                case "--no-overlay": o.Overlay = false; break;
                case "--shot-overlay": o.ShotOverlay = true; break;
                case "--lang": o.Lang = Next(); break;
            }
        }
        return o;
    }

    public static string ApiName(GfxApi api) => api switch
    {
        GfxApi.D3D11 => "DirectX 11",
        GfxApi.D3D12 => "DirectX 12",
        GfxApi.Vulkan => "Vulkan",
        _ => "Metal",
    };

    public static string ApiArg(GfxApi api) => api switch
    {
        GfxApi.D3D11 => "dx11",
        GfxApi.D3D12 => "dx12",
        GfxApi.Vulkan => "vulkan",
        _ => "metal",
    };

    /// <summary>Какие API есть на этой системе.</summary>
    public static GfxApi[] Available() =>
        OperatingSystem.IsWindows() ? [GfxApi.D3D11, GfxApi.D3D12, GfxApi.Vulkan]
        : OperatingSystem.IsMacOS() ? [GfxApi.Metal]
        : [GfxApi.Vulkan];
}
