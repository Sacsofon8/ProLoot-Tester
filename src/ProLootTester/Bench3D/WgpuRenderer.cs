using System.Runtime.InteropServices;
using Silk.NET.WebGPU;
using Silk.NET.WebGPU.Extensions.WGPU;
using WBuffer = Silk.NET.WebGPU.Buffer;
using WColor = Silk.NET.WebGPU.Color;

namespace ProLootTester.Bench3D;

/// <summary>Отрисовка через WebGPU (wgpu): DirectX 12, Vulkan или Metal — какой API выбран.</summary>
internal sealed unsafe class WgpuRenderer(GfxApi api) : IRenderer
{
    private WebGPU _w = null!;
    private Wgpu _ext = null!;
    private Instance* _instance;
    private Surface* _surface;
    private Adapter* _adapter;
    private Device* _device;
    private Queue* _queue;
    private TextureFormat _surfaceFormat;
    private int _outW, _outH;
    private BenchPreset _preset = null!;
    private PresentMode _presentMode;
    private CompositeAlphaMode _alphaMode;
    private string? _error;

    private RenderPipeline* _shadowPipe, _skyPipe, _scenePipe, _postPipe, _postShotPipe;
    private BindGroupLayout* _sceneBgl, _shadowBgl, _skyBgl, _postBgl;
    private BindGroup* _sceneBg, _shadowBg, _skyBg, _postBg;
    private ShaderModule* _sceneMod, _shadowMod, _skyMod, _postMod;
    private WBuffer* _frameBuf, _instBuf, _lightBuf;
    private Texture* _hdr, _depth, _shadow;
    private TextureView* _hdrView, _depthView, _shadowView;
    private readonly TextureView*[] _texViews = new TextureView*[3];
    private Sampler* _aniso, _cmp, _linear;
    private readonly List<(nint Vb, ulong VbSize, nint Ib, ulong IbSize, int Count)> _meshes = [];
    private DrawGroup[] _groups = [];

    public string AdapterName { get; private set; } = "";
    public ulong VideoMemory => 0;
    public bool OutputSrgb { get; private set; }

    private static WgpuRenderer? _current;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static void OnDeviceError(ErrorType type, byte* msg, void* user)
    {
        var text = $"{type}: {Marshal.PtrToStringUTF8((nint)msg)}";
        BenchHost.Trace("wgpu error " + text);
        if (_current != null) _current._error ??= text;
    }

    private static byte* Str(string s) => (byte*)Marshal.StringToCoTaskMemUTF8(s);

    private void Check()
    {
        if (_error != null) throw new InvalidOperationException("WebGPU: " + _error);
    }

    public void Init(NativeWindow window, int outWidth, int outHeight, BenchPreset preset, bool allowSoftware)
    {
        _outW = outWidth;
        _outH = outHeight;
        _preset = preset;
        if (api == GfxApi.Vulkan && (VulkanProbe.DeviceCount() ?? 0) == 0)
            throw new InvalidOperationException("Vulkan: в системе нет видеокарты с драйвером Vulkan");
        var ctx = NativeContext.Load("wgpu_native");
        _w = new WebGPU(ctx);
        _ext = new Wgpu(ctx);
        BenchHost.Trace($"wgpu loaded {_ext.GetVersion():X} fxc={(int)Dx12Compiler.Fxc} dxc={(int)Dx12Compiler.Dxc}");

        var extras = new InstanceExtras
        {
            Chain = new ChainedStruct { SType = (SType)NativeSType.STypeInstanceExtras },
            Backends = api switch { GfxApi.D3D12 => InstanceBackend.DX12, GfxApi.Metal => InstanceBackend.Metal, _ => InstanceBackend.Vulkan },
            Dx12ShaderCompiler = Dx12Compiler.Undefined, // wgpu сам выберет FXC
        };
        var idesc = new InstanceDescriptor { NextInChain = (ChainedStruct*)&extras };
        _instance = _w.CreateInstance(&idesc);
        if (_instance == null) throw new InvalidOperationException("WebGPU instance");
        BenchHost.Trace("instance");

        _surface = CreateSurface(window);
        BenchHost.Trace("surface");

        nint adapterPtr = 0;
        var opts = new RequestAdapterOptions
        {
            CompatibleSurface = _surface,
            PowerPreference = PowerPreference.HighPerformance,
            ForceFallbackAdapter = false,
        };
        _w.InstanceRequestAdapter(_instance, &opts, new PfnRequestAdapterCallback((status, a, msg, _) =>
        {
            if (status == RequestAdapterStatus.Success) adapterPtr = (nint)a;
            else _error = Marshal.PtrToStringUTF8((nint)msg);
        }), null);
        if (adapterPtr == 0 && allowSoftware)
        {
            _error = null;
            opts.ForceFallbackAdapter = true;
            _w.InstanceRequestAdapter(_instance, &opts, new PfnRequestAdapterCallback((status, a, msg, _) =>
            {
                if (status == RequestAdapterStatus.Success) adapterPtr = (nint)a;
                else _error = Marshal.PtrToStringUTF8((nint)msg);
            }), null);
        }
        if (adapterPtr == 0) throw new InvalidOperationException($"{BenchOptions.ApiName(api)}: " + (_error ?? "adapter not found"));
        _adapter = (Adapter*)adapterPtr;
        BenchHost.Trace("adapter");

        AdapterProperties props = default;
        _w.AdapterGetProperties(_adapter, &props);
        AdapterName = Marshal.PtrToStringUTF8((nint)props.Name)?.Trim() ?? "GPU";

        nint devicePtr = 0;
        var ddesc = new DeviceDescriptor();
        _w.AdapterRequestDevice(_adapter, &ddesc, new PfnRequestDeviceCallback((status, d, msg, _) =>
        {
            if (status == RequestDeviceStatus.Success) devicePtr = (nint)d;
            else _error = Marshal.PtrToStringUTF8((nint)msg);
        }), null);
        if (devicePtr == 0) throw new InvalidOperationException("WebGPU device: " + _error);
        _device = (Device*)devicePtr;
        BenchHost.Trace("device");
        // Статический метод без делегата: сборщик мусора не может его удалить,
        // а wgpu вызывает обработчик позже (на DirectX 12 это давало падение 0xC0000005)
        _current = this;
        _w.DeviceSetUncapturedErrorCallback(_device, new PfnErrorCallback((delegate* unmanaged[Cdecl]<ErrorType, byte*, void*, void>)&OnDeviceError), null);
        _queue = _w.DeviceGetQueue(_device);

        ConfigureSurface();
        BenchHost.Trace("surface configured");
        CreateTargets();
        BenchHost.Trace("targets");
        CreatePipelines();
        BenchHost.Trace("pipelines");
        Check();
    }

    private Surface* CreateSurface(NativeWindow win)
    {
        var desc = new SurfaceDescriptor();
        if (win.Hwnd != 0)
        {
            var s = new SurfaceDescriptorFromWindowsHWND { Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromWindowsHwnd }, Hwnd = (void*)win.Hwnd, Hinstance = (void*)win.Hinstance };
            desc.NextInChain = (ChainedStruct*)&s;
            return _w.InstanceCreateSurface(_instance, &desc);
        }
        if (win.MetalLayer != 0)
        {
            var s = new SurfaceDescriptorFromMetalLayer { Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromMetalLayer }, Layer = (void*)win.MetalLayer };
            desc.NextInChain = (ChainedStruct*)&s;
            return _w.InstanceCreateSurface(_instance, &desc);
        }
        if (win.WaylandSurface != 0)
        {
            var s = new SurfaceDescriptorFromWaylandSurface { Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromWaylandSurface }, Display = (void*)win.WaylandDisplay, Surface = (void*)win.WaylandSurface };
            desc.NextInChain = (ChainedStruct*)&s;
            return _w.InstanceCreateSurface(_instance, &desc);
        }
        var x = new SurfaceDescriptorFromXlibWindow { Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromXlibWindow }, Display = (void*)win.X11Display, Window = win.X11Window };
        desc.NextInChain = (ChainedStruct*)&x;
        return _w.InstanceCreateSurface(_instance, &desc);
    }

    private void ConfigureSurface()
    {
        SurfaceCapabilities caps = default;
        _w.SurfaceGetCapabilities(_surface, _adapter, &caps);
        var formats = new List<TextureFormat>();
        for (nuint i = 0; i < caps.FormatCount; i++) formats.Add(caps.Formats[i]);
        var modes = new List<PresentMode>();
        for (nuint i = 0; i < caps.PresentModeCount; i++) modes.Add(caps.PresentModes[i]);
        _alphaMode = caps.AlphaModeCount > 0 ? caps.AlphaModes[0] : CompositeAlphaMode.Auto;

        // Без sRGB-формата гамму делает шейдер — как в Direct3D 11, картинка одинаковая
        _surfaceFormat = formats.Contains(TextureFormat.Bgra8Unorm) ? TextureFormat.Bgra8Unorm
            : formats.Contains(TextureFormat.Rgba8Unorm) ? TextureFormat.Rgba8Unorm
            : formats.Count > 0 ? formats[0] : TextureFormat.Bgra8Unorm;
        OutputSrgb = _surfaceFormat is TextureFormat.Bgra8UnormSrgb or TextureFormat.Rgba8UnormSrgb;
        // Без вертикальной синхронизации: замеряем видеокарту, а не монитор
        _presentMode = modes.Contains(PresentMode.Immediate) ? PresentMode.Immediate
            : modes.Contains(PresentMode.Mailbox) ? PresentMode.Mailbox : PresentMode.Fifo;
        Reconfigure();
    }

    private void Reconfigure()
    {
        var cfg = new SurfaceConfiguration
        {
            Device = _device,
            Format = _surfaceFormat,
            Usage = TextureUsage.RenderAttachment,
            AlphaMode = _alphaMode,
            Width = (uint)_outW,
            Height = (uint)_outH,
            PresentMode = _presentMode,
        };
        _w.SurfaceConfigure(_surface, &cfg);
    }

    private Texture* Tex(uint w, uint h, uint layers, uint mips, TextureFormat f, TextureUsage usage)
    {
        var d = new TextureDescriptor
        {
            Usage = usage,
            Dimension = TextureDimension.Dimension2D,
            Size = new Extent3D(w, h, layers),
            Format = f,
            MipLevelCount = mips,
            SampleCount = 1,
        };
        return _w.DeviceCreateTexture(_device, &d);
    }

    private TextureView* View(Texture* t, TextureFormat f, TextureViewDimension dim, uint mips, uint layers)
    {
        var d = new TextureViewDescriptor
        {
            Format = f,
            Dimension = dim,
            BaseMipLevel = 0,
            MipLevelCount = mips,
            BaseArrayLayer = 0,
            ArrayLayerCount = layers,
            Aspect = TextureAspect.All,
        };
        return _w.TextureCreateView(t, &d);
    }

    private Sampler* MakeSampler(AddressMode mode, ushort aniso, CompareFunction compare)
    {
        var d = new SamplerDescriptor
        {
            AddressModeU = mode, AddressModeV = mode, AddressModeW = mode,
            MagFilter = FilterMode.Linear, MinFilter = FilterMode.Linear, MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0, LodMaxClamp = 32, Compare = compare, MaxAnisotropy = aniso,
        };
        return _w.DeviceCreateSampler(_device, &d);
    }

    private void CreateTargets()
    {
        uint w = (uint)_preset.Width, h = (uint)_preset.Height, s = (uint)_preset.ShadowSize;
        _hdr = Tex(w, h, 1, 1, TextureFormat.Rgba16float, TextureUsage.RenderAttachment | TextureUsage.TextureBinding);
        _hdrView = View(_hdr, TextureFormat.Rgba16float, TextureViewDimension.Dimension2D, 1, 1);
        _depth = Tex(w, h, 1, 1, TextureFormat.Depth32float, TextureUsage.RenderAttachment);
        _depthView = View(_depth, TextureFormat.Depth32float, TextureViewDimension.Dimension2D, 1, 1);
        _shadow = Tex(s, s, 1, 1, TextureFormat.Depth32float, TextureUsage.RenderAttachment | TextureUsage.TextureBinding);
        _shadowView = View(_shadow, TextureFormat.Depth32float, TextureViewDimension.Dimension2D, 1, 1);
        _aniso = MakeSampler(AddressMode.Repeat, 8, CompareFunction.Undefined);
        _cmp = MakeSampler(AddressMode.ClampToEdge, 1, CompareFunction.LessEqual);
        _linear = MakeSampler(AddressMode.ClampToEdge, 1, CompareFunction.Undefined);
        var bd = new BufferDescriptor { Usage = BufferUsage.Uniform | BufferUsage.CopyDst, Size = (ulong)sizeof(FrameConstants) };
        _frameBuf = _w.DeviceCreateBuffer(_device, &bd);
    }

    private ShaderModule* Module(string code)
    {
        var src = Str(code);
        var wgsl = new ShaderModuleWGSLDescriptor { Chain = new ChainedStruct { SType = SType.ShaderModuleWgslDescriptor }, Code = src };
        var d = new ShaderModuleDescriptor { NextInChain = (ChainedStruct*)&wgsl };
        var m = _w.DeviceCreateShaderModule(_device, &d);
        Marshal.FreeCoTaskMem((nint)src);
        Check();
        return m;
    }

    private static BindGroupLayoutEntry BufferEntry(uint binding, ShaderStage vis, BufferBindingType type) =>
        new() { Binding = binding, Visibility = vis, Buffer = new BufferBindingLayout { Type = type } };

    private static BindGroupLayoutEntry TextureEntry(uint binding, TextureSampleType type, TextureViewDimension dim) =>
        new() { Binding = binding, Visibility = ShaderStage.Fragment, Texture = new TextureBindingLayout { SampleType = type, ViewDimension = dim } };

    private static BindGroupLayoutEntry SamplerEntry(uint binding, SamplerBindingType type) =>
        new() { Binding = binding, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = type } };

    private BindGroupLayout* Layout(params BindGroupLayoutEntry[] entries)
    {
        fixed (BindGroupLayoutEntry* e = entries)
        {
            var d = new BindGroupLayoutDescriptor { EntryCount = (nuint)entries.Length, Entries = e };
            return _w.DeviceCreateBindGroupLayout(_device, &d);
        }
    }

    private RenderPipeline* Pipeline(ShaderModule* mod, string vs, string? fs, BindGroupLayout* bgl, TextureFormat color, bool depth, bool depthWrite, bool vertices, bool shadowBias)
    {
        var pld = new PipelineLayoutDescriptor { BindGroupLayoutCount = 1, BindGroupLayouts = &bgl };
        var layout = _w.DeviceCreatePipelineLayout(_device, &pld);

        var attrs = stackalloc VertexAttribute[3];
        attrs[0] = new VertexAttribute { Format = VertexFormat.Float32x3, Offset = 0, ShaderLocation = 0 };
        attrs[1] = new VertexAttribute { Format = VertexFormat.Float32x3, Offset = 12, ShaderLocation = 1 };
        attrs[2] = new VertexAttribute { Format = VertexFormat.Float32x2, Offset = 24, ShaderLocation = 2 };
        var vbl = new VertexBufferLayout { ArrayStride = 32, StepMode = VertexStepMode.Vertex, AttributeCount = 3, Attributes = attrs };

        var vsName = Str(vs);
        var fsName = fs != null ? Str(fs) : null;
        var target = new ColorTargetState { Format = color, Blend = null, WriteMask = ColorWriteMask.All };
        var fragment = new FragmentState { Module = mod, EntryPoint = fsName, TargetCount = color == TextureFormat.Undefined ? 0u : 1u, Targets = color == TextureFormat.Undefined ? null : &target };
        var stencil = new StencilFaceState { Compare = CompareFunction.Always };
        var ds = new DepthStencilState
        {
            Format = TextureFormat.Depth32float,
            DepthWriteEnabled = depthWrite,
            DepthCompare = depthWrite ? CompareFunction.Less : CompareFunction.Always,
            StencilFront = stencil,
            StencilBack = stencil,
            DepthBias = shadowBias ? 800 : 0,
            DepthBiasSlopeScale = shadowBias ? 2 : 0,
            DepthBiasClamp = shadowBias ? 0.01f : 0,
        };
        var d = new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = mod, EntryPoint = vsName, BufferCount = vertices ? 1u : 0u, Buffers = vertices ? &vbl : null },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, FrontFace = FrontFace.Ccw, CullMode = CullMode.None },
            DepthStencil = depth ? &ds : null,
            Multisample = new MultisampleState { Count = 1, Mask = 0xFFFFFFFF },
            Fragment = fs != null ? &fragment : null,
        };
        BenchHost.Trace($"pipeline {vs}/{fs}");
        var p = _w.DeviceCreateRenderPipeline(_device, &d);
        Marshal.FreeCoTaskMem((nint)vsName);
        if (fsName != null) Marshal.FreeCoTaskMem((nint)fsName);
        Check();
        return p;
    }

    private void CreatePipelines()
    {
        _sceneMod = Module(ShadersWgsl.Scene);
        _shadowMod = Module(ShadersWgsl.Shadow);
        _skyMod = Module(ShadersWgsl.Sky);
        _postMod = Module(ShadersWgsl.Post);

        _sceneBgl = Layout(
            BufferEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BufferBindingType.Uniform),
            BufferEntry(1, ShaderStage.Vertex, BufferBindingType.ReadOnlyStorage),
            BufferEntry(2, ShaderStage.Fragment, BufferBindingType.ReadOnlyStorage),
            TextureEntry(3, TextureSampleType.Float, TextureViewDimension.Dimension2DArray),
            TextureEntry(4, TextureSampleType.Float, TextureViewDimension.Dimension2DArray),
            TextureEntry(5, TextureSampleType.Float, TextureViewDimension.Dimension2DArray),
            TextureEntry(6, TextureSampleType.Depth, TextureViewDimension.Dimension2D),
            SamplerEntry(7, SamplerBindingType.Filtering),
            SamplerEntry(8, SamplerBindingType.Comparison));
        _shadowBgl = Layout(
            BufferEntry(0, ShaderStage.Vertex, BufferBindingType.Uniform),
            BufferEntry(1, ShaderStage.Vertex, BufferBindingType.ReadOnlyStorage));
        _skyBgl = Layout(BufferEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BufferBindingType.Uniform));
        _postBgl = Layout(
            BufferEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BufferBindingType.Uniform),
            TextureEntry(1, TextureSampleType.Float, TextureViewDimension.Dimension2D),
            SamplerEntry(2, SamplerBindingType.Filtering),
            TextureEntry(3, TextureSampleType.Float, TextureViewDimension.Dimension2D));

        if (Environment.GetEnvironmentVariable("PROLOOT_WGPU_PROBE") == "1")
        {
            // Диагностика: простейший конвейер без раскладки
            var pm = Module("@vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4<f32> { return vec4<f32>(f32(i), 0.0, 0.0, 1.0); }\n@fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }");
            BenchHost.Trace("probe module ok");
            var vsN = Str("vs"); var fsN = Str("fs");
            var tgt = new ColorTargetState { Format = _surfaceFormat, WriteMask = ColorWriteMask.All };
            var fr = new FragmentState { Module = pm, EntryPoint = fsN, TargetCount = 1, Targets = &tgt };
            var pd = new RenderPipelineDescriptor
            {
                Vertex = new VertexState { Module = pm, EntryPoint = vsN },
                Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList },
                Multisample = new MultisampleState { Count = 1, Mask = 0xFFFFFFFF },
                Fragment = &fr,
            };
            BenchHost.Trace($"probe pipeline (sizeof RPD={sizeof(RenderPipelineDescriptor)}, VS={sizeof(VertexState)}, FS={sizeof(FragmentState)}, DS={sizeof(DepthStencilState)})");
            _w.DeviceCreateRenderPipeline(_device, &pd);
            BenchHost.Trace("probe pipeline ok " + (_error ?? ""));
        }
        _postPipe = Pipeline(_postMod, "vsFull", "fsPost", _postBgl, _surfaceFormat, false, false, false, false);
        _skyPipe = Pipeline(_skyMod, "vsFull", "fsSky", _skyBgl, TextureFormat.Rgba16float, true, false, false, false);
        _scenePipe = Pipeline(_sceneMod, "vsMain", "fsMain", _sceneBgl, TextureFormat.Rgba16float, true, true, true, false);
        // Пустой фрагментный шейдер: на DirectX 12 конвейер только с вершинным шейдером падал
        _shadowPipe = Pipeline(_shadowMod, "vsShadow", "fsShadow", _shadowBgl, TextureFormat.Undefined, true, true, true, true);
    }

    private WBuffer* GpuBuffer<T>(T[] data, BufferUsage usage, out ulong size) where T : unmanaged
    {
        size = (ulong)(data.Length * sizeof(T));
        size = (size + 3) & ~3UL;
        var d = new BufferDescriptor { Usage = usage | BufferUsage.CopyDst, Size = Math.Max(size, 16) };
        var b = _w.DeviceCreateBuffer(_device, &d);
        fixed (T* p = data) _w.QueueWriteBuffer(_queue, b, 0, p, (nuint)(data.Length * sizeof(T)));
        return b;
    }

    public void Upload(Scene scene)
    {
        foreach (var m in scene.Meshes)
        {
            var vb = GpuBuffer(m.Vertices, BufferUsage.Vertex, out var vs);
            var ib = GpuBuffer(m.Indices, BufferUsage.Index, out var isz);
            _meshes.Add(((nint)vb, vs, (nint)ib, isz, m.Indices.Length));
        }
        _instBuf = GpuBuffer(scene.Instances, BufferUsage.Storage, out var instSize);
        var lights = scene.Lights.Length > 0 ? scene.Lights : [new LightData()];
        _lightBuf = GpuBuffer(lights, BufferUsage.Storage, out var lightSize);
        _groups = scene.Groups;

        var t = scene.Textures;
        var sets = new[] { t.Albedo, t.Normal, t.Orm };
        for (int s = 0; s < 3; s++)
        {
            var tex = Tex((uint)t.Size, (uint)t.Size, (uint)t.Layers, (uint)t.Mips, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst);
            for (int layer = 0; layer < t.Layers; layer++)
                for (int mip = 0; mip < t.Mips; mip++)
                {
                    var size = (uint)Math.Max(1, t.Size >> mip);
                    var dst = new ImageCopyTexture { Texture = tex, MipLevel = (uint)mip, Origin = new Origin3D(0, 0, (uint)layer), Aspect = TextureAspect.All };
                    var layout = new TextureDataLayout { Offset = 0, BytesPerRow = size * 4, RowsPerImage = size };
                    var extent = new Extent3D(size, size, 1);
                    fixed (byte* p = sets[s][layer][mip])
                        _w.QueueWriteTexture(_queue, &dst, p, (nuint)sets[s][layer][mip].Length, &layout, &extent);
                }
            _texViews[s] = View(tex, TextureFormat.Rgba8Unorm, TextureViewDimension.Dimension2DArray, (uint)t.Mips, (uint)t.Layers);
        }

        BindGroup* Group(BindGroupLayout* layout, BindGroupEntry[] entries)
        {
            fixed (BindGroupEntry* e = entries)
            {
                var d = new BindGroupDescriptor { Layout = layout, EntryCount = (nuint)entries.Length, Entries = e };
                return _w.DeviceCreateBindGroup(_device, &d);
            }
        }
        BindGroupEntry Buf(uint b, WBuffer* buf, ulong size) => new() { Binding = b, Buffer = buf, Offset = 0, Size = size };
        BindGroupEntry TexE(uint b, TextureView* v) => new() { Binding = b, TextureView = v };
        BindGroupEntry Samp(uint b, Sampler* s) => new() { Binding = b, Sampler = s };
        var frameSize = (ulong)sizeof(FrameConstants);

        var genViews = GenerateVariants(t, Group, Buf, TexE, Samp);
        _sceneBgs = new nint[genViews.Length / 3];
        for (int c = 0; c < _sceneBgs.Length; c++)
            _sceneBgs[c] = (nint)Group(_sceneBgl,
            [
                Buf(0, _frameBuf, frameSize), Buf(1, _instBuf, instSize), Buf(2, _lightBuf, lightSize),
                TexE(3, (TextureView*)genViews[c * 3]), TexE(4, (TextureView*)genViews[c * 3 + 1]), TexE(5, (TextureView*)genViews[c * 3 + 2]), TexE(6, _shadowView),
                Samp(7, _aniso), Samp(8, _cmp),
            ]);
        _shadowBg = Group(_shadowBgl, [Buf(0, _frameBuf, frameSize), Buf(1, _instBuf, instSize)]);
        _skyBg = Group(_skyBgl, [Buf(0, _frameBuf, frameSize)]);
        if (_overlayView == null) ConfigureOverlay(1, 1);
        _postBg = Group(_postBgl, [Buf(0, _frameBuf, frameSize), TexE(1, _hdrView), Samp(2, _linear), TexE(3, _overlayView)]);
        Check();
    }

    private Texture* _overlayTex;
    private TextureView* _overlayView;
    private int _overlayW, _overlayH;

    public void ConfigureOverlay(int width, int height)
    {
        _overlayW = width;
        _overlayH = height;
        _overlayTex = Tex((uint)width, (uint)height, 1, 1, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst);
        _overlayView = View(_overlayTex, TextureFormat.Rgba8Unorm, TextureViewDimension.Dimension2D, 1, 1);
        UpdateOverlay(new byte[width * height * 4]);
    }

    public void UpdateOverlay(byte[] rgba)
    {
        if (_overlayTex == null || rgba.Length < _overlayW * _overlayH * 4) return;
        var dst = new ImageCopyTexture { Texture = _overlayTex, MipLevel = 0, Origin = new Origin3D(0, 0, 0), Aspect = TextureAspect.All };
        var layout = new TextureDataLayout { Offset = 0, BytesPerRow = (uint)_overlayW * 4, RowsPerImage = (uint)_overlayH };
        var extent = new Extent3D((uint)_overlayW, (uint)_overlayH, 1);
        fixed (byte* p = rgba)
            _w.QueueWriteTexture(_queue, &dst, p, (nuint)(_overlayW * _overlayH * 4), &layout, &extent);
    }

    private nint[] _sceneBgs = [];

    private delegate BindGroup* GroupFn(BindGroupLayout* layout, BindGroupEntry[] entries);
    private delegate BindGroupEntry BufFn(uint b, WBuffer* buf, ulong size);
    private delegate BindGroupEntry TexFn(uint b, TextureView* v);
    private delegate BindGroupEntry SampFn(uint b, Sampler* s);

    /// <summary>Варианты материалов рисует видеокарта (ShadersWgsl.Gen). Возвращает виды [вариант × 3 + набор].</summary>
    private nint[] GenerateVariants(TextureSet src, GroupFn group, BufFn buf, TexFn texE, SampFn samp)
    {
        int size = _preset.TextureSize, chunks = Math.Max(1, _preset.Chunks);
        uint mips = (uint)MaterialVariants.Mips(size);
        var mod = Module(ShadersWgsl.Gen);
        var bgl = Layout(
            BufferEntry(0, ShaderStage.Fragment, BufferBindingType.ReadOnlyStorage),
            TextureEntry(1, TextureSampleType.Float, TextureViewDimension.Dimension2DArray),
            SamplerEntry(2, SamplerBindingType.Filtering));
        var pipe = Pipeline(mod, "vsGen", "fsGen", bgl, TextureFormat.Rgba8Unorm, false, false, false, false);
        var wrap = MakeSampler(AddressMode.Repeat, 1, CompareFunction.Undefined);

        var jobs = MaterialVariants.Jobs(chunks, size, src.Layers, src.Size).ToArray();
        var pars = jobs.Select(j => new GenConstants { G0 = j.G0, G1 = j.G1 }).ToArray();
        var parBuf = GpuBuffer(pars, BufferUsage.Storage, out var parSize);
        var groups = new BindGroup*[3];
        for (int s = 0; s < 3; s++) groups[s] = group(bgl, [buf(0, parBuf, parSize), texE(1, _texViews[s]), samp(2, wrap)]);

        var tex = new nint[chunks * 3];
        var views = new nint[chunks * 3];
        for (int i = 0; i < tex.Length; i++)
        {
            tex[i] = (nint)Tex((uint)size, (uint)size, (uint)src.Layers, mips, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.RenderAttachment);
            views[i] = (nint)View((Texture*)tex[i], TextureFormat.Rgba8Unorm, TextureViewDimension.Dimension2DArray, mips, (uint)src.Layers);
        }

        var enc = _w.DeviceCreateCommandEncoder(_device, null);
        var temp = new List<nint>(jobs.Length);
        for (int k = 0; k < jobs.Length; k++)
        {
            var j = jobs[k];
            var vd = new TextureViewDescriptor
            {
                Format = TextureFormat.Rgba8Unorm, Dimension = TextureViewDimension.Dimension2D,
                BaseMipLevel = (uint)j.Mip, MipLevelCount = 1, BaseArrayLayer = (uint)j.Layer, ArrayLayerCount = 1, Aspect = TextureAspect.All,
            };
            var view = _w.TextureCreateView((Texture*)tex[j.Chunk * 3 + j.Set], &vd);
            temp.Add((nint)view);
            var color = new RenderPassColorAttachment
            {
                View = view, DepthSlice = uint.MaxValue, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new WColor(0, 0, 0, 0),
            };
            var rp = new RenderPassDescriptor { ColorAttachmentCount = 1, ColorAttachments = &color };
            var pass = _w.CommandEncoderBeginRenderPass(enc, &rp);
            _w.RenderPassEncoderSetPipeline(pass, pipe);
            _w.RenderPassEncoderSetBindGroup(pass, 0, groups[j.Set], 0, null);
            _w.RenderPassEncoderDraw(pass, 3, 1, 0, (uint)k);
            _w.RenderPassEncoderEnd(pass);
            _w.RenderPassEncoderRelease(pass);
        }
        var cmd = _w.CommandEncoderFinish(enc, null);
        _w.QueueSubmit(_queue, 1, &cmd);
        _w.CommandBufferRelease(cmd);
        _w.CommandEncoderRelease(enc);
        foreach (var v in temp) _w.TextureViewRelease((TextureView*)v);
        BenchHost.Trace($"variants: {chunks} × 3 × {src.Layers} @ {size}, {jobs.Length} draws");
        Check();
        return views;
    }

    private void DrawGroups(RenderPassEncoder* pass, bool scene = false)
    {
        int chunk = -1;
        foreach (var g in _groups)
        {
            if (g.Count == 0) continue;
            if (scene && g.Chunk != chunk) _w.RenderPassEncoderSetBindGroup(pass, 0, (BindGroup*)_sceneBgs[chunk = g.Chunk], 0, null);
            var m = _meshes[g.Mesh];
            _w.RenderPassEncoderSetVertexBuffer(pass, 0, (WBuffer*)m.Vb, 0, m.VbSize);
            _w.RenderPassEncoderSetIndexBuffer(pass, (WBuffer*)m.Ib, IndexFormat.Uint32, 0, m.IbSize);
            _w.RenderPassEncoderDrawIndexed(pass, (uint)m.Count, (uint)g.Count, 0, 0, (uint)g.FirstInstance);
        }
    }

    private void Encode(CommandEncoder* enc, TextureView* output, RenderPipeline* post)
    {
        // 1. Тени
        var shadowDs = new RenderPassDepthStencilAttachment
        {
            View = _shadowView, DepthLoadOp = LoadOp.Clear, DepthStoreOp = StoreOp.Store, DepthClearValue = 1,
        };
        var rp = new RenderPassDescriptor { ColorAttachmentCount = 0, DepthStencilAttachment = &shadowDs };
        var pass = _w.CommandEncoderBeginRenderPass(enc, &rp);
        _w.RenderPassEncoderSetPipeline(pass, _shadowPipe);
        _w.RenderPassEncoderSetBindGroup(pass, 0, _shadowBg, 0, null);
        DrawGroups(pass);
        _w.RenderPassEncoderEnd(pass);
        _w.RenderPassEncoderRelease(pass);

        // 2. Небо и сцена в HDR
        var color = new RenderPassColorAttachment
        {
            View = _hdrView, DepthSlice = uint.MaxValue, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new WColor(0, 0, 0, 1),
        };
        var depth = new RenderPassDepthStencilAttachment
        {
            View = _depthView, DepthLoadOp = LoadOp.Clear, DepthStoreOp = StoreOp.Store, DepthClearValue = 1,
        };
        rp = new RenderPassDescriptor { ColorAttachmentCount = 1, ColorAttachments = &color, DepthStencilAttachment = &depth };
        pass = _w.CommandEncoderBeginRenderPass(enc, &rp);
        _w.RenderPassEncoderSetPipeline(pass, _skyPipe);
        _w.RenderPassEncoderSetBindGroup(pass, 0, _skyBg, 0, null);
        _w.RenderPassEncoderDraw(pass, 3, 1, 0, 0);
        _w.RenderPassEncoderSetPipeline(pass, _scenePipe);
        DrawGroups(pass, scene: true);
        _w.RenderPassEncoderEnd(pass);
        _w.RenderPassEncoderRelease(pass);

        // 3. Пост-обработка
        var outColor = new RenderPassColorAttachment
        {
            View = output, DepthSlice = uint.MaxValue, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new WColor(0, 0, 0, 1),
        };
        rp = new RenderPassDescriptor { ColorAttachmentCount = 1, ColorAttachments = &outColor };
        pass = _w.CommandEncoderBeginRenderPass(enc, &rp);
        _w.RenderPassEncoderSetPipeline(pass, post);
        _w.RenderPassEncoderSetBindGroup(pass, 0, _postBg, 0, null);
        _w.RenderPassEncoderDraw(pass, 3, 1, 0, 0);
        _w.RenderPassEncoderEnd(pass);
        _w.RenderPassEncoderRelease(pass);
    }

    private void Submit(CommandEncoder* enc)
    {
        var cmd = _w.CommandEncoderFinish(enc, null);
        _w.QueueSubmit(_queue, 1, &cmd);
        _w.CommandBufferRelease(cmd);
        _w.CommandEncoderRelease(enc);
    }

    public void Render(in FrameConstants frame)
    {
        SurfaceTexture st = default;
        _w.SurfaceGetCurrentTexture(_surface, &st);
        if (st.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            if (st.Texture != null) _w.TextureRelease(st.Texture);
            Reconfigure();
            return;
        }
        var view = _w.TextureCreateView(st.Texture, null);
        var f = frame;
        _w.QueueWriteBuffer(_queue, _frameBuf, 0, &f, (nuint)sizeof(FrameConstants));
        var enc = _w.DeviceCreateCommandEncoder(_device, null);
        Encode(enc, view, _postPipe);
        Submit(enc);
        _w.SurfacePresent(_surface);
        _w.TextureViewRelease(view);
        _w.TextureRelease(st.Texture);
        Check();
    }

    public byte[] Screenshot(in FrameConstants frame, out int width, out int height)
    {
        width = _preset.Width;
        height = _preset.Height;
        _postShotPipe = _postShotPipe != null ? _postShotPipe
            : Pipeline(_postMod, "vsFull", "fsPost", _postBgl, TextureFormat.Rgba8Unorm, false, false, false, false);
        var tex = Tex((uint)width, (uint)height, 1, 1, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc);
        var view = View(tex, TextureFormat.Rgba8Unorm, TextureViewDimension.Dimension2D, 1, 1);
        var f = frame;
        f.Output = new System.Numerics.Vector4(width, height, 0, frame.Output.W);
        _w.QueueWriteBuffer(_queue, _frameBuf, 0, &f, (nuint)sizeof(FrameConstants));

        uint rowBytes = (uint)width * 4, padded = (rowBytes + 255) & ~255u;
        var bd = new BufferDescriptor { Usage = BufferUsage.MapRead | BufferUsage.CopyDst, Size = (ulong)padded * (ulong)height };
        var readback = _w.DeviceCreateBuffer(_device, &bd);

        var enc = _w.DeviceCreateCommandEncoder(_device, null);
        Encode(enc, view, _postShotPipe);
        var src = new ImageCopyTexture { Texture = tex, MipLevel = 0, Aspect = TextureAspect.All };
        var dst = new ImageCopyBuffer { Buffer = readback, Layout = new TextureDataLayout { Offset = 0, BytesPerRow = padded, RowsPerImage = (uint)height } };
        var size = new Extent3D((uint)width, (uint)height, 1);
        _w.CommandEncoderCopyTextureToBuffer(enc, &src, &dst, &size);
        Submit(enc);

        bool done = false;
        _w.BufferMapAsync(readback, MapMode.Read, 0, (nuint)bd.Size, new PfnBufferMapCallback((status, _) =>
        {
            if (status != BufferMapAsyncStatus.Success) _error ??= "map " + status;
            done = true;
        }), null);
        for (int i = 0; i < 1000 && !done; i++) _ext.DevicePoll(_device, true, null);
        Check();
        var data = (byte*)_w.BufferGetMappedRange(readback, 0, (nuint)bd.Size);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            Marshal.Copy((nint)(data + y * padded), pixels, y * (int)rowBytes, (int)rowBytes);
        _w.BufferUnmap(readback);
        _w.BufferRelease(readback);
        _w.TextureViewRelease(view);
        _w.TextureRelease(tex);
        return pixels;
    }

    public void Dispose()
    {
        // Процесс теста завершается сразу после замера — драйвер освобождает всё сам.
        // Освобождаем только поверхность и устройство, чтобы окно корректно закрылось.
        if (_surface != null) _w?.SurfaceRelease(_surface);
        if (_device != null) _w?.DeviceRelease(_device);
        if (_instance != null) _w?.InstanceRelease(_instance);
    }
}
