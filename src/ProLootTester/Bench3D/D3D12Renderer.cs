using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace ProLootTester.Bench3D;

/// <summary>
/// Отрисовка через Direct3D 12 (собственная реализация, как в настоящих играх):
/// два кадра в полёте, корневые сигнатуры, загрузка ресурсов через промежуточные буферы.
/// Шейдеры — те же HLSL, что и у Direct3D 11.
/// </summary>
internal sealed unsafe class D3D12Renderer : IRenderer
{
    private const int FramesInFlight = 2;
    private const int BackBuffers = 3;
    private const int CbSlot = 512; // кратно 256 — требование D3D12 к константным буферам

    private ID3D12Device _dev = null!;
    private ID3D12CommandQueue _queue = null!;
    private IDXGISwapChain3 _swap = null!;
    private readonly ID3D12Resource[] _back = new ID3D12Resource[BackBuffers];
    private readonly ID3D12CommandAllocator[] _alloc = new ID3D12CommandAllocator[FramesInFlight];
    private readonly ulong[] _frameFence = new ulong[FramesInFlight];
    private ID3D12GraphicsCommandList _list = null!;
    private ID3D12Fence _fence = null!;
    private ulong _fenceValue;
    private readonly AutoResetEvent _fenceEvent = new(false);
    private int _frameIndex;
    private bool _tearing;
    private int _outW, _outH;
    private BenchPreset _preset = null!;

    private ID3D12DescriptorHeap _rtvHeap = null!, _dsvHeap = null!, _srvHeap = null!;
    private uint _rtvInc, _dsvInc, _srvInc;

    private ID3D12RootSignature _rootScene = null!, _rootPost = null!;
    private ID3D12PipelineState _psoShadow = null!, _psoSky = null!, _psoScene = null!, _psoPost = null!, _psoPostShot = null!;

    private ID3D12Resource _cb = null!;
    private byte* _cbPtr;
    private ID3D12Resource _hdr = null!, _depth = null!, _shadow = null!;

    private readonly List<(ID3D12Resource Vb, ID3D12Resource Ib, VertexBufferView Vbv, IndexBufferView Ibv, int IndexCount)> _meshes = [];
    private ID3D12Resource _instances = null!, _lights = null!;
    private readonly ID3D12Resource[] _tex = new ID3D12Resource[3];
    private DrawGroup[] _groups = [];
    private ID3D12Resource? _overlay;
    private readonly ID3D12Resource?[] _overlayUpload = new ID3D12Resource?[FramesInFlight];
    private PlacedSubresourceFootPrint _overlayLayout;
    private int _overlayW, _overlayH;
    private byte[]? _overlayPending;

    // Куча дескрипторов шейдеров: на каждый вариант материалов блок из 6 —
    // [экземпляры, источники света, цвет, нормали, ORM, тени]; затем HDR, панель и 3 исходные текстуры
    private int _chunks = 1;
    private int SrvHdr => 6 * _chunks;
    private int SrvOverlay => 6 * _chunks + 1;
    private int SrvSrc => 6 * _chunks + 2;
    private ID3D12Resource[] _gen = [];
    // Цели: 0–2 буферы окна, 3 HDR, 4 снимок; глубина: 0 сцена, 1 тени
    private const int RtvHdr = 3, RtvShot = 4;

    public string AdapterName { get; private set; } = "";
    public ulong VideoMemory { get; private set; }
    public bool OutputSrgb => false;

    public void Init(NativeWindow window, int outWidth, int outHeight, BenchPreset preset, bool allowSoftware)
    {
        _outW = outWidth;
        _outH = outHeight;
        _preset = preset;
        _chunks = Math.Max(1, preset.Chunks);

        using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
        IDXGIAdapter1? hw = null;
        try
        {
            hw = Services.GpuBenchmark.PickAdapter(out var info);
            AdapterName = info.Name;
            VideoMemory = info.DedicatedBytes;
        }
        catch when (allowSoftware) { hw = null; }

        if (hw != null && D3D12.D3D12CreateDevice(hw, Vortice.Direct3D.FeatureLevel.Level_11_0, out ID3D12Device? dev).Success && dev != null)
        {
            _dev = dev;
        }
        else
        {
            if (!allowSoftware) throw new InvalidOperationException("DirectX 12: видеокарта не поддерживает уровень 11_0");
            using var warp = factory.EnumWarpAdapter<IDXGIAdapter>();
            D3D12.D3D12CreateDevice(warp, Vortice.Direct3D.FeatureLevel.Level_11_0, out ID3D12Device? wdev).CheckError();
            _dev = wdev!;
            AdapterName = "Microsoft Basic Render Driver (WARP)";
        }
        hw?.Dispose();
        BenchHost.Trace("d3d12 device");

        _queue = _dev.CreateCommandQueue(new CommandQueueDescription(CommandListType.Direct));
        for (int i = 0; i < FramesInFlight; i++) _alloc[i] = _dev.CreateCommandAllocator(CommandListType.Direct);
        _list = _dev.CreateCommandList<ID3D12GraphicsCommandList>(0, CommandListType.Direct, _alloc[0], null);
        _list.Close();
        _fence = _dev.CreateFence(0);

        // Цепочка показа
        using (var f5 = factory.QueryInterfaceOrNull<IDXGIFactory5>())
            _tearing = f5 != null && f5.PresentAllowTearing;
        var sd = new SwapChainDescription1
        {
            Width = (uint)outWidth,
            Height = (uint)outHeight,
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = BackBuffers,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new SampleDescription(1, 0),
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Ignore,
            Flags = _tearing ? SwapChainFlags.AllowTearing : SwapChainFlags.None,
        };
        using (var sc1 = factory.CreateSwapChainForHwnd(_queue, window.Hwnd, sd))
            _swap = sc1.QueryInterface<IDXGISwapChain3>();
        factory.MakeWindowAssociation(window.Hwnd, WindowAssociationFlags.IgnoreAll);
        BenchHost.Trace("d3d12 swapchain");

        // Кучи дескрипторов
        _rtvHeap = _dev.CreateDescriptorHeap(new DescriptorHeapDescription(DescriptorHeapType.RenderTargetView, 5));
        _dsvHeap = _dev.CreateDescriptorHeap(new DescriptorHeapDescription(DescriptorHeapType.DepthStencilView, 2));
        _srvHeap = _dev.CreateDescriptorHeap(new DescriptorHeapDescription(DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, (uint)(6 * _chunks + 5), DescriptorHeapFlags.ShaderVisible));
        _rtvInc = _dev.GetDescriptorHandleIncrementSize(DescriptorHeapType.RenderTargetView);
        _dsvInc = _dev.GetDescriptorHandleIncrementSize(DescriptorHeapType.DepthStencilView);
        _srvInc = _dev.GetDescriptorHandleIncrementSize(DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);

        for (int i = 0; i < BackBuffers; i++)
        {
            _back[i] = _swap.GetBuffer<ID3D12Resource>((uint)i);
            _dev.CreateRenderTargetView(_back[i], null, Rtv(i));
        }

        CreateRootSignatures();
        CreatePipelines();
        BenchHost.Trace("d3d12 pipelines");

        // Константы кадра: по ячейке на кадр в полёте + ячейка для снимка
        _cb = _dev.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer((ulong)(CbSlot * (FramesInFlight + 1))), ResourceStates.GenericRead);
        _cbPtr = _cb.Map<byte>(0);

        // Цели отрисовки
        var hdrClear = new ClearValue(Format.R16G16B16A16_Float, new Color4(0, 0, 0, 1));
        _hdr = _dev.CreateCommittedResource(HeapType.Default,
            ResourceDescription.Texture2D(Format.R16G16B16A16_Float, (uint)preset.Width, (uint)preset.Height, 1, 1, flags: ResourceFlags.AllowRenderTarget),
            ResourceStates.RenderTarget, hdrClear);
        _dev.CreateRenderTargetView(_hdr, null, Rtv(RtvHdr));
        _dev.CreateShaderResourceView(_hdr, null, Srv(SrvHdr));

        _depth = _dev.CreateCommittedResource(HeapType.Default,
            ResourceDescription.Texture2D(Format.D32_Float, (uint)preset.Width, (uint)preset.Height, 1, 1, flags: ResourceFlags.AllowDepthStencil),
            ResourceStates.DepthWrite, new ClearValue(Format.D32_Float, 1.0f));
        _dev.CreateDepthStencilView(_depth, null, Dsv(0));

        _shadow = _dev.CreateCommittedResource(HeapType.Default,
            ResourceDescription.Texture2D(Format.R32_Typeless, (uint)preset.ShadowSize, (uint)preset.ShadowSize, 1, 1, flags: ResourceFlags.AllowDepthStencil),
            ResourceStates.DepthWrite, new ClearValue(Format.D32_Float, 1.0f));
        var dsvDesc = new DepthStencilViewDescription { Format = Format.D32_Float };
        SetEnum(ref dsvDesc.ViewDimension, 3); // TEXTURE2D
        _dev.CreateDepthStencilView(_shadow, dsvDesc, Dsv(1));
        var shadowSrv = new ShaderResourceViewDescription { Format = Format.R32_Float, Shader4ComponentMapping = 0x1688 };
        SetEnum(ref shadowSrv.ViewDimension, 4); // TEXTURE2D
        shadowSrv.Texture2D.MipLevels = 1;
        for (int c = 0; c < _chunks; c++) _dev.CreateShaderResourceView(_shadow, shadowSrv, Srv(6 * c + 5));
    }

    private static void SetEnum<T>(ref T field, int value) where T : unmanaged, Enum => Unsafe.As<T, int>(ref field) = value;

    private CpuDescriptorHandle Rtv(int i) => new(_rtvHeap.GetCPUDescriptorHandleForHeapStart(), i, _rtvInc);
    private CpuDescriptorHandle Dsv(int i) => new(_dsvHeap.GetCPUDescriptorHandleForHeapStart(), i, _dsvInc);
    private CpuDescriptorHandle Srv(int i) => new(_srvHeap.GetCPUDescriptorHandleForHeapStart(), i, _srvInc);
    private GpuDescriptorHandle SrvGpu(int i) => new(_srvHeap.GetGPUDescriptorHandleForHeapStart(), i, _srvInc);

    private void CreateRootSignatures()
    {
        var aniso = new StaticSamplerDescription(0, Filter.Anisotropic, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap,
            0, 8, ComparisonFunction.Never, StaticBorderColor.TransparentBlack, 0, float.MaxValue, ShaderVisibility.Pixel, 0);
        var cmp = new StaticSamplerDescription(1, Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
            0, 1, ComparisonFunction.LessEqual, StaticBorderColor.OpaqueWhite, 0, float.MaxValue, ShaderVisibility.Pixel, 0);
        var linear = new StaticSamplerDescription(0, Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
            0, 1, ComparisonFunction.Never, StaticBorderColor.TransparentBlack, 0, float.MaxValue, ShaderVisibility.Pixel, 0);

        var scene = new RootSignatureDescription1(RootSignatureFlags.AllowInputAssemblerInputLayout,
        [
            new RootParameter1(RootParameterType.ConstantBufferView, new RootDescriptor1(0, 0), ShaderVisibility.All),
            new RootParameter1(new RootConstants(1, 0, 4), ShaderVisibility.Vertex),
            new RootParameter1(new RootDescriptorTable1([new DescriptorRange1(DescriptorRangeType.ShaderResourceView, 6, 0, flags: DescriptorRangeFlags.DataVolatile)]), ShaderVisibility.All),
        ], [aniso, cmp]);
        var vs = new VersionedRootSignatureDescription(scene);
        _rootScene = _dev.CreateRootSignature(vs);

        var post = new RootSignatureDescription1(RootSignatureFlags.None,
        [
            new RootParameter1(RootParameterType.ConstantBufferView, new RootDescriptor1(0, 0), ShaderVisibility.All),
            new RootParameter1(new RootDescriptorTable1([new DescriptorRange1(DescriptorRangeType.ShaderResourceView, 2, 0, flags: DescriptorRangeFlags.DataVolatile)]), ShaderVisibility.Pixel),
        ], [linear]);
        var vp = new VersionedRootSignatureDescription(post);
        _rootPost = _dev.CreateRootSignature(vp);
    }

    private static ReadOnlyMemory<byte> Compile(string src, string entry, string profile) =>
        Compiler.Compile(src, entry, "bench3d.hlsl", profile, ShaderFlags.OptimizationLevel3);

    private void CreatePipelines()
    {
        var layout = new InputLayoutDescription(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0),
        ]);
        var noDepth = new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always);
        var depthOn = new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.Less);
        var raster = new RasterizerDescription(CullMode.None, FillMode.Solid);
        var rasterShadow = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 800, 0.01f, 2.0f);

        GraphicsPipelineStateDescription Desc(ID3D12RootSignature root, ReadOnlyMemory<byte> vsCode, ReadOnlyMemory<byte> psCode, InputLayoutDescription il,
            RasterizerDescription rs, DepthStencilDescription ds, Format[] rtv, Format dsv) => new()
        {
            RootSignature = root,
            VertexShader = vsCode,
            PixelShader = psCode,
            InputLayout = il,
            RasterizerState = rs,
            DepthStencilState = ds,
            BlendState = BlendDescription.Opaque,
            SampleMask = uint.MaxValue,
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            RenderTargetFormats = rtv,
            DepthStencilFormat = dsv,
            SampleDescription = new SampleDescription(1, 0),
        };

        var empty = new InputLayoutDescription();
        var vsFull = Compile(ShadersHlsl.Sky, "VSFull", "vs_5_0");
        var vsPost = Compile(ShadersHlsl.Post, "VSFull", "vs_5_0");
        var psPost = Compile(ShadersHlsl.Post, "PSPost", "ps_5_0");

        _psoShadow = _dev.CreateGraphicsPipelineState(Desc(_rootScene, Compile(ShadersHlsl.Scene, "VSShadow", "vs_5_0"), ReadOnlyMemory<byte>.Empty, layout,
            rasterShadow, depthOn, [], Format.D32_Float));
        _psoSky = _dev.CreateGraphicsPipelineState(Desc(_rootScene, vsFull, Compile(ShadersHlsl.Sky, "PSSky", "ps_5_0"), empty,
            raster, noDepth, [Format.R16G16B16A16_Float], Format.D32_Float));
        _psoScene = _dev.CreateGraphicsPipelineState(Desc(_rootScene, Compile(ShadersHlsl.Scene, "VSMain", "vs_5_0"), Compile(ShadersHlsl.Scene, "PSMain", "ps_5_0"), layout,
            raster, depthOn, [Format.R16G16B16A16_Float], Format.D32_Float));
        _psoPost = _dev.CreateGraphicsPipelineState(Desc(_rootPost, vsPost, psPost, empty, raster, noDepth, [Format.B8G8R8A8_UNorm], Format.Unknown));
        _psoPostShot = _dev.CreateGraphicsPipelineState(Desc(_rootPost, vsPost, psPost, empty, raster, noDepth, [Format.R8G8B8A8_UNorm], Format.Unknown));
    }

    // ------------------------------------------------------------------ панель показателей

    public void ConfigureOverlay(int width, int height)
    {
        _overlayW = width;
        _overlayH = height;
        var desc = ResourceDescription.Texture2D(Format.R8G8B8A8_UNorm, (uint)width, (uint)height, 1, 1);
        _overlay = _dev.CreateCommittedResource(HeapType.Default, desc, ResourceStates.PixelShaderResource);
        var layouts = new PlacedSubresourceFootPrint[1];
        _dev.GetCopyableFootprints(desc, 0, 1, 0, layouts, new uint[1], new ulong[1], out ulong total);
        _overlayLayout = layouts[0];
        for (int i = 0; i < FramesInFlight; i++)
            _overlayUpload[i] = _dev.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer(total), ResourceStates.GenericRead);
        _dev.CreateShaderResourceView(_overlay, null, Srv(SrvOverlay));
        // Сразу прозрачная
        _overlayPending = new byte[width * height * 4];
    }

    public void UpdateOverlay(byte[] rgba)
    {
        if (_overlay != null && rgba.Length >= _overlayW * _overlayH * 4) _overlayPending = rgba;
    }

    private void CopyOverlay(int frame)
    {
        if (_overlayPending is not { } data || _overlay == null) return;
        _overlayPending = null;
        var up = _overlayUpload[frame]!;
        var dst = up.Map<byte>(0);
        long pitch = (long)_overlayLayout.Footprint.RowPitch;
        int row = _overlayW * 4;
        fixed (byte* src = data)
            for (int y = 0; y < _overlayH; y++)
                System.Buffer.MemoryCopy(src + y * row, dst + (long)_overlayLayout.Offset + y * pitch, row, row);
        up.Unmap(0);
        _list.ResourceBarrierTransition(_overlay, ResourceStates.PixelShaderResource, ResourceStates.CopyDest);
        _list.CopyTextureRegion(new TextureCopyLocation(_overlay, 0), 0, 0, 0, new TextureCopyLocation(up, _overlayLayout), null);
        _list.ResourceBarrierTransition(_overlay, ResourceStates.CopyDest, ResourceStates.PixelShaderResource);
    }

    // ------------------------------------------------------------------ загрузка

    private void WaitIdle()
    {
        _queue.Signal(_fence, ++_fenceValue).CheckError();
        Wait(_fenceValue);
    }

    private void Wait(ulong value)
    {
        if (_fence.CompletedValue >= value) return;
        _fence.SetEventOnCompletion(value, _fenceEvent).CheckError();
        _fenceEvent.WaitOne();
    }

    private ID3D12Resource UploadBuffer<T>(T[] data, List<ID3D12Resource> staging) where T : unmanaged
    {
        ulong size = (ulong)(data.Length * sizeof(T));
        var up = _dev.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer(size), ResourceStates.GenericRead);
        staging.Add(up);
        var p = up.Map<byte>(0);
        fixed (T* src = data) System.Buffer.MemoryCopy(src, p, (long)size, (long)size);
        up.Unmap(0);
        // Буферы создаются в общем состоянии и сами переходят в нужное (копирование, чтение шейдером)
        var gpu = _dev.CreateCommittedResource(HeapType.Default, ResourceDescription.Buffer(size), ResourceStates.Common);
        _list.CopyBufferRegion(gpu, 0, up, 0, size);
        return gpu;
    }

    public void Upload(Scene scene)
    {
        if (_overlay == null) ConfigureOverlay(1, 1);
        var staging = new List<ID3D12Resource>();
        _alloc[0].Reset();
        _list.Reset(_alloc[0], null);

        foreach (var m in scene.Meshes)
        {
            var vb = UploadBuffer(m.Vertices, staging);
            var ib = UploadBuffer(m.Indices, staging);
            _meshes.Add((vb, ib,
                new VertexBufferView(vb.GPUVirtualAddress, (uint)(m.Vertices.Length * sizeof(Vertex)), (uint)sizeof(Vertex)),
                new IndexBufferView(ib.GPUVirtualAddress, (uint)(m.Indices.Length * 4), Format.R32_UInt),
                m.Indices.Length));
        }
        _instances = UploadBuffer(scene.Instances, staging);
        var lights = scene.Lights.Length > 0 ? scene.Lights : [new LightData()];
        _lights = UploadBuffer(lights, staging);
        _groups = scene.Groups;

        for (int c = 0; c < _chunks; c++)
        {
            StructuredSrv(_instances, scene.Instances.Length, sizeof(InstanceData), 6 * c);
            StructuredSrv(_lights, lights.Length, sizeof(LightData), 6 * c + 1);
        }

        var t = scene.Textures;
        var sets = new[] { t.Albedo, t.Normal, t.Orm };
        for (int s = 0; s < 3; s++)
        {
            var desc = ResourceDescription.Texture2D(Format.R8G8B8A8_UNorm, (uint)t.Size, (uint)t.Size, (ushort)t.Layers, (ushort)t.Mips);
            _tex[s] = _dev.CreateCommittedResource(HeapType.Default, desc, ResourceStates.CopyDest);
            int count = t.Layers * t.Mips;
            var layouts = new PlacedSubresourceFootPrint[count];
            var rows = new uint[count];
            var rowSizes = new ulong[count];
            _dev.GetCopyableFootprints(desc, 0, (uint)count, 0, layouts, rows, rowSizes, out ulong total);
            var up = _dev.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer(total), ResourceStates.GenericRead);
            staging.Add(up);
            var dst = up.Map<byte>(0);
            for (int layer = 0; layer < t.Layers; layer++)
                for (int mip = 0; mip < t.Mips; mip++)
                {
                    int sub = layer * t.Mips + mip; // в D3D12 подресурс = mip + layer × mips
                    var data = sets[s][layer][mip];
                    int rowBytes = Math.Max(1, t.Size >> mip) * 4;
                    fixed (byte* src = data)
                        for (int r = 0; r < rows[sub]; r++)
                            System.Buffer.MemoryCopy(src + r * rowBytes, dst + (long)layouts[sub].Offset + r * (long)layouts[sub].Footprint.RowPitch, rowBytes, rowBytes);
                }
            up.Unmap(0);
            for (int sub = 0; sub < count; sub++)
                _list.CopyTextureRegion(new TextureCopyLocation(_tex[s], (uint)sub), 0, 0, 0, new TextureCopyLocation(up, layouts[sub]), null);
            _list.ResourceBarrierTransition(_tex[s], ResourceStates.CopyDest, ResourceStates.PixelShaderResource);

            var srv = new ShaderResourceViewDescription { Format = Format.R8G8B8A8_UNorm, Shader4ComponentMapping = 0x1688 };
            SetEnum(ref srv.ViewDimension, 5); // TEXTURE2DARRAY
            srv.Texture2DArray.MipLevels = (uint)t.Mips;
            srv.Texture2DArray.ArraySize = (uint)t.Layers;
            _dev.CreateShaderResourceView(_tex[s], srv, Srv(SrvSrc + s));
        }

        _list.Close();
        _queue.ExecuteCommandList(_list);
        WaitIdle();
        foreach (var r in staging) r.Dispose();
        GenerateVariants(t);
    }

    /// <summary>Варианты материалов рисует видеокарта (см. ShadersHlsl.Gen).</summary>
    private void GenerateVariants(TextureSet src)
    {
        int size = _preset.TextureSize, mips = MaterialVariants.Mips(size);
        var linearWrap = new StaticSamplerDescription(0, Filter.MinMagMipLinear, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap,
            0, 1, ComparisonFunction.Never, StaticBorderColor.TransparentBlack, 0, float.MaxValue, ShaderVisibility.Pixel, 0);
        var rsDesc = new VersionedRootSignatureDescription(new RootSignatureDescription1(RootSignatureFlags.None,
        [
            new RootParameter1(new RootConstants(0, 0, 8), ShaderVisibility.Pixel),
            new RootParameter1(new RootDescriptorTable1([new DescriptorRange1(DescriptorRangeType.ShaderResourceView, 1, 0, flags: DescriptorRangeFlags.DataVolatile)]), ShaderVisibility.Pixel),
        ], [linearWrap]));
        using var root = _dev.CreateRootSignature(rsDesc);
        using var pso = _dev.CreateGraphicsPipelineState(new GraphicsPipelineStateDescription
        {
            RootSignature = root,
            VertexShader = Compile(ShadersHlsl.Gen, "VSGen", "vs_5_0"),
            PixelShader = Compile(ShadersHlsl.Gen, "PSGen", "ps_5_0"),
            InputLayout = new InputLayoutDescription(),
            RasterizerState = new RasterizerDescription(CullMode.None, FillMode.Solid),
            DepthStencilState = new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always),
            BlendState = BlendDescription.Opaque,
            SampleMask = uint.MaxValue,
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            RenderTargetFormats = [Format.R8G8B8A8_UNorm],
            DepthStencilFormat = Format.Unknown,
            SampleDescription = new SampleDescription(1, 0),
        });

        _gen = new ID3D12Resource[_chunks * 3];
        for (int i = 0; i < _gen.Length; i++)
        {
            _gen[i] = _dev.CreateCommittedResource(HeapType.Default,
                ResourceDescription.Texture2D(Format.R8G8B8A8_UNorm, (uint)size, (uint)size, (ushort)src.Layers, (ushort)mips, flags: ResourceFlags.AllowRenderTarget),
                ResourceStates.RenderTarget);
            var srv = new ShaderResourceViewDescription { Format = Format.R8G8B8A8_UNorm, Shader4ComponentMapping = 0x1688 };
            SetEnum(ref srv.ViewDimension, 5); // TEXTURE2DARRAY
            srv.Texture2DArray.MipLevels = (uint)mips;
            srv.Texture2DArray.ArraySize = (uint)src.Layers;
            _dev.CreateShaderResourceView(_gen[i], srv, Srv(6 * (i / 3) + 2 + i % 3));
        }

        _alloc[0].Reset();
        _list.Reset(_alloc[0], pso);
        _list.SetDescriptorHeaps(_srvHeap);
        _list.SetGraphicsRootSignature(root);
        _list.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
        int n = 0;
        var rtv = Rtv(RtvShot); // дескриптор цели читается при записи команды, его можно переписывать
        foreach (var job in MaterialVariants.Jobs(_chunks, size, src.Layers, src.Size))
        {
            var rd = new RenderTargetViewDescription { Format = Format.R8G8B8A8_UNorm };
            SetEnum(ref rd.ViewDimension, 5); // TEXTURE2DARRAY
            rd.Texture2DArray.MipSlice = (uint)job.Mip;
            rd.Texture2DArray.FirstArraySlice = (uint)job.Layer;
            rd.Texture2DArray.ArraySize = 1;
            _dev.CreateRenderTargetView(_gen[job.Chunk * 3 + job.Set], rd, rtv);
            var gc = new GenConstants { G0 = job.G0, G1 = job.G1 };
            _list.SetGraphicsRoot32BitConstants(0, 8, &gc, 0);
            _list.SetGraphicsRootDescriptorTable(1, SrvGpu(SrvSrc + job.Set));
            _list.OMSetRenderTargets(rtv, null);
            _list.RSSetViewport(0, 0, job.Size, job.Size);
            _list.RSSetScissorRect(job.Size, job.Size);
            _list.DrawInstanced(3, 1, 0, 0);
            n++;
        }
        foreach (var g in _gen) _list.ResourceBarrierTransition(g, ResourceStates.RenderTarget, ResourceStates.PixelShaderResource);
        _list.Close();
        _queue.ExecuteCommandList(_list);
        WaitIdle();
        BenchHost.Trace($"variants: {_chunks} × 3 × {src.Layers} @ {size}, {n} draws");
    }

    private void StructuredSrv(ID3D12Resource buffer, int count, int stride, int slot)
    {
        var d = new ShaderResourceViewDescription { Format = Format.Unknown, Shader4ComponentMapping = 0x1688 };
        SetEnum(ref d.ViewDimension, 1); // BUFFER
        d.Buffer.FirstElement = 0;
        d.Buffer.NumElements = (uint)count;
        d.Buffer.StructureByteStride = (uint)stride;
        _dev.CreateShaderResourceView(buffer, d, Srv(slot));
    }

    // ------------------------------------------------------------------ кадр

    private void DrawScene(bool shadow)
    {
        _list.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
        int chunk = 0;
        _list.SetGraphicsRootDescriptorTable(2, SrvGpu(0));
        foreach (var g in _groups)
        {
            if (g.Count == 0) continue;
            if (!shadow && g.Chunk != chunk) _list.SetGraphicsRootDescriptorTable(2, SrvGpu(6 * (chunk = g.Chunk)));
            var m = _meshes[g.Mesh];
            _list.SetGraphicsRoot32BitConstant(1, (uint)g.FirstInstance, 0);
            _list.IASetVertexBuffers(0, m.Vbv);
            _list.IASetIndexBuffer(m.Ibv);
            _list.DrawIndexedInstanced((uint)m.IndexCount, (uint)g.Count, 0, 0, 0);
        }
    }

    private void Record(int cbSlot, CpuDescriptorHandle output, int outW, int outH, ID3D12PipelineState postPso)
    {
        ulong cb = _cb.GPUVirtualAddress + (ulong)(cbSlot * CbSlot);
        _list.SetDescriptorHeaps(_srvHeap);

        // 1. Тени
        _list.SetGraphicsRootSignature(_rootScene);
        _list.SetGraphicsRootConstantBufferView(0, cb);
        _list.SetGraphicsRootDescriptorTable(2, SrvGpu(0));
        var shadowDsv = Dsv(1);
        _list.OMSetRenderTargets(0, ReadOnlySpan<CpuDescriptorHandle>.Empty, false, shadowDsv);
        _list.ClearDepthStencilView(shadowDsv, ClearFlags.Depth, 1, 0);
        _list.RSSetViewport(0, 0, _preset.ShadowSize, _preset.ShadowSize);
        _list.RSSetScissorRect(_preset.ShadowSize, _preset.ShadowSize);
        _list.SetPipelineState(_psoShadow);
        DrawScene(shadow: true);
        _list.ResourceBarrierTransition(_shadow, ResourceStates.DepthWrite, ResourceStates.PixelShaderResource);

        // 2. Небо и сцена в HDR
        var hdrRtv = Rtv(RtvHdr);
        var depthDsv = Dsv(0);
        _list.OMSetRenderTargets(hdrRtv, depthDsv);
        _list.ClearDepthStencilView(depthDsv, ClearFlags.Depth, 1, 0);
        _list.RSSetViewport(0, 0, _preset.Width, _preset.Height);
        _list.RSSetScissorRect(_preset.Width, _preset.Height);
        _list.SetPipelineState(_psoSky);
        _list.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
        _list.DrawInstanced(3, 1, 0, 0);
        _list.SetPipelineState(_psoScene);
        DrawScene(shadow: false);
        _list.ResourceBarrier(new[]
        {
            ResourceBarrier.BarrierTransition(_hdr, ResourceStates.RenderTarget, ResourceStates.PixelShaderResource),
            ResourceBarrier.BarrierTransition(_shadow, ResourceStates.PixelShaderResource, ResourceStates.DepthWrite),
        });

        // 3. Пост-обработка
        _list.SetGraphicsRootSignature(_rootPost);
        _list.SetGraphicsRootConstantBufferView(0, cb);
        _list.SetGraphicsRootDescriptorTable(1, SrvGpu(SrvHdr));
        _list.OMSetRenderTargets(output, null);
        _list.RSSetViewport(0, 0, outW, outH);
        _list.RSSetScissorRect(outW, outH);
        _list.SetPipelineState(postPso);
        _list.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
        _list.DrawInstanced(3, 1, 0, 0);
        _list.ResourceBarrierTransition(_hdr, ResourceStates.PixelShaderResource, ResourceStates.RenderTarget);
    }

    private void WriteConstants(int slot, in FrameConstants frame) => *(FrameConstants*)(_cbPtr + slot * CbSlot) = frame;

    public void Render(in FrameConstants frame)
    {
        int f = _frameIndex;
        Wait(_frameFence[f]); // кадр двухкадровой давности должен быть готов
        _alloc[f].Reset();
        _list.Reset(_alloc[f], null);
        WriteConstants(f, frame);
        CopyOverlay(f);

        int bb = (int)_swap.CurrentBackBufferIndex;
        _list.ResourceBarrierTransition(_back[bb], ResourceStates.Present, ResourceStates.RenderTarget);
        Record(f, Rtv(bb), _outW, _outH, _psoPost);
        _list.ResourceBarrierTransition(_back[bb], ResourceStates.RenderTarget, ResourceStates.Present);
        _list.Close();
        _queue.ExecuteCommandList(_list);
        _swap.Present(0, _tearing ? PresentFlags.AllowTearing : PresentFlags.None).CheckError();
        _queue.Signal(_fence, ++_fenceValue).CheckError();
        _frameFence[f] = _fenceValue;
        _frameIndex = (f + 1) % FramesInFlight;
    }

    public byte[] Screenshot(in FrameConstants frame, out int width, out int height)
    {
        width = _preset.Width;
        height = _preset.Height;
        WaitIdle();
        var desc = ResourceDescription.Texture2D(Format.R8G8B8A8_UNorm, (uint)width, (uint)height, 1, 1, flags: ResourceFlags.AllowRenderTarget);
        using var tex = _dev.CreateCommittedResource(HeapType.Default, desc, ResourceStates.RenderTarget, new ClearValue(Format.R8G8B8A8_UNorm, new Color4(0, 0, 0, 1)));
        _dev.CreateRenderTargetView(tex, null, Rtv(RtvShot));
        var layouts = new PlacedSubresourceFootPrint[1];
        var rows = new uint[1];
        var rowSizes = new ulong[1];
        _dev.GetCopyableFootprints(desc, 0, 1, 0, layouts, rows, rowSizes, out ulong total);
        using var readback = _dev.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(total), ResourceStates.CopyDest);

        var f = frame;
        f.Output = new System.Numerics.Vector4(width, height, 0, frame.Output.W);
        WriteConstants(FramesInFlight, f);
        _alloc[0].Reset();
        _list.Reset(_alloc[0], null);
        CopyOverlay(0);
        Record(FramesInFlight, Rtv(RtvShot), width, height, _psoPostShot);
        _list.ResourceBarrierTransition(tex, ResourceStates.RenderTarget, ResourceStates.CopySource);
        _list.CopyTextureRegion(new TextureCopyLocation(readback, layouts[0]), 0, 0, 0, new TextureCopyLocation(tex, 0), null);
        _list.Close();
        _queue.ExecuteCommandList(_list);
        WaitIdle();

        var pixels = new byte[width * height * 4];
        var src = readback.Map<byte>(0);
        long pitch = (long)layouts[0].Footprint.RowPitch;
        for (int y = 0; y < height; y++)
            Marshal.Copy((nint)(src + y * pitch), pixels, y * width * 4, width * 4);
        readback.Unmap(0);
        return pixels;
    }

    public void Dispose()
    {
        try { if (_queue != null && _fence != null) WaitIdle(); } catch { /* устройство могло быть потеряно */ }
        foreach (var m in _meshes) { m.Vb.Dispose(); m.Ib.Dispose(); }
        foreach (var t in _tex) t?.Dispose();
        foreach (var g in _gen) g?.Dispose();
        foreach (var u in _overlayUpload) u?.Dispose();
        _overlay?.Dispose();
        foreach (var b in _back) b?.Dispose();
        foreach (var a in _alloc) a?.Dispose();
        IDisposable?[] all =
        [
            _instances, _lights, _hdr, _depth, _shadow, _cb, _psoShadow, _psoSky, _psoScene, _psoPost, _psoPostShot,
            _rootScene, _rootPost, _rtvHeap, _dsvHeap, _srvHeap, _list, _fence, _swap, _queue, _dev,
        ];
        foreach (var d in all) d?.Dispose();
        _fenceEvent.Dispose();
    }
}
