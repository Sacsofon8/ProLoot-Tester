using System.Numerics;
using System.Runtime.InteropServices;

namespace ProLootTester.Bench3D;

[StructLayout(LayoutKind.Sequential)]
public struct Vertex(Vector3 p, Vector3 n, Vector2 uv)
{
    public Vector3 Position = p;
    public Vector3 Normal = n;
    public Vector2 Uv = uv;
}

/// <summary>Объект сцены: строки аффинной матрицы мира, параметры материала, оттенок (80 байт).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct InstanceData
{
    public Vector4 Row0, Row1, Row2;
    public Vector4 Extra;   // x — слой материала, y — тайлов на метр, z — свечение окон, w — сдвиг текстуры
    public Vector4 Tint;

    public static InstanceData From(Matrix4x4 world, int material, float uvScale, float emissive, float uvOffset, Vector3 tint)
    {
        // Мир в соглашении System.Numerics: p' = p * W, значит строки шейдера — столбцы W
        return new InstanceData
        {
            Row0 = new Vector4(world.M11, world.M21, world.M31, world.M41),
            Row1 = new Vector4(world.M12, world.M22, world.M32, world.M42),
            Row2 = new Vector4(world.M13, world.M23, world.M33, world.M43),
            Extra = new Vector4(material, uvScale, emissive, uvOffset),
            Tint = new Vector4(tint, 1),
        };
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct LightData
{
    public Vector4 PosRadius;
    public Vector4 Color;
}

/// <summary>Константы кадра — одинаковая раскладка для HLSL (cbuffer) и WGSL (uniform): только float4.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FrameConstants
{
    public Vector4 Vp0, Vp1, Vp2, Vp3;
    public Vector4 Svp0, Svp1, Svp2, Svp3;
    public Vector4 Ivp0, Ivp1, Ivp2, Ivp3;
    public Vector4 CamPos;       // xyz, w — время
    public Vector4 SunDir;       // xyz — к солнцу, w — сила
    public Vector4 SunColor;     // rgb, w — сила рассеянного света
    public Vector4 SkyColor;
    public Vector4 HorizonColor;
    public Vector4 Fog;          // x — плотность, y — спад по высоте, z — яркость неба, w — максимум тумана
    public Vector4 Params;       // x — число источников, y — 1/размер карты теней, z — радиус размытия теней, w — выборок теней
    public Vector4 Screen;       // ширина, высота отрисовки, 1/ш, 1/в
    public Vector4 Output;       // ширина, высота вывода, z: 1 — гамму делает сам вывод (sRGB), w — сила свечения
    public Vector4 Overlay;      // прямоугольник панели показателей в пикселях вывода (x0, y0, x1, y1); пустой — панели нет

    public static void SetMatrix(ref Vector4 c0, ref Vector4 c1, ref Vector4 c2, ref Vector4 c3, Matrix4x4 m)
    {
        // clip_j = dot(p, столбец j)
        c0 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        c1 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        c2 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        c3 = new Vector4(m.M14, m.M24, m.M34, m.M44);
    }
}

public sealed class MeshData
{
    public required string Name;
    public required Vertex[] Vertices;
    public required uint[] Indices;
}

/// <summary>Группа отрисовки: одна сетка, непрерывный диапазон объектов.</summary>
public readonly record struct DrawGroup(int Mesh, int FirstInstance, int Count, int Chunk = 0);

/// <summary>Материал в виде трёх наборов текстур (слоёв массива) с мип-уровнями, RGBA8.</summary>
public sealed class TextureSet
{
    public required int Size;
    public required int Layers;
    public required int Mips;
    /// <summary>[слой][мип] → пиксели RGBA8.</summary>
    public required byte[][][] Albedo, Normal, Orm;
}

/// <summary>
/// Сцена «Вечерний промышленный город»: кварталы с офисными и кирпичными домами, промзона с
/// резервуарами, трубами и контейнерами, фонари, холмы с камнями. Полностью генерируется в коде
/// из зерна — одинаковая на всех системах и во всех API.
/// </summary>
public sealed class Scene
{
    public const int MeshBox = 0, MeshCylinder = 1, MeshRock = 2, MeshTerrain = 3;
    public const int MatAsphalt = 0, MatConcrete = 1, MatBrick = 2, MatOffice = 3, MatRust = 4, MatPaint = 5, MatRock = 6, MatGrass = 7;

    public readonly List<MeshData> Meshes = [];
    public InstanceData[] Instances = [];
    public DrawGroup[] Groups = [];
    public LightData[] Lights = [];
    public TextureSet Textures = null!;
    public Vector3[] Path = [];
    public const float WorldSize = 1400;

    public static Scene Build(BenchPreset preset)
    {
        var s = new Scene();
        s.Meshes.Add(Box());
        s.Meshes.Add(Cylinder(24));
        s.Meshes.Add(Rock(3));
        s.Meshes.Add(Terrain(160, WorldSize));
        s.Populate(preset);
        s.Textures = ProceduralTextures.Generate(1024); // исходники; варианты нужного размера делает видеокарта
        s.Path = CameraPath();
        return s;
    }

    // ---------------------------------------------------------------- сетки

    private static MeshData Box()
    {
        var v = new List<Vertex>();
        var i = new List<uint>();
        void Face(Vector3 n, Vector3 u, Vector3 w)
        {
            // Центр грани n*0.5 (по Y — от 0 до 1), стороны u и w
            var c = n * 0.5f + new Vector3(0, 0.5f, 0);
            var b = (uint)v.Count;
            v.Add(new Vertex(c - u * 0.5f - w * 0.5f, n, new Vector2(0, 1)));
            v.Add(new Vertex(c + u * 0.5f - w * 0.5f, n, new Vector2(1, 1)));
            v.Add(new Vertex(c + u * 0.5f + w * 0.5f, n, new Vector2(1, 0)));
            v.Add(new Vertex(c - u * 0.5f + w * 0.5f, n, new Vector2(0, 0)));
            i.AddRange([b, b + 1, b + 2, b, b + 2, b + 3]);
        }
        Face(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY);
        Face(-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY);
        Face(Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ);
        Face(-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);
        Face(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);
        Face(-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY);
        return new MeshData { Name = "box", Vertices = [.. v], Indices = [.. i] };
    }

    private static MeshData Cylinder(int seg)
    {
        var v = new List<Vertex>();
        var i = new List<uint>();
        for (int s = 0; s <= seg; s++)
        {
            var a = s * MathF.Tau / seg;
            var n = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            v.Add(new Vertex(n * 0.5f, n, new Vector2(s / (float)seg, 1)));
            v.Add(new Vertex(n * 0.5f + Vector3.UnitY, n, new Vector2(s / (float)seg, 0)));
        }
        for (uint s = 0; s < seg; s++)
        {
            var b = s * 2;
            i.AddRange([b, b + 1, b + 3, b, b + 3, b + 2]);
        }
        // Крышки
        foreach (var y in new[] { 0f, 1f })
        {
            var n = y > 0 ? Vector3.UnitY : -Vector3.UnitY;
            var c = (uint)v.Count;
            v.Add(new Vertex(new Vector3(0, y, 0), n, new Vector2(0.5f, 0.5f)));
            for (int s = 0; s <= seg; s++)
            {
                var a = s * MathF.Tau / seg;
                v.Add(new Vertex(new Vector3(MathF.Cos(a) * 0.5f, y, MathF.Sin(a) * 0.5f), n, Vector2.Zero));
            }
            for (uint s = 0; s < seg; s++) i.AddRange(y > 0 ? [c, c + s + 2, c + s + 1] : [c, c + s + 1, c + s + 2]);
        }
        return new MeshData { Name = "cylinder", Vertices = [.. v], Indices = [.. i] };
    }

    /// <summary>Камень: икосфера с шумовым смещением.</summary>
    private static MeshData Rock(int subdiv)
    {
        var t = (1 + MathF.Sqrt(5)) / 2;
        var pos = new List<Vector3>
        {
            new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0), new(0, -1, t), new(0, 1, t),
            new(0, -1, -t), new(0, 1, -t), new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
        };
        var tri = new List<(int, int, int)>
        {
            (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
            (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
        };
        for (int s = 0; s < subdiv; s++)
        {
            var cache = new Dictionary<(int, int), int>();
            int Mid(int a, int b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (cache.TryGetValue(key, out var m)) return m;
                pos.Add((pos[a] + pos[b]) * 0.5f);
                return cache[key] = pos.Count - 1;
            }
            var next = new List<(int, int, int)>();
            foreach (var (a, b, c) in tri)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.AddRange([(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]);
            }
            tri = next;
        }
        var verts = pos.Select(p =>
        {
            var d = Vector3.Normalize(p);
            var h = 0.5f * (1 + 0.28f * Noise.Fbm3(d * 2.1f, 4));
            return d * h;
        }).ToArray();
        // Нормали по граням (плоские куски, как у скола)
        var v = new List<Vertex>();
        var idx = new List<uint>();
        foreach (var (a, b, c) in tri)
        {
            var n = Vector3.Normalize(Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]));
            if (Vector3.Dot(n, verts[a]) < 0) n = -n;
            var bi = (uint)v.Count;
            v.Add(new Vertex(verts[a], n, Vector2.Zero));
            v.Add(new Vertex(verts[b], n, Vector2.Zero));
            v.Add(new Vertex(verts[c], n, Vector2.Zero));
            idx.AddRange([bi, bi + 1, bi + 2]);
        }
        return new MeshData { Name = "rock", Vertices = [.. v], Indices = [.. idx] };
    }

    public static float TerrainHeight(float x, float z)
    {
        var r = MathF.Sqrt(x * x + z * z);
        var rise = Math.Clamp((r - 380) / 220, 0, 1);
        rise = rise * rise * (3 - 2 * rise);
        return rise * (25 + 60 * (Noise.Fbm2(x * 0.006f, z * 0.006f, 5) * 0.5f + 0.5f)) - 0.05f;
    }

    private static MeshData Terrain(int n, float size)
    {
        var v = new Vertex[(n + 1) * (n + 1)];
        float step = size / n;
        for (int z = 0; z <= n; z++)
            for (int x = 0; x <= n; x++)
            {
                float wx = -size / 2 + x * step, wz = -size / 2 + z * step;
                float h = TerrainHeight(wx, wz);
                float hx = TerrainHeight(wx + 1, wz) - TerrainHeight(wx - 1, wz);
                float hz = TerrainHeight(wx, wz + 1) - TerrainHeight(wx, wz - 1);
                v[z * (n + 1) + x] = new Vertex(new Vector3(wx, h, wz), Vector3.Normalize(new Vector3(-hx, 2, -hz)), Vector2.Zero);
            }
        var idx = new List<uint>();
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                uint a = (uint)(z * (n + 1) + x), b = a + 1, c = a + (uint)(n + 1), d = c + 1;
                idx.AddRange([a, c, b, b, c, d]);
            }
        return new MeshData { Name = "terrain", Vertices = v, Indices = [.. idx] };
    }

    // ---------------------------------------------------------------- расстановка

    private void Populate(BenchPreset preset)
    {
        var rnd = new Random(20261208);
        var byMesh = new List<InstanceData>[4];
        for (int m = 0; m < 4; m++) byMesh[m] = [];
        var lights = new List<LightData>();
        float F() => (float)rnd.NextDouble();
        Vector3 Gray(float v) => new(v, v, v);

        // Земля: холмы и плоская площадка города
        byMesh[MeshTerrain].Add(InstanceData.From(Matrix4x4.Identity, MatGrass, 0.12f, 0, 0, Gray(1)));
        byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(820, 0.1f, 820) * Matrix4x4.CreateTranslation(0, -0.1f, 0), MatAsphalt, 0.08f, 0, 0, Gray(1)));

        const int blocks = 14;
        const float blockSize = 40, street = 14, pitch = blockSize + street;
        float origin = -blocks * pitch / 2 + street / 2;

        for (int bz = 0; bz < blocks; bz++)
            for (int bx = 0; bx < blocks; bx++)
            {
                float x0 = origin + bx * pitch, z0 = origin + bz * pitch;
                var center = new Vector2(x0 + blockSize / 2, z0 + blockSize / 2);
                // Тротуар квартала
                byMesh[MeshBox].Add(InstanceData.From(
                    Matrix4x4.CreateScale(blockSize, 0.25f, blockSize) * Matrix4x4.CreateTranslation(center.X, 0, center.Y),
                    MatConcrete, 0.25f, 0, F(), Gray(0.85f)));

                bool industrial = center.X > 60 && center.Y < -40;
                if (industrial) Industrial(x0, z0, blockSize, rnd, byMesh, preset.Density);
                else Buildings(x0, z0, blockSize, center, rnd, byMesh, preset.Density);

                // Фонари по краю квартала со стороны улицы
                for (int k = 0; k < 2; k++)
                {
                    float lx = x0 + (k == 0 ? 2 : blockSize - 2), lz = z0 - 1.5f;
                    byMesh[MeshCylinder].Add(InstanceData.From(Matrix4x4.CreateScale(0.25f, 8, 0.25f) * Matrix4x4.CreateTranslation(lx, 0, lz), MatPaint, 1, 0, 0, Gray(0.25f)));
                    byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(1.2f, 0.25f, 0.5f) * Matrix4x4.CreateTranslation(lx, 8, lz), MatPaint, 1, 2.5f, 0, Gray(0.3f)));
                    var warm = rnd.Next(5) != 0;
                    lights.Add(new LightData
                    {
                        PosRadius = new Vector4(lx, 7.6f, lz, 26),
                        Color = warm ? new Vector4(9, 5.2f, 2.2f, 0) : new Vector4(5, 6.5f, 9, 0),
                    });
                }
            }

        // Камни на холмах
        int rocks = (int)(3500 * preset.Density);
        for (int k = 0; k < rocks; k++)
        {
            float a = F() * MathF.Tau, r = 420 + F() * 260;
            float x = MathF.Cos(a) * r, z = MathF.Sin(a) * r;
            float s = 0.6f + MathF.Pow(F(), 3) * 7;
            var m = Matrix4x4.CreateScale(s, s * (0.5f + F() * 0.6f), s) * Matrix4x4.CreateRotationY(F() * MathF.Tau)
                    * Matrix4x4.CreateTranslation(x, TerrainHeight(x, z) - s * 0.15f, z);
            byMesh[MeshRock].Add(InstanceData.From(m, MatRock, 0.35f, 0, F(), Gray(0.75f + F() * 0.35f)));
        }

        // Склейка: группа = сетка × вариант материалов. Объекты распределены по вариантам вперемешку,
        // поэтому на маршруте видны все варианты и вся выделенная видеопамять действительно читается
        var all = new List<InstanceData>();
        var groups = new List<DrawGroup>();
        int chunks = Math.Max(1, preset.Chunks);
        for (int m = 0; m < 4; m++)
        {
            var list = byMesh[m];
            for (int c = 0; c < chunks; c++)
            {
                int start = all.Count;
                for (int k = 0; k < list.Count; k++)
                    if ((int)(unchecked((uint)k * 2654435761u) >> 8) % chunks == c) all.Add(list[k]);
                if (all.Count > start) groups.Add(new DrawGroup(m, start, all.Count - start, c));
            }
        }
        Instances = [.. all];
        Groups = [.. groups];

        // Самые яркие и близкие к маршруту фонари — первыми: пресет берёт первые N
        Lights = [.. lights.OrderBy(l => MathF.Abs(l.PosRadius.X) + MathF.Abs(l.PosRadius.Z) + rnd.Next(60)).Take(preset.Lights)];
    }

    private static void Buildings(float x0, float z0, float size, Vector2 center, Random rnd, List<InstanceData>[] byMesh, float density)
    {
        float F() => (float)rnd.NextDouble();
        var dist = center.Length();
        // К центру — выше
        float maxH = 18 + 140 * MathF.Exp(-dist / 160);
        int split = rnd.Next(1, 3);
        float cell = size / split;
        for (int sz = 0; sz < split; sz++)
            for (int sx = 0; sx < split; sx++)
            {
                if (density < 1 && F() > density + 0.2f) continue;
                float w = cell * (0.7f + F() * 0.22f), d = cell * (0.7f + F() * 0.22f);
                float h = 10 + F() * maxH;
                float cx = x0 + (sx + 0.5f) * cell, cz = z0 + (sz + 0.5f) * cell;
                bool office = h > 45 || F() < 0.35f;
                var tint = office ? new Vector3(0.85f + F() * 0.2f, 0.9f + F() * 0.15f, 1) : new Vector3(0.9f + F() * 0.2f, 0.75f + F() * 0.2f, 0.7f + F() * 0.2f);
                byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(w, h, d) * Matrix4x4.CreateTranslation(cx, 0.25f, cz),
                    office ? MatOffice : MatBrick, office ? 1 / 12f : 1 / 9f, office ? 1.6f : 2.2f, F(), tint));
                // Ступенька-надстройка у высоток
                if (h > 60)
                {
                    float h2 = h * (0.15f + F() * 0.25f);
                    byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(w * 0.6f, h2, d * 0.6f) * Matrix4x4.CreateTranslation(cx, 0.25f + h, cz),
                        MatOffice, 1 / 12f, 3.5f, F(), tint));
                    byMesh[MeshCylinder].Add(InstanceData.From(Matrix4x4.CreateScale(0.4f, 12 + F() * 18, 0.4f) * Matrix4x4.CreateTranslation(cx, 0.25f + h + h2, cz),
                        MatPaint, 1, 1.5f, 0, new Vector3(0.6f, 0.6f, 0.6f)));
                }
                // Кондиционеры и будки на крыше
                int roof = (int)(rnd.Next(2, 7) * density);
                for (int k = 0; k < roof; k++)
                {
                    float rw = 1.5f + F() * 4, rh = 1 + F() * 3;
                    byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(rw, rh, rw * (0.6f + F())) *
                        Matrix4x4.CreateTranslation(cx + (F() - 0.5f) * w * 0.7f, 0.25f + h, cz + (F() - 0.5f) * d * 0.7f),
                        MatConcrete, 0.5f, 0, F(), new Vector3(0.7f, 0.7f, 0.72f)));
                }
            }
    }

    private static void Industrial(float x0, float z0, float size, Random rnd, List<InstanceData>[] byMesh, float density)
    {
        float F() => (float)rnd.NextDouble();
        // Резервуары
        int tanks = rnd.Next(1, 4);
        for (int k = 0; k < tanks; k++)
        {
            float r = 6 + F() * 7, h = 10 + F() * 18;
            float cx = x0 + r + F() * (size - 2 * r), cz = z0 + r + F() * (size - 2 * r);
            byMesh[MeshCylinder].Add(InstanceData.From(Matrix4x4.CreateScale(r * 2, h, r * 2) * Matrix4x4.CreateTranslation(cx, 0.25f, cz),
                MatRust, 1 / 6f, 0, F(), new Vector3(0.95f, 0.9f, 0.85f)));
        }
        // Трубы вдоль квартала на опорах
        float py = 5 + F() * 4;
        for (int k = 0; k < 3; k++)
        {
            float pz = z0 + 6 + k * 1.6f;
            var m = Matrix4x4.CreateScale(1.1f, size, 1.1f) * Matrix4x4.CreateRotationZ(-MathF.PI / 2) * Matrix4x4.CreateTranslation(x0, py + k * 0.3f, pz);
            byMesh[MeshCylinder].Add(InstanceData.From(m, MatRust, 0.5f, 0, F(), new Vector3(0.8f, 0.8f, 0.8f)));
        }
        for (float px = x0 + 2; px < x0 + size; px += 8)
            byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(0.5f, py, 6) * Matrix4x4.CreateTranslation(px, 0.25f, z0 + 7.6f), MatRust, 0.5f, 0, F(), new Vector3(0.6f, 0.6f, 0.6f)));
        // Контейнеры штабелями
        int stacks = (int)(rnd.Next(4, 10) * density);
        Vector3[] colors = [new(0.75f, 0.18f, 0.12f), new(0.12f, 0.35f, 0.7f), new(0.15f, 0.55f, 0.3f), new(0.85f, 0.6f, 0.12f), new(0.6f, 0.6f, 0.62f)];
        for (int k = 0; k < stacks; k++)
        {
            float cx = x0 + 5 + F() * (size - 10), cz = z0 + 14 + F() * (size - 20);
            float rot = rnd.Next(2) * MathF.PI / 2;
            int levels = rnd.Next(1, 4);
            for (int l = 0; l < levels; l++)
                byMesh[MeshBox].Add(InstanceData.From(Matrix4x4.CreateScale(12, 2.6f, 2.45f) * Matrix4x4.CreateRotationY(rot + (F() - 0.5f) * 0.05f) *
                    Matrix4x4.CreateTranslation(cx, 0.25f + l * 2.6f, cz), MatPaint, 0.4f, 0, F(), colors[rnd.Next(colors.Length)]));
        }
    }

    // ---------------------------------------------------------------- камера

    // Улицы города проходят по линиям -378 + 54·k (x = 0 и z = 0 — главные проспекты).
    // Маршрут: спуск с холмов → проспект к центру → поворот в промзону → подъём и облёт города сверху.
    private static Vector3[] CameraPath() =>
    [
        new(-620, 70, 380), new(-470, 40, 160), new(-400, 14, 6), new(-330, 8, 0),
        new(-200, 7, 0), new(-60, 7, 0), new(40, 9, 0), new(98, 9, -2),
        new(108, 9, -30), new(108, 10, -120), new(108, 14, -230), new(140, 40, -330),
        new(60, 120, -430), new(-150, 210, -260), new(-260, 195, 60), new(-120, 175, 300),
        new(150, 125, 380), new(420, 80, 150), new(520, 60, -100),
    ];

    /// <summary>Положение и направление камеры в момент t ∈ [0, 1] (сплайн Катмулла — Рома).</summary>
    public (Vector3 Pos, Vector3 Target) CameraAt(float t)
    {
        var p = Sample(Path, Math.Clamp(t, 0, 1));
        p.Y = MathF.Max(p.Y, TerrainHeight(p.X, p.Z) + 4); // не уходим под холмы
        t = Math.Clamp(t, 0, 1);
        // В конце пути направление берём по касательной сзади, чтобы камера не «клевала» в землю
        var dir = t < 0.985f ? Sample(Path, t + 0.015f) - p : p - Sample(Path, t - 0.015f);
        if (dir.LengthSquared() < 1e-4f) dir = new Vector3(1, 0, 0);
        var ahead = p + dir;
        // Смотрим вперёд и немного вниз
        var target = ahead + new Vector3(0, -2.5f, 0);
        return (p, target);
    }

    private static Vector3 Sample(Vector3[] pts, float t)
    {
        float f = t * (pts.Length - 1);
        int i = Math.Min((int)f, pts.Length - 2);
        float u = f - i;
        var p0 = pts[Math.Max(i - 1, 0)];
        var p1 = pts[i];
        var p2 = pts[i + 1];
        var p3 = pts[Math.Min(i + 2, pts.Length - 1)];
        float u2 = u * u, u3 = u2 * u;
        return 0.5f * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u2 + (-p0 + 3 * p1 - 3 * p2 + p3) * u3);
    }

    /// <summary>Константы кадра для текущего положения камеры.</summary>
    public FrameConstants Frame(float t, float time, int renderW, int renderH, int outW, int outH, BenchPreset preset, bool outputSrgb)
    {
        var (eye, target) = CameraAt(t);
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.2f, renderW / (float)renderH, 0.5f, 2600);
        var vp = view * proj;
        Matrix4x4.Invert(vp, out var ivp);

        var sunDir = Vector3.Normalize(new Vector3(-0.55f, 0.22f, -0.62f));
        var sunView = Matrix4x4.CreateLookAt(sunDir * 900, Vector3.Zero, Vector3.UnitY);
        var sunProj = Matrix4x4.CreateOrthographicOffCenter(-760, 760, -760, 760, 10, 1900);

        var f = new FrameConstants
        {
            CamPos = new Vector4(eye, time),
            SunDir = new Vector4(sunDir, 4.2f),
            SunColor = new Vector4(1.0f, 0.62f, 0.36f, 0.55f),
            SkyColor = new Vector4(0.16f, 0.22f, 0.48f, 0),
            HorizonColor = new Vector4(0.95f, 0.55f, 0.38f, 0),
            Fog = new Vector4(0.0016f, 0.012f, 1.0f, 0.85f),
            Params = new Vector4(Lights.Length, 1f / preset.ShadowSize, 1.6f, preset.ShadowTaps),
            Screen = new Vector4(renderW, renderH, 1f / renderW, 1f / renderH),
            Output = new Vector4(outW, outH, outputSrgb ? 1 : 0, 0.18f),
        };
        FrameConstants.SetMatrix(ref f.Vp0, ref f.Vp1, ref f.Vp2, ref f.Vp3, vp);
        FrameConstants.SetMatrix(ref f.Svp0, ref f.Svp1, ref f.Svp2, ref f.Svp3, sunView * sunProj);
        FrameConstants.SetMatrix(ref f.Ivp0, ref f.Ivp1, ref f.Ivp2, ref f.Ivp3, ivp);
        return f;
    }
}

/// <summary>Шум значений: детерминированный и одинаковый на всех платформах.</summary>
public static class Noise
{
    private static float Hash(int x, int y, int z = 0)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f * 2 - 1;
        }
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    public static float Value2(float x, float y, int period = 0)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float fx = Smooth(x - xi), fy = Smooth(y - yi);
        int x1 = xi + 1, y1 = yi + 1;
        if (period > 0) { xi = Mod(xi, period); yi = Mod(yi, period); x1 = Mod(x1, period); y1 = Mod(y1, period); }
        float a = Hash(xi, yi), b = Hash(x1, yi), c = Hash(xi, y1), d = Hash(x1, y1);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    private static int Mod(int a, int m) => ((a % m) + m) % m;

    /// <summary>Фрактальный шум, бесшовный с периодом period клеток (для тайлящихся текстур).</summary>
    public static float Fbm2(float x, float y, int octaves, int period = 0)
    {
        float sum = 0, amp = 0.5f;
        for (int o = 0; o < octaves; o++)
        {
            sum += Value2(x, y, period) * amp;
            x *= 2; y *= 2; amp *= 0.5f;
            if (period > 0) period *= 2;
        }
        return sum;
    }

    public static float Value3(Vector3 p)
    {
        int xi = (int)MathF.Floor(p.X), yi = (int)MathF.Floor(p.Y), zi = (int)MathF.Floor(p.Z);
        float fx = Smooth(p.X - xi), fy = Smooth(p.Y - yi), fz = Smooth(p.Z - zi);
        float L(int dx, int dy, int dz) => Hash(xi + dx, yi + dy, zi + dz);
        float x00 = L(0, 0, 0) + (L(1, 0, 0) - L(0, 0, 0)) * fx;
        float x10 = L(0, 1, 0) + (L(1, 1, 0) - L(0, 1, 0)) * fx;
        float x01 = L(0, 0, 1) + (L(1, 0, 1) - L(0, 0, 1)) * fx;
        float x11 = L(0, 1, 1) + (L(1, 1, 1) - L(0, 1, 1)) * fx;
        float y0 = x00 + (x10 - x00) * fy, y1 = x01 + (x11 - x01) * fy;
        return y0 + (y1 - y0) * fz;
    }

    public static float Fbm3(Vector3 p, int octaves)
    {
        float sum = 0, amp = 0.5f;
        for (int o = 0; o < octaves; o++) { sum += Value3(p) * amp; p *= 2; amp *= 0.5f; }
        return sum;
    }
}
