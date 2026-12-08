namespace ProLootTester.Bench3D;

/// <summary>Шейдеры Direct3D 11 (HLSL). Логика один в один с WGSL-версией (ShadersWgsl).</summary>
internal static class ShadersHlsl
{
    public const string Common = """
        cbuffer Frame : register(b0)
        {
            float4 VP[4]; float4 SVP[4]; float4 IVP[4];
            float4 CamPos; float4 SunDir; float4 SunColor; float4 SkyColor; float4 HorizonColor;
            float4 Fog; float4 Params; float4 Screen; float4 Output; float4 OverlayRect;
        };
        cbuffer Draw : register(b1) { uint4 DrawInfo; };

        struct Instance { float4 r0; float4 r1; float4 r2; float4 extra; float4 tint; };
        struct Light { float4 posRadius; float4 color; };

        float4 Clip(float4 m[4], float3 p)
        {
            float4 h = float4(p, 1);
            return float4(dot(m[0], h), dot(m[1], h), dot(m[2], h), dot(m[3], h));
        }

        float3 SkyColorAt(float3 dir)
        {
            float3 sun = normalize(SunDir.xyz);
            float h = dir.y;
            float3 col = lerp(HorizonColor.rgb, SkyColor.rgb, pow(saturate(h), 0.45));
            if (h < 0) col = lerp(HorizonColor.rgb * 0.55, float3(0.05, 0.04, 0.05), saturate(-h * 4));
            float sd = saturate(dot(dir, sun));
            col += SunColor.rgb * (pow(sd, 900) * 40 + pow(sd, 16) * 0.6 + pow(sd, 3) * 0.15);
            return col * Fog.z;
        }
        """;

    public const string Scene = Common + """
        StructuredBuffer<Instance> Instances : register(t0);
        StructuredBuffer<Light> Lights : register(t1);
        Texture2DArray AlbedoTex : register(t2);
        Texture2DArray NormalTex : register(t3);
        Texture2DArray OrmTex : register(t4);
        Texture2D<float> ShadowMap : register(t5);
        SamplerState Aniso : register(s0);
        SamplerComparisonState ShadowCmp : register(s1);

        struct VSIn { float3 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; uint iid : SV_InstanceID; };
        struct VSOut
        {
            float4 pos : SV_Position;
            float3 wpos : WPOS;
            float3 nrm : NORMAL;
            nointerpolation float4 extra : EXTRA;
            nointerpolation float4 tint : TINT;
        };

        static const float2 Poisson[16] =
        {
            float2(-0.94201624, -0.39906216), float2(0.94558609, -0.76890725), float2(-0.09418410, -0.92938870), float2(0.34495938, 0.29387760),
            float2(-0.91588581, 0.45771432), float2(-0.81544232, -0.87912464), float2(-0.38277543, 0.27676845), float2(0.97484398, 0.75648379),
            float2(0.44323325, -0.97511554), float2(0.53742981, -0.47373420), float2(-0.26496911, -0.41893023), float2(0.79197514, 0.19090188),
            float2(-0.24188840, 0.99706507), float2(-0.81409955, 0.91437590), float2(0.19984126, 0.78641367), float2(0.14383161, -0.14100790)
        };

        float3 World(Instance ins, float3 p)
        {
            float4 h = float4(p, 1);
            return float3(dot(ins.r0, h), dot(ins.r1, h), dot(ins.r2, h));
        }

        VSOut VSMain(VSIn i)
        {
            Instance ins = Instances[i.iid + DrawInfo.x];
            float3 w = World(ins, i.pos);
            VSOut o;
            o.pos = Clip(VP, w);
            o.wpos = w;
            o.nrm = normalize(float3(dot(ins.r0.xyz, i.nrm), dot(ins.r1.xyz, i.nrm), dot(ins.r2.xyz, i.nrm)));
            o.extra = ins.extra;
            o.tint = ins.tint;
            return o;
        }

        float4 VSShadow(VSIn i) : SV_Position
        {
            Instance ins = Instances[i.iid + DrawInfo.x];
            return Clip(SVP, World(ins, i.pos));
        }

        float3 ToLinear(float3 c) { return c * c * (c * 0.305306011 + 0.682171111) + 0.012522878; }

        float2 WorldUV(float3 w, float3 n, float scale)
        {
            float3 a = abs(n);
            float2 uv = a.y > 0.6 ? w.xz : (a.x > a.z ? float2(w.z, -w.y) : float2(w.x, -w.y));
            return uv * scale;
        }

        float3 Perturb(float3 N, float3 p, float2 uv, float3 tn)
        {
            float3 dp1 = ddx(p), dp2 = ddy(p);
            float2 duv1 = ddx(uv), duv2 = ddy(uv);
            float3 dp2perp = cross(dp2, N), dp1perp = cross(N, dp1);
            float3 T = dp2perp * duv1.x + dp1perp * duv2.x;
            float3 B = dp2perp * duv1.y + dp1perp * duv2.y;
            float invmax = rsqrt(max(dot(T, T), dot(B, B)) + 1e-20);
            return normalize(tn.x * T * invmax + tn.y * B * invmax + tn.z * N);
        }

        float ShadowAt(float3 w, float3 n)
        {
            float4 c = Clip(SVP, w + n * 0.25);
            float3 s = c.xyz / c.w;
            float2 uv = float2(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5);
            if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1 || s.z > 1) return 1;
            uint taps = (uint)Params.w;
            float sum = 0;
            for (uint k = 0; k < taps; k++)
                sum += ShadowMap.SampleCmpLevelZero(ShadowCmp, uv + Poisson[k] * Params.y * Params.z, s.z - 0.0006);
            return sum / taps;
        }

        float D_GGX(float NdH, float a) { float a2 = a * a; float d = NdH * NdH * (a2 - 1) + 1; return a2 / (3.14159265 * d * d); }
        float V_Smith(float NdV, float NdL, float a) { float k = a * 0.5; return 0.25 / ((NdV * (1 - k) + k) * (NdL * (1 - k) + k)); }
        float3 F_Schlick(float3 f0, float c) { return f0 + (1 - f0) * pow(1 - c, 5); }

        float3 Brdf(float3 N, float3 V, float3 L, float3 albedo, float rough, float metal)
        {
            float3 H = normalize(V + L);
            float NdL = saturate(dot(N, L));
            float NdV = max(dot(N, V), 1e-3);
            float a = max(rough * rough, 0.02);
            float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metal);
            float3 F = F_Schlick(f0, saturate(dot(V, H)));
            float3 spec = D_GGX(saturate(dot(N, H)), a) * V_Smith(NdV, NdL, a) * F;
            float3 diff = (1 - F) * (1 - metal) * albedo / 3.14159265;
            return (diff + spec) * NdL;
        }

        float4 PSMain(VSOut i) : SV_Target
        {
            float layer = i.extra.x;
            float2 uv = WorldUV(i.wpos, i.nrm, i.extra.y) + i.extra.ww;
            float4 alb = AlbedoTex.Sample(Aniso, float3(uv, layer));
            float3 tn = NormalTex.Sample(Aniso, float3(uv, layer)).xyz * 2 - 1;
            float3 orm = OrmTex.Sample(Aniso, float3(uv, layer)).xyz;
            float3 baseLin = ToLinear(alb.rgb);
            float3 albedo = baseLin * i.tint.rgb;
            float3 N0 = normalize(i.nrm);
            float3 N = Perturb(N0, i.wpos, uv, tn);
            float3 V = normalize(CamPos.xyz - i.wpos);
            float ao = orm.r, rough = orm.g, metal = orm.b;
            float3 L = normalize(SunDir.xyz);

            float3 color = Brdf(N, V, L, albedo, rough, metal) * SunColor.rgb * SunDir.w * ShadowAt(i.wpos, N0);

            float up = N.y * 0.5 + 0.5;
            float3 amb = lerp(HorizonColor.rgb * 0.3, SkyColor.rgb, up) * SunColor.w;
            color += amb * albedo * ao * (1 - metal * 0.6);
            float3 R = reflect(-V, N);
            float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metal);
            color += SkyColorAt(R) * 0.35 * F_Schlick(f0, saturate(dot(N, V))) * (1 - rough) * ao;

            uint count = (uint)Params.x;
            for (uint k = 0; k < count; k++)
            {
                Light l = Lights[k];
                float3 d = l.posRadius.xyz - i.wpos;
                float dist2 = dot(d, d);
                float r2 = l.posRadius.w * l.posRadius.w;
                if (dist2 < r2)
                {
                    float att = saturate(1 - dist2 / r2);
                    att = att * att / (1 + dist2 * 0.04);
                    color += Brdf(N, V, d * rsqrt(dist2), albedo, rough, metal) * l.color.rgb * att;
                }
            }

            color += baseLin * alb.a * i.extra.z;

            float dist = length(CamPos.xyz - i.wpos);
            float fogAmt = min(1 - exp(-dist * Fog.x * exp(-max(i.wpos.y, 0) * Fog.y)), Fog.w);
            float3 fogCol = SkyColorAt(normalize(i.wpos - CamPos.xyz) * float3(1, 0.05, 1)) * 0.9;
            color = lerp(color, fogCol, fogAmt);
            return float4(color, 1);
        }
        """;

    public const string Sky = Common + """
        struct PSIn { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

        PSIn VSFull(uint id : SV_VertexID)
        {
            PSIn o;
            float2 p = float2((id << 1) & 2, id & 2);
            o.uv = p;
            o.pos = float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
            return o;
        }

        float4 PSSky(PSIn i) : SV_Target
        {
            float4 ndc = float4(i.uv.x * 2 - 1, 1 - i.uv.y * 2, 1, 1);
            float4 wp = float4(dot(IVP[0], ndc), dot(IVP[1], ndc), dot(IVP[2], ndc), dot(IVP[3], ndc));
            float3 dir = normalize(wp.xyz / wp.w - CamPos.xyz);
            return float4(SkyColorAt(dir), 1);
        }
        """;

    public const string Post = Common + """
        Texture2D<float4> Hdr : register(t0);
        Texture2D<float4> OverlayTex : register(t1);
        SamplerState Lin : register(s0);
        struct PSIn { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

        PSIn VSFull(uint id : SV_VertexID)
        {
            PSIn o;
            float2 p = float2((id << 1) & 2, id & 2);
            o.uv = p;
            o.pos = float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
            return o;
        }

        float3 Aces(float3 x) { return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14)); }

        float4 PSPost(PSIn i) : SV_Target
        {
            float2 uv = i.uv;
            float3 c = Hdr.SampleLevel(Lin, uv, 0).rgb;
            // Свечение ярких мест: два кольца выборок
            float3 glow = 0;
            float aspect = Screen.y * Screen.z;
            for (int k = 0; k < 12; k++)
            {
                float a = k * 0.5235988;
                float2 d = float2(cos(a) * aspect, sin(a));
                glow += max(Hdr.SampleLevel(Lin, uv + d * 0.006, 0).rgb - 1.0, 0);
                glow += max(Hdr.SampleLevel(Lin, uv + d * 0.018, 0).rgb - 1.0, 0) * 0.6;
            }
            c += glow / 12 * Output.w;
            c = Aces(c * 1.15);
            float2 q = uv - 0.5;
            c *= 1 - dot(q, q) * 0.55;
            if (Output.z < 0.5) c = pow(c, 1 / 2.2);
            float dither = frac(sin(dot(i.pos.xy, float2(12.9898, 78.233))) * 43758.5453) / 255;
            c += dither;
            // Панель показателей (текстура с предумноженной прозрачностью, цвета уже в sRGB)
            if (all(i.pos.xy >= OverlayRect.xy) && all(i.pos.xy < OverlayRect.zw))
            {
                float4 o = OverlayTex.SampleLevel(Lin, (i.pos.xy - OverlayRect.xy) / (OverlayRect.zw - OverlayRect.xy), 0);
                // Для sRGB-вывода c линейный, поэтому и панель переводим в линейные значения
                float3 orgb = Output.z < 0.5 ? o.rgb : pow(max(o.rgb, 0), 2.2);
                c = c * (1 - o.a) + orgb;
            }
            return float4(c, 1);
        }
        """;

    /// <summary>
    /// Создание вариантов материалов на видеокарте: из исходных текстур 1024 получаются уникальные
    /// бесшовные варианты 2K/4K (сдвиг, зеркало, оттенок, грязь, мелкая детализация). Так тест
    /// заполняет видеопамять, не увеличивая размер программы. Каждый мип рисуется отдельно.
    /// </summary>
    public const string Gen = """
        cbuffer GenCb : register(b0) { float4 G0; float4 G1; };
        // G0: зерно, набор (0 цвет, 1 нормали, 2 ORM), слой, уровень детализации исходника
        // G1: сторона мипа в пикселях, номер варианта, зеркало (0/1), —
        Texture2DArray<float4> Src : register(t0);
        SamplerState Wrap : register(s0);

        struct GOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

        GOut VSGen(uint id : SV_VertexID)
        {
            GOut o;
            float2 p = float2((id << 1) & 2, id & 2);
            o.uv = p;
            o.pos = float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
            return o;
        }

        float H(float2 p, float s) { return frac(sin(dot(p, float2(127.1, 311.7)) + s * 17.31) * 43758.5453); }

        // Бесшовный шум: решётка замкнута с периодом period
        float VN(float2 uv, float period, float s)
        {
            float2 p = uv * period;
            float2 i = floor(p), f = p - i;
            float2 u = f * f * (3 - 2 * f);
            float a = H(fmod(i, period), s), b = H(fmod(i + float2(1, 0), period), s);
            float c = H(fmod(i + float2(0, 1), period), s), d = H(fmod(i + float2(1, 1), period), s);
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }

        // Детали мельче пикселя мипа гасим, чтобы не было ряби
        float Amp(float cells) { return saturate(G1.x / (cells * 3.0) - 1.0); }

        float4 PSGen(GOut i) : SV_Target
        {
            float seed = G0.x;
            int set = (int)(G0.y + 0.5);
            float2 uv = frac(i.uv);
            float2 suv = frac(uv + float2(H(float2(seed, 1), 3), H(float2(seed, 2), 5)));
            if (G1.z > 0.5) suv.x = 1 - suv.x;
            float4 src = Src.SampleLevel(Wrap, float3(suv, G0.z), G0.w);

            float g = VN(uv, 4, seed) * 0.6 + VN(uv, 8, seed + 1) * 0.3 + VN(uv, 16, seed + 2) * 0.1;
            float grime = smoothstep(0.45, 0.85, g) * (0.35 + 0.4 * H(float2(seed, 4), 1));
            float det = (VN(uv, 256, seed + 7) - 0.5) * Amp(256) + (VN(uv, 512, seed + 9) - 0.5) * 0.6 * Amp(512);

            if (set == 0)
            {
                float3 tint = 1 + (float3(H(float2(seed, 5), 1), H(float2(seed, 6), 1), H(float2(seed, 7), 1)) - 0.5) * 0.16;
                float3 c = src.rgb * tint * (1 + det * 0.18);
                c = lerp(c, c * float3(0.55, 0.5, 0.45), grime * (1 - src.a));
                return float4(saturate(c), src.a);
            }
            if (set == 1)
            {
                float3 n = src.xyz * 2 - 1;
                if (G1.z > 0.5) n.x = -n.x;
                float e = 1.0 / 512;
                float h0 = VN(uv, 512, seed + 9);
                float hx = VN(frac(uv + float2(e, 0)), 512, seed + 9);
                float hy = VN(frac(uv + float2(0, e)), 512, seed + 9);
                n.xy += float2(h0 - hx, h0 - hy) * 1.4 * Amp(512);
                return float4(normalize(n) * 0.5 + 0.5, 1);
            }
            float3 orm = src.xyz;
            orm.x *= 1 - grime * 0.25;
            orm.y = saturate(orm.y + grime * 0.2 + det * 0.15);
            return float4(orm, src.a);
        }
        """;
}
