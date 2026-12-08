using System.Numerics;

namespace ProLootTester.Bench3D;

/// <summary>Константы шейдера создания вариантов (32 байта).</summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct GenConstants { public Vector4 G0, G1; }

/// <summary>Одна отрисовка при создании вариантов: вариант, набор (цвет/нормали/ORM), слой, мип.</summary>
public readonly record struct GenJob(int Chunk, int Set, int Layer, int Mip, int Size, Vector4 G0, Vector4 G1);

/// <summary>
/// Варианты материалов, которые видеокарта создаёт сама. Вариант (chunk) — полный набор из 8 материалов
/// в трёх текстурных массивах; объекты сцены распределены между вариантами, поэтому в кадре
/// используется вся выделенная память.
/// </summary>
public static class MaterialVariants
{
    public const int Sets = 3;

    public static int Mips(int size) => (int)Math.Log2(size) + 1;

    /// <summary>Байт на один вариант (3 массива × 8 слоёв, все мипы, RGBA8).</summary>
    public static ulong BytesPerChunk(int size, int layers)
    {
        ulong perLayer = 0;
        for (int s = size; s >= 1; s >>= 1) perLayer += (ulong)s * (ulong)s * 4;
        return perLayer * (ulong)layers * Sets;
    }

    public static IEnumerable<GenJob> Jobs(int chunks, int size, int layers, int srcSize)
    {
        int mips = Mips(size);
        for (int c = 0; c < chunks; c++)
            for (int set = 0; set < Sets; set++)
                for (int l = 0; l < layers; l++)
                {
                    float seed = 1 + c * 37 + l * 7;
                    bool flip = c > 0 && (c + l) % 2 == 1;
                    for (int m = 0; m < mips; m++)
                    {
                        int ms = Math.Max(1, size >> m);
                        float srcLod = MathF.Max(0, MathF.Log2(srcSize / (float)ms));
                        yield return new GenJob(c, set, l, m, ms,
                            new Vector4(seed, set, l, srcLod),
                            new Vector4(ms, c, flip ? 1 : 0, 0));
                    }
                }
    }
}
