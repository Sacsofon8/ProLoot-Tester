namespace ProLootTester.Bench3D;

/// <summary>Окно, в которое рисует тест: дескрипторы для каждой системы.</summary>
public sealed record NativeWindow(
    IntPtr Hwnd = default, IntPtr Hinstance = default,
    IntPtr X11Display = default, ulong X11Window = 0,
    IntPtr WaylandDisplay = default, IntPtr WaylandSurface = default,
    IntPtr MetalLayer = default);

/// <summary>
/// Отрисовка сцены в одном из API. Проходы одинаковые во всех реализациях:
/// тени от солнца → небо и сцена в HDR → пост-обработка в окно.
/// </summary>
public interface IRenderer : IDisposable
{
    string AdapterName { get; }
    ulong VideoMemory { get; }
    /// <summary>Окно само переводит цвет в sRGB (тогда шейдер гамму не применяет).</summary>
    bool OutputSrgb { get; }

    void Init(NativeWindow window, int outWidth, int outHeight, BenchPreset preset, bool allowSoftware);
    /// <summary>Текстура панели показателей (RGBA8, предумноженная прозрачность). Вызывается до Upload.</summary>
    void ConfigureOverlay(int width, int height);
    /// <summary>Новое содержимое панели; применяется к следующему кадру.</summary>
    void UpdateOverlay(byte[] rgba);
    void Upload(Scene scene);
    void Render(in FrameConstants frame);

    /// <summary>Последний кадр после пост-обработки, RGBA8 (для самопроверки).</summary>
    byte[] Screenshot(in FrameConstants frame, out int width, out int height);
}
