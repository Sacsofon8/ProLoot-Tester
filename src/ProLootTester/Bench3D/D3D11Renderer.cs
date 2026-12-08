using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using D3DMapFlags = Vortice.Direct3D11.MapFlags;

namespace ProLootTester.Bench3D;

/// <summary>Отрисовка через Direct3D 11.</summary>
internal sealed unsafe class D3D11Renderer : IRenderer
{
    private ID3D11Device _dev = null!;
    private ID3D11DeviceContext _ctx = null!;
    private IDXGISwapChain1 _swap = null!;
    private ID3D11RenderTargetView _backRtv = null!;
    private bool _tearing;
    private int _outW, _outH;
    private BenchPreset _preset = null!;

    private ID3D11VertexShader _vsMain = null!, _vsShadow = null!, _vsFull = null!, _vsPost = null!;
    private ID3D11PixelShader _psMain = null!, _psSky = null!, _psPost = null!;
    private ID3D11InputLayout _layout = null!;
    private ID3D11Buffer _frameCb = null!, _drawCb = null!;
    private ID3D11RasterizerState _raster = null!, _rasterShadow = null!;
    private ID3D11DepthStencilState _depthOn = null!, _depthOff = null!;
    private ID3D11SamplerState _aniso = null!, _cmp = null!, _linear = null!;

    private ID3D11Texture2D _hdr = null!, _depth = null!, _shadow = null!;
    private ID3D11RenderTargetView _hdrRtv = null!;
    private ID3D11ShaderResourceView _hdrSrv = null!, _shadowSrv = null!;
    private ID3D11DepthStencilView _depthDsv = null!, _shadowDsv = null!;

    private readonly List<(ID3D11Buffer Vb, ID3D11Buffer Ib, int IndexCount)> _meshes = [];
    private ID3D11Buffer _instances = null!, _lights = null!;
    private ID3D11ShaderResourceView _instSrv = null!, _lightSrv = null!;
    private ID3D11Texture2D[] _tex = [];
    private ID3D11ShaderResourceView[] _texSrv = [];
    private DrawGroup[] _groups = [];
    private ID3D11Texture2D? _overlay;
    private ID3D11ShaderResourceView? _overlaySrv;
    private int _overlayW = 1, _overlayH = 1;

    public string AdapterName { get; private set; } = "";
    public ulong VideoMemory { get; private set; }
    public bool OutputSrgb => false;

    public void Init(NativeWindow window, int outWidth, int outHeight, BenchPreset preset, bool allowSoftware)
    {
        _outW = outWidth;
        _outH = outHeight;
        _preset = preset;

        IDXGIAdapter1? adapter = null;
        try
        {
            adapter = Services.GpuBenchmark.PickAdapter(out var info);
            AdapterName = info.Name;
            VideoMemory = info.DedicatedBytes;
        }
        catch when (allowSoftware) { adapter = null; }

        if (adapter != null)
        {
            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_0], out ID3D11Device dev, out ID3D11DeviceContext ctx).CheckError();
            _dev = dev;
            _ctx = ctx;
            adapter.Dispose();
        }
        else
        {
            D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_0], out ID3D11Device dev, out ID3D11DeviceContext ctx).CheckError();
            _dev = dev;
            _ctx = ctx;
            AdapterName = "Microsoft Basic Render Driver (WARP)";
        }

        // Цепочка показа: flip-модель, без вертикальной синхронизации (с разрывом кадра, если можно)
        using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);
        using (var f5 = factory.QueryInterfaceOrNull<IDXGIFactory5>())
            _tearing = f5 != null && f5.PresentAllowTearing;
        var desc = new SwapChainDescription1
        {
            Width = (uint)outWidth,
            Height = (uint)outHeight,
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new SampleDescription(1, 0),
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Ignore,
            Flags = _tearing ? SwapChainFlags.AllowTearing : SwapChainFlags.None,
        };
        _swap = factory.CreateSwapChainForHwnd(_dev, window.Hwnd, desc);
        factory.MakeWindowAssociation(window.Hwnd, WindowAssociationFlags.IgnoreAll);
        using (var back = _swap.GetBuffer<ID3D11Texture2D>(0))
            _backRtv = _dev.CreateRenderTargetView(back);

        // Шейдеры
        var vsMain = Compile(ShadersHlsl.Scene, "VSMain", "vs_5_0");
        _vsMain = _dev.CreateVertexShader(vsMain.Span);
        _vsShadow = _dev.CreateVertexShader(Compile(ShadersHlsl.Scene, "VSShadow", "vs_5_0").Span);
        _psMain = _dev.CreatePixelShader(Compile(ShadersHlsl.Scene, "PSMain", "ps_5_0").Span);
        _vsFull = _dev.CreateVertexShader(Compile(ShadersHlsl.Sky, "VSFull", "vs_5_0").Span);
        _psSky = _dev.CreatePixelShader(Compile(ShadersHlsl.Sky, "PSSky", "ps_5_0").Span);
        _vsPost = _dev.CreateVertexShader(Compile(ShadersHlsl.Post, "VSFull", "vs_5_0").Span);
        _psPost = _dev.CreatePixelShader(Compile(ShadersHlsl.Post, "PSPost", "ps_5_0").Span);
        _layout = _dev.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0),
        ], vsMain.Span);

        _frameCb = _dev.CreateBuffer(new BufferDescription((uint)sizeof(FrameConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        _drawCb = _dev.CreateBuffer(new BufferDescription(16, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));

        _raster = _dev.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
        _rasterShadow = _dev.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthBias = 800, SlopeScaledDepthBias = 2.0f, DepthBiasClamp = 0.01f });
        _depthOn = _dev.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.Less));
        _depthOff = _dev.CreateDepthStencilState(new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always));
        _aniso = _dev.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap, 0, 8, ComparisonFunction.Never, new Color4(0, 0, 0, 0), 0, float.MaxValue));
        _cmp = _dev.CreateSamplerState(new SamplerDescription(Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.LessEqual, new Color4(1, 1, 1, 1), 0, float.MaxValue));
        _linear = _dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.Never, new Color4(0, 0, 0, 0), 0, float.MaxValue));

        // Цели отрисовки
        _hdr = _dev.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)preset.Width, (uint)preset.Height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _hdrRtv = _dev.CreateRenderTargetView(_hdr);
        _hdrSrv = _dev.CreateShaderResourceView(_hdr);
        _depth = _dev.CreateTexture2D(new Texture2DDescription(Format.D32_Float, (uint)preset.Width, (uint)preset.Height, 1, 1, BindFlags.DepthStencil));
        _depthDsv = _dev.CreateDepthStencilView(_depth);
        _shadow = _dev.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, (uint)preset.ShadowSize, (uint)preset.ShadowSize, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource));
        _shadowDsv = _dev.CreateDepthStencilView(_shadow, new DepthStencilViewDescription(_shadow, DepthStencilViewDimension.Texture2D, Format.D32_Float));
        _shadowSrv = _dev.CreateShaderResourceView(_shadow, new ShaderResourceViewDescription(_shadow, ShaderResourceViewDimension.Texture2D, Format.R32_Float));
    }

    private static ReadOnlyMemory<byte> Compile(string src, string entry, string profile) =>
        Compiler.Compile(src, entry, "bench3d.hlsl", profile, ShaderFlags.OptimizationLevel3);

    public void ConfigureOverlay(int width, int height)
    {
        _overlayW = width;
        _overlayH = height;
        _overlay?.Dispose();
        _overlaySrv?.Dispose();
        _overlay = _dev.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.ShaderResource));
        _overlaySrv = _dev.CreateShaderResourceView(_overlay);
    }

    public void UpdateOverlay(byte[] rgba)
    {
        if (_overlay == null || rgba.Length < _overlayW * _overlayH * 4) return;
        fixed (byte* p = rgba) _ctx.UpdateSubresource(_overlay, 0, null, (IntPtr)p, (uint)(_overlayW * 4), 0);
    }

    private ID3D11Buffer Buffer<T>(T[] data, BindFlags bind, ResourceOptionFlags misc = ResourceOptionFlags.None) where T : unmanaged
    {
        fixed (T* p = data)
            return _dev.CreateBuffer(new BufferDescription((uint)(data.Length * sizeof(T)), bind, ResourceUsage.Immutable, CpuAccessFlags.None, misc, misc == ResourceOptionFlags.BufferStructured ? (uint)sizeof(T) : 0),
                new SubresourceData((IntPtr)p));
    }

    public void Upload(Scene scene)
    {
        if (_overlay == null) ConfigureOverlay(1, 1);
        foreach (var m in scene.Meshes)
            _meshes.Add((Buffer(m.Vertices, BindFlags.VertexBuffer), Buffer(m.Indices, BindFlags.IndexBuffer), m.Indices.Length));
        _instances = Buffer(scene.Instances, BindFlags.ShaderResource, ResourceOptionFlags.BufferStructured);
        _instSrv = _dev.CreateShaderResourceView(_instances);
        var lights = scene.Lights.Length > 0 ? scene.Lights : [new LightData()];
        _lights = Buffer(lights, BindFlags.ShaderResource, ResourceOptionFlags.BufferStructured);
        _lightSrv = _dev.CreateShaderResourceView(_lights);
        _groups = scene.Groups;

        var t = scene.Textures;
        _tex = new ID3D11Texture2D[3];
        _texSrv = new ID3D11ShaderResourceView[3];
        var sets = new[] { t.Albedo, t.Normal, t.Orm };
        for (int s = 0; s < 3; s++)
        {
            var handles = new List<GCHandle>();
            var init = new SubresourceData[t.Layers * t.Mips];
            for (int layer = 0; layer < t.Layers; layer++)
                for (int mip = 0; mip < t.Mips; mip++)
                {
                    var data = sets[s][layer][mip];
                    var h = GCHandle.Alloc(data, GCHandleType.Pinned);
                    handles.Add(h);
                    init[layer * t.Mips + mip] = new SubresourceData(h.AddrOfPinnedObject(), (uint)(Math.Max(1, t.Size >> mip) * 4));
                }
            _tex[s] = _dev.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)t.Size, (uint)t.Size, (uint)t.Layers, (uint)t.Mips, BindFlags.ShaderResource), init);
            foreach (var h in handles) h.Free();
            _texSrv[s] = _dev.CreateShaderResourceView(_tex[s]);
        }
        GenerateVariants(t);
    }

    // Варианты материалов: [вариант × 3 + набор]
    private ID3D11Texture2D[] _gen = [];
    private ID3D11ShaderResourceView[] _genSrv = [];

    private void GenerateVariants(TextureSet src)
    {
        int size = _preset.TextureSize, chunks = Math.Max(1, _preset.Chunks), mips = MaterialVariants.Mips(size);
        _gen = new ID3D11Texture2D[chunks * 3];
        _genSrv = new ID3D11ShaderResourceView[chunks * 3];
        for (int i = 0; i < _gen.Length; i++)
        {
            _gen[i] = _dev.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)size, (uint)size, (uint)src.Layers, (uint)mips,
                BindFlags.ShaderResource | BindFlags.RenderTarget));
            _genSrv[i] = _dev.CreateShaderResourceView(_gen[i]);
        }

        using var vs = _dev.CreateVertexShader(Compile(ShadersHlsl.Gen, "VSGen", "vs_5_0").Span);
        using var ps = _dev.CreatePixelShader(Compile(ShadersHlsl.Gen, "PSGen", "ps_5_0").Span);
        using var cb = _dev.CreateBuffer(new BufferDescription(32, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        using var wrap = _dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap, 0, 1, ComparisonFunction.Never, new Color4(0, 0, 0, 0), 0, float.MaxValue));
        _ctx.IASetInputLayout(null);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _ctx.VSSetShader(vs);
        _ctx.PSSetShader(ps);
        _ctx.PSSetConstantBuffer(0, cb);
        _ctx.PSSetSampler(0, wrap);
        _ctx.RSSetState(_raster);
        _ctx.OMSetDepthStencilState(_depthOff);
        int n = 0;
        foreach (var job in MaterialVariants.Jobs(chunks, size, src.Layers, src.Size))
        {
            var target = _gen[job.Chunk * 3 + job.Set];
            var rd = new RenderTargetViewDescription { Format = Format.R8G8B8A8_UNorm };
            SetEnum(ref rd.ViewDimension, 5); // TEXTURE2DARRAY
            rd.Texture2DArray.MipSlice = (uint)job.Mip;
            rd.Texture2DArray.FirstArraySlice = (uint)job.Layer;
            rd.Texture2DArray.ArraySize = 1;
            using var rtv = _dev.CreateRenderTargetView(target, rd);
            Write(cb, new GenConstants { G0 = job.G0, G1 = job.G1 });
            _ctx.PSSetShaderResource(0, _texSrv[job.Set]);
            _ctx.OMSetRenderTargets(rtv);
            _ctx.RSSetViewport(0, 0, job.Size, job.Size);
            _ctx.Draw(3, 0);
            if (++n % 256 == 0) _ctx.Flush();
        }
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        _ctx.PSSetShaderResource(0, null!);
        _ctx.Flush();
        BenchHost.Trace($"variants: {chunks} × 3 × {src.Layers} @ {size}, {n} draws");
    }

    private static void SetEnum<T>(ref T field, int value) where T : unmanaged, Enum => Unsafe.As<T, int>(ref field) = value;

    private void Write<T>(ID3D11Buffer buffer, in T value) where T : unmanaged
    {
        var map = _ctx.Map(buffer, 0, MapMode.WriteDiscard, D3DMapFlags.None);
        *(T*)map.DataPointer = value;
        _ctx.Unmap(buffer, 0);
    }

    private void BindChunk(int c)
    {
        _ctx.PSSetShaderResource(2, _genSrv[c * 3]);
        _ctx.PSSetShaderResource(3, _genSrv[c * 3 + 1]);
        _ctx.PSSetShaderResource(4, _genSrv[c * 3 + 2]);
    }

    private void DrawScene(bool shadow)
    {
        _ctx.IASetInputLayout(_layout);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _ctx.VSSetShader(shadow ? _vsShadow : _vsMain);
        _ctx.VSSetConstantBuffer(0, _frameCb);
        _ctx.VSSetConstantBuffer(1, _drawCb);
        _ctx.VSSetShaderResource(0, _instSrv);
        if (shadow) _ctx.PSSetShader(null);
        else
        {
            _ctx.PSSetShader(_psMain);
            _ctx.PSSetConstantBuffer(0, _frameCb);
            _ctx.PSSetShaderResource(1, _lightSrv);
            BindChunk(0);
            _ctx.PSSetShaderResource(5, _shadowSrv);
            _ctx.PSSetSampler(0, _aniso);
            _ctx.PSSetSampler(1, _cmp);
        }
        int chunk = 0;
        foreach (var g in _groups)
        {
            if (g.Count == 0) continue;
            if (!shadow && g.Chunk != chunk) BindChunk(chunk = g.Chunk);
            var (vb, ib, count) = _meshes[g.Mesh];
            Write(_drawCb, new System.Numerics.Vector4(BitConverter.Int32BitsToSingle(g.FirstInstance), 0, 0, 0));
            _ctx.IASetVertexBuffer(0, vb, 32, 0);
            _ctx.IASetIndexBuffer(ib, Format.R32_UInt, 0);
            _ctx.DrawIndexedInstanced((uint)count, (uint)g.Count, 0, 0, 0);
        }
    }

    private void Passes(in FrameConstants frame, ID3D11RenderTargetView output, int outW, int outH)
    {
        Write(_frameCb, frame);

        // 1. Тени
        _ctx.PSSetShaderResource(5, null!);
        _ctx.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>(), _shadowDsv);
        _ctx.ClearDepthStencilView(_shadowDsv, DepthStencilClearFlags.Depth, 1, 0);
        _ctx.RSSetViewport(0, 0, _preset.ShadowSize, _preset.ShadowSize);
        _ctx.RSSetState(_rasterShadow);
        _ctx.OMSetDepthStencilState(_depthOn);
        DrawScene(shadow: true);

        // 2. Небо и сцена в HDR
        _ctx.OMSetRenderTargets(_hdrRtv, _depthDsv);
        _ctx.ClearDepthStencilView(_depthDsv, DepthStencilClearFlags.Depth, 1, 0);
        _ctx.RSSetViewport(0, 0, _preset.Width, _preset.Height);
        _ctx.RSSetState(_raster);
        _ctx.OMSetDepthStencilState(_depthOff);
        _ctx.IASetInputLayout(null);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _ctx.VSSetShader(_vsFull);
        _ctx.VSSetConstantBuffer(0, _frameCb);
        _ctx.PSSetShader(_psSky);
        _ctx.PSSetConstantBuffer(0, _frameCb);
        _ctx.Draw(3, 0);
        _ctx.OMSetDepthStencilState(_depthOn);
        DrawScene(shadow: false);

        // 3. Пост-обработка в окно
        _ctx.OMSetRenderTargets(output);
        _ctx.RSSetViewport(0, 0, outW, outH);
        _ctx.OMSetDepthStencilState(_depthOff);
        _ctx.IASetInputLayout(null);
        _ctx.VSSetShader(_vsPost);
        _ctx.VSSetConstantBuffer(0, _frameCb);
        _ctx.PSSetShader(_psPost);
        _ctx.PSSetConstantBuffer(0, _frameCb);
        _ctx.PSSetShaderResource(0, _hdrSrv);
        _ctx.PSSetShaderResource(1, _overlaySrv!);
        _ctx.PSSetSampler(0, _linear);
        _ctx.Draw(3, 0);
        _ctx.PSSetShaderResource(0, null!);
    }

    public void Render(in FrameConstants frame)
    {
        Passes(frame, _backRtv, _outW, _outH);
        _swap.Present(0, _tearing ? PresentFlags.AllowTearing : PresentFlags.None);
    }

    public byte[] Screenshot(in FrameConstants frame, out int width, out int height)
    {
        width = _preset.Width;
        height = _preset.Height;
        using var tex = _dev.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
        using var rtv = _dev.CreateRenderTargetView(tex);
        var f = frame;
        f.Output = new System.Numerics.Vector4(width, height, 0, frame.Output.W);
        Passes(f, rtv, width, height);
        using var staging = _dev.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        _ctx.CopyResource(staging, tex);
        var map = _ctx.Map(staging, 0, MapMode.Read, D3DMapFlags.None);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            Marshal.Copy(map.DataPointer + (nint)(y * map.RowPitch), pixels, y * width * 4, width * 4);
        _ctx.Unmap(staging, 0);
        return pixels;
    }

    public void Dispose()
    {
        _ctx?.ClearState();
        foreach (var (vb, ib, _) in _meshes) { vb.Dispose(); ib.Dispose(); }
        foreach (var t in _genSrv) t?.Dispose();
        foreach (var t in _gen) t?.Dispose();
        foreach (var t in _texSrv) t?.Dispose();
        foreach (var t in _tex) t?.Dispose();
        _overlaySrv?.Dispose();
        _overlay?.Dispose();
        IDisposable?[] all =
        [
            _instSrv, _instances, _lightSrv, _lights, _hdrRtv, _hdrSrv, _hdr, _depthDsv, _depth, _shadowDsv, _shadowSrv, _shadow,
            _aniso, _cmp, _linear, _depthOn, _depthOff, _raster, _rasterShadow, _frameCb, _drawCb, _layout,
            _vsMain, _vsShadow, _vsFull, _vsPost, _psMain, _psSky, _psPost, _backRtv, _swap, _ctx, _dev,
        ];
        foreach (var d in all) d?.Dispose();
    }
}
