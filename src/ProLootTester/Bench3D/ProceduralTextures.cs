using System.Numerics;

namespace ProLootTester.Bench3D;

/// <summary>
/// Материалы сцены, сгенерированные в коде (бесшовные): асфальт, бетон, кирпичный фасад с окнами,
/// стеклянный офисный фасад, ржавый металл, крашеный металл, камень, трава с землёй.
/// Альфа альбедо — маска светящихся окон. ORM: R — затенение, G — шероховатость, B — металл.
/// </summary>
public static class ProceduralTextures
{
    public const int Layers = 8;

    private delegate (Vector3 Albedo, float Emissive, float Height, float Ao, float Rough, float Metal) Pixel(float u, float v);

    public static TextureSet Generate(int size)
    {
        int mips = 1 + (int)Math.Floor(Math.Log2(size));
        var albedo = new byte[Layers][][];
        var normal = new byte[Layers][][];
        var orm = new byte[Layers][][];
        Pixel[] mats = [Asphalt, Concrete, Brick, Office, Rust, Paint, Rock, Grass];
        Parallel.For(0, Layers, layer =>
        {
            var a = new byte[size * size * 4];
            var o = new byte[size * size * 4];
            var height = new float[size * size];
            var fn = mats[layer];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var p = fn((x + 0.5f) / size, (y + 0.5f) / size);
                    int i = (y * size + x) * 4;
                    a[i] = ToByte(p.Albedo.X); a[i + 1] = ToByte(p.Albedo.Y); a[i + 2] = ToByte(p.Albedo.Z); a[i + 3] = ToByte(p.Emissive);
                    o[i] = ToByte(p.Ao); o[i + 1] = ToByte(p.Rough); o[i + 2] = ToByte(p.Metal); o[i + 3] = 255;
                    height[y * size + x] = p.Height;
                }
            var n = new byte[size * size * 4];
            float strength = layer is 0 or 1 or 6 or 7 ? 3.5f : 2.2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float hL = height[y * size + (x - 1 + size) % size], hR = height[y * size + (x + 1) % size];
                    float hU = height[((y - 1 + size) % size) * size + x], hD = height[((y + 1) % size) * size + x];
                    var nv = Vector3.Normalize(new Vector3((hL - hR) * strength * size / 256f, (hU - hD) * strength * size / 256f, 1));
                    int i = (y * size + x) * 4;
                    n[i] = ToByte(nv.X * 0.5f + 0.5f); n[i + 1] = ToByte(nv.Y * 0.5f + 0.5f); n[i + 2] = ToByte(nv.Z * 0.5f + 0.5f); n[i + 3] = 255;
                }
            albedo[layer] = MipChain(a, size, mips);
            normal[layer] = MipChain(n, size, mips);
            orm[layer] = MipChain(o, size, mips);
        });
        return new TextureSet { Size = size, Layers = Layers, Mips = mips, Albedo = albedo, Normal = normal, Orm = orm };
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255 + 0.5f), 0, 255);

    private static byte[][] MipChain(byte[] top, int size, int mips)
    {
        var chain = new byte[mips][];
        chain[0] = top;
        for (int m = 1; m < mips; m++)
        {
            int s = Math.Max(1, size >> m), ps = Math.Max(1, size >> (m - 1));
            var prev = chain[m - 1];
            var cur = new byte[s * s * 4];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int x0 = Math.Min(x * 2, ps - 1), y0 = Math.Min(y * 2, ps - 1), x1 = Math.Min(x0 + 1, ps - 1), y1 = Math.Min(y0 + 1, ps - 1);
                        cur[(y * s + x) * 4 + c] = (byte)((prev[(y0 * ps + x0) * 4 + c] + prev[(y0 * ps + x1) * 4 + c] + prev[(y1 * ps + x0) * 4 + c] + prev[(y1 * ps + x1) * 4 + c] + 2) / 4);
                    }
            chain[m] = cur;
        }
        return chain;
    }

    private static float N(float u, float v, float freq, int oct) => Noise.Fbm2(u * freq, v * freq, oct, (int)freq);

    private static float Hash(int a, int b) => (Noise.Value2(a * 0.618f + 0.5f, b * 1.732f + 0.5f) + 1) * 0.5f;

    // ---------------------------------------------------------------- материалы

    private static (Vector3, float, float, float, float, float) Asphalt(float u, float v)
    {
        float n = N(u, v, 32, 5), fine = N(u, v, 128, 3);
        float crack = MathF.Abs(N(u + 0.3f, v, 6, 4));
        float g = 0.16f + n * 0.04f + fine * 0.05f;
        float wet = Math.Clamp(N(u, v, 4, 3) * 2.5f, 0, 1);
        // Разметка: прерывистая полоса
        bool line = MathF.Abs(u - 0.5f) < 0.006f && (v * 8 % 1) < 0.55f;
        var col = line ? new Vector3(0.72f, 0.66f, 0.42f) : new Vector3(g, g, g * 1.04f);
        return (col, 0, fine * 0.5f - (crack < 0.02f ? 0.6f : 0), 1 - wet * 0.2f, line ? 0.6f : 0.82f - wet * 0.5f, 0);
    }

    private static (Vector3, float, float, float, float, float) Concrete(float u, float v)
    {
        float n = N(u, v, 16, 5), fine = N(u, v, 96, 3);
        float stain = Math.Clamp(N(u, v, 3, 4) * 1.8f, -0.3f, 1);
        float g = 0.52f + n * 0.08f + fine * 0.04f - stain * 0.12f;
        // Швы плит
        float jx = MathF.Abs((u * 4) % 1 - 0.5f), jy = MathF.Abs((v * 4) % 1 - 0.5f);
        bool joint = jx > 0.494f || jy > 0.494f;
        return (new Vector3(g, g * 0.98f, g * 0.95f) * (joint ? 0.6f : 1), 0, fine * 0.3f - (joint ? 0.5f : 0), joint ? 0.6f : 1, 0.88f, 0);
    }

    /// <summary>Кирпичный фасад: тайл — 3 × 3 окна по 3 м.</summary>
    private static (Vector3, float, float, float, float, float) Brick(float u, float v)
    {
        const int grid = 3;
        float cu = u * grid, cv = v * grid;
        int wx = (int)cu, wy = (int)cv;
        float lu = cu - wx, lv = cv - wy;
        bool window = lu is > 0.22f and < 0.78f && lv is > 0.2f and < 0.72f;
        bool frame = !window && lu is > 0.19f and < 0.81f && lv is > 0.17f and < 0.75f;
        if (window)
        {
            bool lit = Hash(wx * 7 + 3, wy * 13 + 1) > 0.55f;
            float warm = Hash(wx + 11, wy + 5);
            var glow = lit ? Vector3.Lerp(new Vector3(1, 0.78f, 0.45f), new Vector3(0.9f, 0.92f, 1), warm * 0.5f) : new Vector3(0.05f, 0.07f, 0.1f);
            // Переплёт
            bool mullion = MathF.Abs(lu - 0.5f) < 0.012f || MathF.Abs(lv - 0.46f) < 0.012f;
            if (mullion) return (new Vector3(0.2f, 0.18f, 0.16f), 0, 0.2f, 1, 0.6f, 0);
            return (glow, lit ? 1 : 0, -0.4f, 1, 0.08f, 0.1f);
        }
        if (frame) return (new Vector3(0.75f, 0.72f, 0.66f), 0, 0.3f, 1, 0.6f, 0);
        // Кирпичная кладка
        float bu = u * grid * 6, bv = v * grid * 16;
        int row = (int)bv;
        float bu2 = bu + (row % 2) * 0.5f;
        float mu = bu2 % 1, mv = bv % 1;
        bool mortar = mu < 0.06f || mv < 0.1f;
        float tone = Hash((int)bu2, row);
        var brick = new Vector3(0.48f + tone * 0.18f, 0.2f + tone * 0.07f, 0.13f + tone * 0.05f) * (0.85f + N(u, v, 64, 3) * 0.4f);
        return (mortar ? new Vector3(0.55f, 0.53f, 0.5f) : brick, 0, mortar ? -0.3f : N(u, v, 96, 2) * 0.3f, mortar ? 0.7f : 1, 0.85f, 0);
    }

    /// <summary>Офисный фасад: стеклянные панели и металлические стойки, тайл — 4 × 4 окна.</summary>
    private static (Vector3, float, float, float, float, float) Office(float u, float v)
    {
        const int grid = 4;
        float cu = u * grid, cv = v * grid;
        int wx = (int)cu, wy = (int)cv;
        float lu = cu - wx, lv = cv - wy;
        bool mullion = lu < 0.06f || lu > 0.94f || MathF.Abs(lu - 0.5f) < 0.015f;
        bool slab = lv > 0.84f;
        if (mullion) return (new Vector3(0.55f, 0.57f, 0.6f), 0, 0.4f, 1, 0.35f, 0.9f);
        if (slab) return (new Vector3(0.3f, 0.31f, 0.33f), 0, 0.2f, 0.85f, 0.7f, 0.2f);
        bool lit = Hash(wx * 5 + 1, wy * 17 + 7) > 0.62f;
        float tone = Hash(wx + 3, wy + 9);
        var glass = new Vector3(0.1f, 0.16f + tone * 0.05f, 0.22f + tone * 0.06f);
        var glow = Vector3.Lerp(new Vector3(0.85f, 0.92f, 1), new Vector3(1, 0.82f, 0.55f), tone);
        // Жалюзи в части окон
        bool blinds = lit && Hash(wx + 21, wy + 2) > 0.7f && (lv * 40 % 1) < 0.5f;
        // Глубина помещения: свет неравномерный, к низу окна темнее
        float room = 0.55f + 0.45f * Hash(wx + 7, wy + 31) - (0.72f - lv) * 0.25f;
        return (lit ? glow * (blinds ? 0.6f : 1) * room : glass, lit ? 0.6f : 0, -0.1f, 1, 0.06f, lit ? 0 : 0.6f);
    }

    private static (Vector3, float, float, float, float, float) Rust(float u, float v)
    {
        float n = N(u, v, 12, 5), fine = N(u, v, 80, 3);
        float rust = Math.Clamp(0.5f + N(u + 0.7f, v, 6, 5) * 2, 0, 1);
        var paint = new Vector3(0.45f, 0.47f, 0.48f) * (0.9f + fine * 0.2f);
        var rustCol = new Vector3(0.42f + n * 0.1f, 0.2f + n * 0.05f, 0.08f);
        // Сварные швы / кольца
        bool seam = (v * 6 % 1) < 0.02f;
        var col = Vector3.Lerp(paint, rustCol, rust) * (seam ? 0.6f : 1);
        return (col, 0, fine * 0.4f + rust * 0.2f + (seam ? 0.5f : 0), 1, 0.45f + rust * 0.45f, 0.85f - rust * 0.6f);
    }

    private static (Vector3, float, float, float, float, float) Paint(float u, float v)
    {
        float fine = N(u, v, 64, 3);
        // Гофра контейнера
        float rib = MathF.Sin(u * MathF.Tau * 24) * 0.5f + 0.5f;
        float scratch = MathF.Abs(N(u, v + 0.2f, 20, 4));
        var col = new Vector3(0.82f, 0.82f, 0.82f) * (0.85f + fine * 0.2f) * (scratch < 0.015f ? 0.55f : 1);
        return (col, 0, rib * 0.8f, 0.85f + rib * 0.15f, 0.5f + fine * 0.2f, 0.3f);
    }

    private static (Vector3, float, float, float, float, float) Rock(float u, float v)
    {
        float n = N(u, v, 8, 6), fine = N(u, v, 64, 3);
        float strata = MathF.Sin((v + n * 0.3f) * 40) * 0.5f + 0.5f;
        var col = new Vector3(0.42f, 0.4f, 0.37f) * (0.75f + n * 0.4f + strata * 0.1f);
        return (col, 0, n + fine * 0.3f, 0.8f + n * 0.2f, 0.9f, 0);
    }

    private static (Vector3, float, float, float, float, float) Grass(float u, float v)
    {
        float n = N(u, v, 12, 5), fine = N(u, v, 160, 2);
        float dirt = Math.Clamp(N(u + 0.4f, v, 5, 4) * 2.5f, 0, 1);
        var grass = new Vector3(0.2f + fine * 0.06f, 0.3f + n * 0.08f, 0.1f);
        var soil = new Vector3(0.3f, 0.23f, 0.16f) * (0.9f + fine * 0.2f);
        return (Vector3.Lerp(grass, soil, dirt), 0, fine * 0.6f + n * 0.2f, 0.9f, 0.92f, 0);
    }
}
