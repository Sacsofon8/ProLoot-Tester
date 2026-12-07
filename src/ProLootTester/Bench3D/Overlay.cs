using System.Globalization;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace ProLootTester.Bench3D;

/// <summary>
/// Показатели видеокарты от основного окна программы: оно опрашивает датчики
/// и раз в полсекунды присылает строку JSON во входной поток теста.
/// </summary>
public sealed class OverlaySensors
{
    public float? Load, VramUsedMb, VramTotalMb, Temp, HotSpot, MemTemp, Power, Clock, MemClock, Fan;

    private static volatile OverlaySensors? _latest;
    public static OverlaySensors? Latest => _latest;

    /// <summary>Читает входной поток в фоне, если его перенаправило основное окно.</summary>
    public static void StartListening()
    {
        if (!Console.IsInputRedirected) return;
        var t = new Thread(() =>
        {
            try
            {
                string? line;
                while ((line = Console.In.ReadLine()) != null)
                {
                    try { _latest = Parse(line); } catch { /* пропускаем битую строку */ }
                }
            }
            catch { /* поток закрыт */ }
        }) { IsBackground = true, Name = "bench3d-sensors" };
        t.Start();
    }

    private static OverlaySensors Parse(string line)
    {
        var j = JsonNode.Parse(line) as JsonObject ?? throw new FormatException();
        float? F(string k) => j[k] is JsonNode n && float.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        return new OverlaySensors
        {
            Load = F("load"), VramUsedMb = F("vram_used"), VramTotalMb = F("vram_total"), Temp = F("temp"), HotSpot = F("hotspot"),
            MemTemp = F("mem_temp"), Power = F("power"), Clock = F("clock"), MemClock = F("mem_clock"), Fan = F("fan"),
        };
    }

    /// <summary>Строка для отправки тесту (используется основным окном).</summary>
    public string ToJson()
    {
        var o = new JsonObject();
        void Put(string k, float? v) { if (v is float f && float.IsFinite(f)) o[k] = MathF.Round(f, 1); }
        Put("load", Load); Put("vram_used", VramUsedMb); Put("vram_total", VramTotalMb); Put("temp", Temp); Put("hotspot", HotSpot);
        Put("mem_temp", MemTemp); Put("power", Power); Put("clock", Clock); Put("mem_clock", MemClock); Put("fan", Fan);
        return o.ToJsonString();
    }
}

/// <summary>Панель показателей поверх кадра: рисуется на процессоре (Skia) и выводится в пост-обработке.</summary>
public sealed class OverlayPainter : IDisposable
{
    public readonly int Width, Height;
    private readonly float _s;
    private readonly SKBitmap _bmp;
    private readonly SKTypeface _face, _bold;
    private readonly bool _ru;
    private readonly float[] _ft = new float[120]; // худшее время кадра за каждые 0,25 с — последние 30 с
    private int _ftCount;

    public OverlayPainter(int outHeight, string lang)
    {
        _s = Math.Clamp(outHeight / 1080f, 0.75f, 2.5f);
        Width = (int)(300 * _s);
        Height = (int)(292 * _s);
        _bmp = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        _face = Face(SKFontStyle.Normal);
        _bold = Face(SKFontStyle.Bold);
        _ru = lang is "ru" or "kk";
    }

    private static SKTypeface Face(SKFontStyle style)
    {
        foreach (var name in new[] { "Segoe UI", "SF Pro Text", "Helvetica Neue", "Inter", "Noto Sans", "DejaVu Sans", "Arial" })
        {
            var f = SKTypeface.FromFamilyName(name, style);
            if (f != null && f.FamilyName == name) return f;
            f?.Dispose();
        }
        return SKTypeface.FromFamilyName(null, style) ?? SKTypeface.Default;
    }

    public void PushFrameTime(double ms)
    {
        Array.Copy(_ft, 1, _ft, 0, _ft.Length - 1);
        _ft[^1] = (float)ms;
        _ftCount = Math.Min(_ftCount + 1, _ft.Length);
    }

    private string L(string ru, string en) => _ru ? ru : en;

    /// <summary>Рисует панель и возвращает пиксели RGBA8 (с предумноженной прозрачностью).</summary>
    public byte[] Paint(string api, double fps, double frameMs, double low1, OverlaySensors? s)
    {
        float S(float v) => v * _s;
        using var canvas = new SKCanvas(_bmp);
        canvas.Clear(SKColors.Transparent);

        using var bg = new SKPaint { Color = new SKColor(10, 12, 18, 190), IsAntialias = true };
        using var line = new SKPaint { Color = new SKColor(255, 255, 255, 28), IsAntialias = true, StrokeWidth = S(1) };
        using var label = new SKPaint { Color = new SKColor(170, 178, 196), IsAntialias = true };
        using var value = new SKPaint { Color = new SKColor(240, 244, 250), IsAntialias = true };
        using var accent = new SKPaint { Color = new SKColor(255, 196, 64), IsAntialias = true };
        using var small = new SKFont(_face, S(13));
        using var normal = new SKFont(_face, S(15));
        using var bold = new SKFont(_bold, S(15));
        using var big = new SKFont(_bold, S(38));

        canvas.DrawRoundRect(new SKRect(0, 0, Width, Height), S(10), S(10), bg);
        float x = S(14), right = Width - S(14), y = S(22);
        canvas.DrawText("ProLoot · " + api, x, y, small, label);

        // Кадры в секунду
        y += S(40);
        var fpsText = fps >= 100 ? fps.ToString("0", CultureInfo.InvariantCulture) : fps.ToString("0.0", CultureInfo.InvariantCulture);
        canvas.DrawText(fpsText, x, y, big, accent);
        float fw = Measure(big, fpsText);
        canvas.DrawText("FPS", x + fw + S(6), y, bold, label);
        var ms = frameMs.ToString("0.0", CultureInfo.InvariantCulture) + L(" мс", " ms");
        canvas.DrawText(ms, right - Measure(normal, ms), y - S(18), normal, value);
        var lowText = "1% low " + low1.ToString(low1 >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture);
        canvas.DrawText(lowText, right - Measure(small, lowText), y, small, label);

        // График времени кадра: всплески видны сразу
        y += S(10);
        float gh = S(34), gTop = y;
        canvas.DrawLine(x, gTop + gh, right, gTop + gh, line);
        if (_ftCount > 1)
        {
            float maxMs = 0;
            for (int i = _ft.Length - _ftCount; i < _ft.Length; i++) maxMs = Math.Max(maxMs, _ft[i]);
            maxMs = Math.Max(maxMs * 1.15f, 1);
            using var path = new SKPath();
            float step = (right - x) / (_ft.Length - 1);
            for (int i = _ft.Length - _ftCount; i < _ft.Length; i++)
            {
                float px = x + i * step, py = gTop + gh - _ft[i] / maxMs * gh;
                if (i == _ft.Length - _ftCount) path.MoveTo(px, py); else path.LineTo(px, py);
            }
            using var stroke = new SKPaint { Color = new SKColor(255, 196, 64, 220), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = S(1.5f) };
            canvas.DrawPath(path, stroke);
        }
        y = gTop + gh + S(8);

        // Датчики видеокарты
        void Row(string name, string? text, SKPaint? color = null)
        {
            y += S(22);
            canvas.DrawText(name, x, y, normal, label);
            var t = text ?? "—";
            canvas.DrawText(t, right - Measure(bold, t), y, bold, color ?? value);
        }
        static string? N(float? v, string fmt, string unit) => v is float f ? f.ToString(fmt, CultureInfo.InvariantCulture) + unit : null;
        SKPaint? Hot(float? t, float warn, float bad) => t is float f ? (f >= bad ? Red : f >= warn ? Yellow : null) : null;

        Row(L("Загрузка GPU", "GPU load"), N(s?.Load, "0", " %"));
        string? vram = s?.VramUsedMb is float u
            ? (u / 1024).ToString("0.0", CultureInfo.InvariantCulture) + (s.VramTotalMb is float tot ? " / " + (tot / 1024).ToString("0.0", CultureInfo.InvariantCulture) : "") + L(" ГБ", " GB")
            : null;
        Row(L("Видеопамять", "VRAM"), vram);
        Row(L("Температура GPU", "GPU temp"), N(s?.Temp, "0", " °C"), Hot(s?.Temp, 80, 88));
        Row(L("Горячая точка", "Hot spot"), N(s?.HotSpot, "0", " °C"), Hot(s?.HotSpot, 95, 105));
        Row(L("Память (темп.)", "Memory temp"), N(s?.MemTemp, "0", " °C"), Hot(s?.MemTemp, 95, 105));
        Row(L("Мощность", "Power"), N(s?.Power, "0", L(" Вт", " W")));
        Row(L("Частота ядра", "Core clock"), N(s?.Clock, "0", L(" МГц", " MHz")));

        return _bmp.Bytes;
    }

    private static float Measure(SKFont font, string text)
    {
        using var p = new SKPaint { Typeface = font.Typeface, TextSize = font.Size };
        return p.MeasureText(text);
    }

    private static readonly SKPaint Yellow = new() { Color = new SKColor(255, 200, 60), IsAntialias = true };
    private static readonly SKPaint Red = new() { Color = new SKColor(255, 90, 80), IsAntialias = true };

    public void Dispose()
    {
        _bmp.Dispose();
        _face.Dispose();
        _bold.Dispose();
    }
}
