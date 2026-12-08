namespace ProLootTester.Bench3D;

/// <summary>Шейдеры WebGPU (WGSL) для DirectX 12, Vulkan и Metal. Логика один в один с HLSL-версией.</summary>
internal static class ShadersWgsl
{
    public const string Common = """
        struct Frame {
            vp: array<vec4<f32>, 4>, svp: array<vec4<f32>, 4>, ivp: array<vec4<f32>, 4>,
            camPos: vec4<f32>, sunDir: vec4<f32>, sunColor: vec4<f32>, skyColor: vec4<f32>, horizonColor: vec4<f32>,
            fog: vec4<f32>, params: vec4<f32>, screen: vec4<f32>, output: vec4<f32>, overlay: vec4<f32>,
        };
        struct Instance { r0: vec4<f32>, r1: vec4<f32>, r2: vec4<f32>, extra: vec4<f32>, tint: vec4<f32>, };
        struct Light { posRadius: vec4<f32>, color: vec4<f32>, };

        @group(0) @binding(0) var<uniform> F: Frame;

        fn clipVP(p: vec3<f32>) -> vec4<f32> {
            let h = vec4<f32>(p, 1.0);
            return vec4<f32>(dot(F.vp[0], h), dot(F.vp[1], h), dot(F.vp[2], h), dot(F.vp[3], h));
        }
        fn clipSVP(p: vec3<f32>) -> vec4<f32> {
            let h = vec4<f32>(p, 1.0);
            return vec4<f32>(dot(F.svp[0], h), dot(F.svp[1], h), dot(F.svp[2], h), dot(F.svp[3], h));
        }

        fn skyColorAt(dir: vec3<f32>) -> vec3<f32> {
            let sun = normalize(F.sunDir.xyz);
            let h = dir.y;
            var col = mix(F.horizonColor.rgb, F.skyColor.rgb, pow(clamp(h, 0.0, 1.0), 0.45));
            if (h < 0.0) { col = mix(F.horizonColor.rgb * 0.55, vec3<f32>(0.05, 0.04, 0.05), clamp(-h * 4.0, 0.0, 1.0)); }
            let sd = clamp(dot(dir, sun), 0.0, 1.0);
            col = col + F.sunColor.rgb * (pow(sd, 900.0) * 40.0 + pow(sd, 16.0) * 0.6 + pow(sd, 3.0) * 0.15);
            return col * F.fog.z;
        }
        """;

    /// <summary>Отдельный модуль только для теней: в нём объявлены лишь используемые привязки
    /// (DirectX 12 в wgpu падал, когда модуль ссылался на привязки, которых нет в раскладке).</summary>
    public const string Shadow = Common + """
        @group(0) @binding(1) var<storage, read> instances: array<Instance>;

        struct VSIn {
            @location(0) pos: vec3<f32>,
            @location(1) nrm: vec3<f32>,
            @location(2) uv: vec2<f32>,
        };

        @vertex
        fn vsShadow(v: VSIn, @builtin(instance_index) iid: u32) -> @builtin(position) vec4<f32> {
            let ins = instances[iid];
            let h = vec4<f32>(v.pos, 1.0);
            return clipSVP(vec3<f32>(dot(ins.r0, h), dot(ins.r1, h), dot(ins.r2, h)));
        }

        @fragment
        fn fsShadow() { }
        """;

    public const string Scene = Common + """
        @group(0) @binding(1) var<storage, read> instances: array<Instance>;
        @group(0) @binding(2) var<storage, read> lights: array<Light>;
        @group(0) @binding(3) var albedoTex: texture_2d_array<f32>;
        @group(0) @binding(4) var normalTex: texture_2d_array<f32>;
        @group(0) @binding(5) var ormTex: texture_2d_array<f32>;
        @group(0) @binding(6) var shadowMap: texture_depth_2d;
        @group(0) @binding(7) var aniso: sampler;
        @group(0) @binding(8) var shadowCmp: sampler_comparison;

        struct VSIn {
            @location(0) pos: vec3<f32>,
            @location(1) nrm: vec3<f32>,
            @location(2) uv: vec2<f32>,
        };
        struct VSOut {
            @builtin(position) pos: vec4<f32>,
            @location(0) wpos: vec3<f32>,
            @location(1) nrm: vec3<f32>,
            @location(2) @interpolate(flat) extra: vec4<f32>,
            @location(3) @interpolate(flat) tint: vec4<f32>,
        };

        var<private> POISSON: array<vec2<f32>, 16> = array<vec2<f32>, 16>(
            vec2<f32>(-0.94201624, -0.39906216), vec2<f32>(0.94558609, -0.76890725), vec2<f32>(-0.09418410, -0.92938870), vec2<f32>(0.34495938, 0.29387760),
            vec2<f32>(-0.91588581, 0.45771432), vec2<f32>(-0.81544232, -0.87912464), vec2<f32>(-0.38277543, 0.27676845), vec2<f32>(0.97484398, 0.75648379),
            vec2<f32>(0.44323325, -0.97511554), vec2<f32>(0.53742981, -0.47373420), vec2<f32>(-0.26496911, -0.41893023), vec2<f32>(0.79197514, 0.19090188),
            vec2<f32>(-0.24188840, 0.99706507), vec2<f32>(-0.81409955, 0.91437590), vec2<f32>(0.19984126, 0.78641367), vec2<f32>(0.14383161, -0.14100790)
        );

        fn worldOf(ins: Instance, p: vec3<f32>) -> vec3<f32> {
            let h = vec4<f32>(p, 1.0);
            return vec3<f32>(dot(ins.r0, h), dot(ins.r1, h), dot(ins.r2, h));
        }

        @vertex
        fn vsMain(v: VSIn, @builtin(instance_index) iid: u32) -> VSOut {
            let ins = instances[iid];
            let w = worldOf(ins, v.pos);
            var o: VSOut;
            o.pos = clipVP(w);
            o.wpos = w;
            o.nrm = normalize(vec3<f32>(dot(ins.r0.xyz, v.nrm), dot(ins.r1.xyz, v.nrm), dot(ins.r2.xyz, v.nrm)));
            o.extra = ins.extra;
            o.tint = ins.tint;
            return o;
        }

        @vertex
        fn vsShadow(v: VSIn, @builtin(instance_index) iid: u32) -> @builtin(position) vec4<f32> {
            return clipSVP(worldOf(instances[iid], v.pos));
        }

        fn toLinear(c: vec3<f32>) -> vec3<f32> { return c * c * (c * 0.305306011 + 0.682171111) + 0.012522878; }

        fn worldUV(w: vec3<f32>, n: vec3<f32>, scale: f32) -> vec2<f32> {
            let a = abs(n);
            var uv = vec2<f32>(w.x, -w.y);
            if (a.y > 0.6) { uv = w.xz; } else if (a.x > a.z) { uv = vec2<f32>(w.z, -w.y); }
            return uv * scale;
        }

        fn shadowAt(w: vec3<f32>, n: vec3<f32>) -> f32 {
            let c = clipSVP(w + n * 0.25);
            let s = c.xyz / c.w;
            let uv = vec2<f32>(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5);
            if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0 || s.z > 1.0) { return 1.0; }
            let taps = u32(F.params.w);
            var sum = 0.0;
            for (var k = 0u; k < taps; k = k + 1u) {
                sum = sum + textureSampleCompareLevel(shadowMap, shadowCmp, uv + POISSON[k] * F.params.y * F.params.z, s.z - 0.0006);
            }
            return sum / f32(taps);
        }

        fn dGGX(NdH: f32, a: f32) -> f32 { let a2 = a * a; let d = NdH * NdH * (a2 - 1.0) + 1.0; return a2 / (3.14159265 * d * d); }
        fn vSmith(NdV: f32, NdL: f32, a: f32) -> f32 { let k = a * 0.5; return 0.25 / ((NdV * (1.0 - k) + k) * (NdL * (1.0 - k) + k)); }
        fn fSchlick(f0: vec3<f32>, c: f32) -> vec3<f32> { return f0 + (vec3<f32>(1.0) - f0) * pow(1.0 - c, 5.0); }

        fn brdf(N: vec3<f32>, V: vec3<f32>, L: vec3<f32>, albedo: vec3<f32>, rough: f32, metal: f32) -> vec3<f32> {
            let H = normalize(V + L);
            let NdL = clamp(dot(N, L), 0.0, 1.0);
            let NdV = max(dot(N, V), 0.001);
            let a = max(rough * rough, 0.02);
            let f0 = mix(vec3<f32>(0.04), albedo, metal);
            let Fr = fSchlick(f0, clamp(dot(V, H), 0.0, 1.0));
            let spec = dGGX(clamp(dot(N, H), 0.0, 1.0), a) * vSmith(NdV, NdL, a) * Fr;
            let diff = (vec3<f32>(1.0) - Fr) * (1.0 - metal) * albedo / 3.14159265;
            return (diff + spec) * NdL;
        }

        @fragment
        fn fsMain(i: VSOut) -> @location(0) vec4<f32> {
            let layer = i32(i.extra.x + 0.5);
            let uv = worldUV(i.wpos, i.nrm, i.extra.y) + vec2<f32>(i.extra.w);
            let alb = textureSample(albedoTex, aniso, uv, layer);
            let tn = textureSample(normalTex, aniso, uv, layer).xyz * 2.0 - 1.0;
            let orm = textureSample(ormTex, aniso, uv, layer).xyz;
            let dp1 = dpdx(i.wpos);
            let dp2 = dpdy(i.wpos);
            let duv1 = dpdx(uv);
            let duv2 = dpdy(uv);

            let baseLin = toLinear(alb.rgb);
            let albedo = baseLin * i.tint.rgb;
            let N0 = normalize(i.nrm);
            let dp2perp = cross(dp2, N0);
            let dp1perp = cross(N0, dp1);
            let T = dp2perp * duv1.x + dp1perp * duv2.x;
            let B = dp2perp * duv1.y + dp1perp * duv2.y;
            let invmax = inverseSqrt(max(dot(T, T), dot(B, B)) + 1e-20);
            let N = normalize(tn.x * T * invmax + tn.y * B * invmax + tn.z * N0);

            let V = normalize(F.camPos.xyz - i.wpos);
            let ao = orm.r;
            let rough = orm.g;
            let metal = orm.b;
            let L = normalize(F.sunDir.xyz);

            var color = brdf(N, V, L, albedo, rough, metal) * F.sunColor.rgb * F.sunDir.w * shadowAt(i.wpos, N0);

            let up = N.y * 0.5 + 0.5;
            let amb = mix(F.horizonColor.rgb * 0.3, F.skyColor.rgb, up) * F.sunColor.w;
            color = color + amb * albedo * ao * (1.0 - metal * 0.6);
            let R = reflect(-V, N);
            let f0 = mix(vec3<f32>(0.04), albedo, metal);
            color = color + skyColorAt(R) * 0.35 * fSchlick(f0, clamp(dot(N, V), 0.0, 1.0)) * (1.0 - rough) * ao;

            let count = u32(F.params.x);
            for (var k = 0u; k < count; k = k + 1u) {
                let l = lights[k];
                let d = l.posRadius.xyz - i.wpos;
                let dist2 = dot(d, d);
                let r2 = l.posRadius.w * l.posRadius.w;
                if (dist2 < r2) {
                    var att = clamp(1.0 - dist2 / r2, 0.0, 1.0);
                    att = att * att / (1.0 + dist2 * 0.04);
                    color = color + brdf(N, V, d * inverseSqrt(dist2), albedo, rough, metal) * l.color.rgb * att;
                }
            }

            color = color + baseLin * alb.a * i.extra.z;

            let dist = length(F.camPos.xyz - i.wpos);
            let fogAmt = min(1.0 - exp(-dist * F.fog.x * exp(-max(i.wpos.y, 0.0) * F.fog.y)), F.fog.w);
            let fogCol = skyColorAt(normalize(i.wpos - F.camPos.xyz) * vec3<f32>(1.0, 0.05, 1.0)) * 0.9;
            color = mix(color, fogCol, fogAmt);
            return vec4<f32>(color, 1.0);
        }
        """;

    public const string Sky = Common + """
        struct FullOut { @builtin(position) pos: vec4<f32>, @location(0) uv: vec2<f32>, };

        @vertex
        fn vsFull(@builtin(vertex_index) id: u32) -> FullOut {
            let p = vec2<f32>(f32((id << 1u) & 2u), f32(id & 2u));
            var o: FullOut;
            o.uv = p;
            o.pos = vec4<f32>(p * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 0.0, 1.0);
            return o;
        }

        @fragment
        fn fsSky(i: FullOut) -> @location(0) vec4<f32> {
            let ndc = vec4<f32>(i.uv.x * 2.0 - 1.0, 1.0 - i.uv.y * 2.0, 1.0, 1.0);
            let wp = vec4<f32>(dot(F.ivp[0], ndc), dot(F.ivp[1], ndc), dot(F.ivp[2], ndc), dot(F.ivp[3], ndc));
            let dir = normalize(wp.xyz / wp.w - F.camPos.xyz);
            return vec4<f32>(skyColorAt(dir), 1.0);
        }
        """;

    public const string Post = Common + """
        @group(0) @binding(1) var hdr: texture_2d<f32>;
        @group(0) @binding(2) var lin: sampler;
        @group(0) @binding(3) var overlayTex: texture_2d<f32>;
        struct FullOut { @builtin(position) pos: vec4<f32>, @location(0) uv: vec2<f32>, };

        @vertex
        fn vsFull(@builtin(vertex_index) id: u32) -> FullOut {
            let p = vec2<f32>(f32((id << 1u) & 2u), f32(id & 2u));
            var o: FullOut;
            o.uv = p;
            o.pos = vec4<f32>(p * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 0.0, 1.0);
            return o;
        }

        fn aces(x: vec3<f32>) -> vec3<f32> {
            return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), vec3<f32>(0.0), vec3<f32>(1.0));
        }

        @fragment
        fn fsPost(i: FullOut) -> @location(0) vec4<f32> {
            let uv = i.uv;
            var c = textureSampleLevel(hdr, lin, uv, 0.0).rgb;
            var glow = vec3<f32>(0.0);
            let aspect = F.screen.y * F.screen.z;
            for (var k = 0; k < 12; k = k + 1) {
                let a = f32(k) * 0.5235988;
                let d = vec2<f32>(cos(a) * aspect, sin(a));
                glow = glow + max(textureSampleLevel(hdr, lin, uv + d * 0.006, 0.0).rgb - vec3<f32>(1.0), vec3<f32>(0.0));
                glow = glow + max(textureSampleLevel(hdr, lin, uv + d * 0.018, 0.0).rgb - vec3<f32>(1.0), vec3<f32>(0.0)) * 0.6;
            }
            c = c + glow / 12.0 * F.output.w;
            c = aces(c * 1.15);
            let q = uv - vec2<f32>(0.5);
            c = c * (1.0 - dot(q, q) * 0.55);
            if (F.output.z < 0.5) { c = pow(c, vec3<f32>(1.0 / 2.2)); }
            let dither = fract(sin(dot(i.pos.xy, vec2<f32>(12.9898, 78.233))) * 43758.5453) / 255.0;
            c = c + vec3<f32>(dither);
            // Панель показателей (как в HLSL)
            let r = F.overlay;
            let ouv = (i.pos.xy - r.xy) / max(r.zw - r.xy, vec2<f32>(1.0));
            let o = textureSampleLevel(overlayTex, lin, ouv, 0.0);
            let inside = all(i.pos.xy >= r.xy) && all(i.pos.xy < r.zw);
            if (inside) {
                var orgb = o.rgb;
                if (F.output.z >= 0.5) { orgb = pow(max(o.rgb, vec3<f32>(0.0)), vec3<f32>(2.2)); }
                c = c * (1.0 - o.a) + orgb;
            }
            return vec4<f32>(c, 1.0);
        }
        """;

    /// <summary>Создание вариантов материалов (как ShadersHlsl.Gen). Параметры — в массиве, индекс — номер экземпляра.</summary>
    public const string Gen = """
        struct GenP { g0: vec4<f32>, g1: vec4<f32>, };
        @group(0) @binding(0) var<storage, read> P: array<GenP>;
        @group(0) @binding(1) var src: texture_2d_array<f32>;
        @group(0) @binding(2) var wrap: sampler;

        struct GOut { @builtin(position) pos: vec4<f32>, @location(0) uv: vec2<f32>, @location(1) @interpolate(flat) id: u32, };

        @vertex
        fn vsGen(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> GOut {
            var o: GOut;
            let p = vec2<f32>(f32((vid << 1u) & 2u), f32(vid & 2u));
            o.uv = p;
            o.pos = vec4<f32>(p * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 0.0, 1.0);
            o.id = iid;
            return o;
        }

        fn H(p: vec2<f32>, s: f32) -> f32 { return fract(sin(dot(p, vec2<f32>(127.1, 311.7)) + s * 17.31) * 43758.5453); }

        fn wrapi(i: vec2<f32>, period: f32) -> vec2<f32> { return i - period * floor(i / period); }

        fn VN(uv: vec2<f32>, period: f32, s: f32) -> f32 {
            let p = uv * period;
            let i = floor(p);
            let f = p - i;
            let u = f * f * (3.0 - 2.0 * f);
            let a = H(wrapi(i, period), s);
            let b = H(wrapi(i + vec2<f32>(1.0, 0.0), period), s);
            let c = H(wrapi(i + vec2<f32>(0.0, 1.0), period), s);
            let d = H(wrapi(i + vec2<f32>(1.0, 1.0), period), s);
            return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
        }

        @fragment
        fn fsGen(i: GOut) -> @location(0) vec4<f32> {
            let G0 = P[i.id].g0;
            let G1 = P[i.id].g1;
            let seed = G0.x;
            let kind = i32(G0.y + 0.5);
            let uv = fract(i.uv);
            var suv = fract(uv + vec2<f32>(H(vec2<f32>(seed, 1.0), 3.0), H(vec2<f32>(seed, 2.0), 5.0)));
            if (G1.z > 0.5) { suv.x = 1.0 - suv.x; }
            let s = textureSampleLevel(src, wrap, suv, i32(G0.z + 0.5), G0.w);

            let amp256 = clamp(G1.x / (256.0 * 3.0) - 1.0, 0.0, 1.0);
            let amp512 = clamp(G1.x / (512.0 * 3.0) - 1.0, 0.0, 1.0);
            let g = VN(uv, 4.0, seed) * 0.6 + VN(uv, 8.0, seed + 1.0) * 0.3 + VN(uv, 16.0, seed + 2.0) * 0.1;
            let grime = smoothstep(0.45, 0.85, g) * (0.35 + 0.4 * H(vec2<f32>(seed, 4.0), 1.0));
            let det = (VN(uv, 256.0, seed + 7.0) - 0.5) * amp256 + (VN(uv, 512.0, seed + 9.0) - 0.5) * 0.6 * amp512;

            if (kind == 0) {
                let tint = vec3<f32>(1.0) + (vec3<f32>(H(vec2<f32>(seed, 5.0), 1.0), H(vec2<f32>(seed, 6.0), 1.0), H(vec2<f32>(seed, 7.0), 1.0)) - vec3<f32>(0.5)) * 0.16;
                var c = s.rgb * tint * (1.0 + det * 0.18);
                c = mix(c, c * vec3<f32>(0.55, 0.5, 0.45), grime * (1.0 - s.a));
                return vec4<f32>(clamp(c, vec3<f32>(0.0), vec3<f32>(1.0)), s.a);
            }
            if (kind == 1) {
                var n = s.xyz * 2.0 - vec3<f32>(1.0);
                if (G1.z > 0.5) { n.x = -n.x; }
                let e = 1.0 / 512.0;
                let h0 = VN(uv, 512.0, seed + 9.0);
                let hx = VN(fract(uv + vec2<f32>(e, 0.0)), 512.0, seed + 9.0);
                let hy = VN(fract(uv + vec2<f32>(0.0, e)), 512.0, seed + 9.0);
                n = vec3<f32>(n.xy + vec2<f32>(h0 - hx, h0 - hy) * 1.4 * amp512, n.z);
                return vec4<f32>(normalize(n) * 0.5 + vec3<f32>(0.5), 1.0);
            }
            var orm = s.xyz;
            orm.x = orm.x * (1.0 - grime * 0.25);
            orm.y = clamp(orm.y + grime * 0.2 + det * 0.15, 0.0, 1.0);
            return vec4<f32>(orm, s.a);
        }
        """;
}
