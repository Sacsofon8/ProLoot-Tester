using System.Reflection;

// Печатает API Vortice.Direct3D12: конструкторы, методы, поля и свойства выбранных типов.
var dir = AppContext.BaseDirectory;
var paths = Directory.GetFiles(dir, "*.dll").Concat(Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"));
var mlc = new MetadataLoadContext(new PathAssemblyResolver(paths));
var asm = mlc.LoadFromAssemblyPath(Path.Combine(dir, "Vortice.Direct3D12.dll"));
var dxgi = mlc.LoadFromAssemblyPath(Path.Combine(dir, "Vortice.DXGI.dll"));
var math = mlc.LoadFromAssemblyPath(Path.Combine(dir, "Vortice.Mathematics.dll"));
string[] names =
[
    "D3D12", "ID3D12Device", "ID3D12GraphicsCommandList", "ID3D12CommandQueue", "ID3D12Resource", "ID3D12Fence",
    "ID3D12DescriptorHeap", "ID3D12CommandAllocator", "ID3D12Object", "ID3D12CommandList",
    "RootSignatureDescription", "RootSignatureDescription1", "VersionedRootSignatureDescription", "RootParameter", "RootParameter1",
    "RootDescriptorTable", "RootDescriptorTable1", "DescriptorRange", "DescriptorRange1", "RootConstants", "RootDescriptor", "RootDescriptor1",
    "StaticSamplerDescription", "GraphicsPipelineStateDescription", "ShaderBytecode", "InputLayoutDescription", "InputElementDescription",
    "ResourceDescription", "HeapProperties", "CpuDescriptorHandle", "GpuDescriptorHandle", "ResourceBarrier", "ResourceTransitionBarrier",
    "TextureCopyLocation", "PlacedSubresourceFootprint", "SubresourceFootprint", "VertexBufferView", "IndexBufferView", "ClearValue",
    "DepthStencilValue", "ShaderResourceViewDescription", "RenderTargetViewDescription", "DepthStencilViewDescription", "BlendDescription",
    "RasterizerDescription", "DepthStencilDescription", "DescriptorHeapDescription", "CommandQueueDescription", "SubresourceData",
    "Range", "Viewport", "RectI", "BufferShaderResourceView", "Texture2DShaderResourceView", "Texture2DArrayShaderResourceView",
    "DepthStencilViewDescription", "Tex2DDepthStencilView", "Texture2DDepthStencilView", "RootSignatureFlags", "DescriptorRangeType",
    "RootParameterType", "ShaderVisibility", "ResourceStates", "HeapType", "ResourceFlags", "TextureLayout", "DescriptorHeapType",
    "IDXGIFactory4", "IDXGIFactory2", "IDXGISwapChain3", "IDXGISwapChain1", "IDXGIAdapter1", "IDXGIFactory1",
];
var all = asm.GetExportedTypes().Concat(dxgi.GetExportedTypes())
    .Concat(math.GetExportedTypes()).ToList();
string P(ParameterInfo p) => $"{(p.IsOut ? "out " : p.ParameterType.IsByRef ? "ref/in " : "")}{p.ParameterType.Name.TrimEnd('&')} {p.Name}{(p.HasDefaultValue ? "=" + (p.RawDefaultValue ?? "null") : "")}";
string G(MethodInfo m) => m.IsGenericMethod ? "<" + string.Join(",", m.GetGenericArguments().Select(a => a.Name)) + ">" : "";
foreach (var n in names.Distinct())
{
    foreach (var t in all.Where(t => t.Name == n))
    {
        Console.WriteLine($"== {t.FullName} : {t.BaseType?.Name}");
        if (t.IsEnum) { Console.WriteLine("  " + string.Join(", ", t.GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.Name))); continue; }
        foreach (var c in t.GetConstructors()) Console.WriteLine("  ctor(" + string.Join(", ", c.GetParameters().Select(P)) + ")");
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) Console.WriteLine($"  field {f.FieldType.Name} {f.Name}");
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)) Console.WriteLine($"  prop {p.PropertyType.Name} {p.Name}");
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName))
            Console.WriteLine($"  {(m.IsStatic ? "static " : "")}{m.ReturnType.Name} {m.Name}{G(m)}(" + string.Join(", ", m.GetParameters().Select(P)) + ")");
    }
}
