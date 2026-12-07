using System.Reflection;

// Печатает API привязок WebGPU (имена типов, полей, методов), чтобы писать код без догадок.
var asms = new[] { "Silk.NET.WebGPU", "Silk.NET.WebGPU.Extensions.WGPU" }
    .Select(n => { try { return Assembly.Load(n); } catch { return null; } }).Where(a => a != null).ToList();
var filter = args.Length > 0 ? args : new[] { "" };
foreach (var asm in asms)
{
    foreach (var t in asm!.GetExportedTypes().OrderBy(t => t.FullName))
    {
        if (t.IsEnum)
        {
            Console.WriteLine($"enum {t.FullName}: " + string.Join(", ", Enum.GetNames(t).Zip(Enum.GetValues(t).Cast<object>().Select(v => Convert.ToInt64(v)), (n, v) => $"{n}={v}")));
            continue;
        }
        if (t.IsValueType)
        {
            Console.WriteLine($"struct {t.FullName} {{ " + string.Join("; ", t.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => $"{f.FieldType.Name} {f.Name}")) + " }");
            continue;
        }
        if (t.Name is "WebGPU" or "Wgpu")
        {
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .GroupBy(m => m.Name).Select(g => g.OrderBy(m => m.GetParameters().Count(p => p.ParameterType.IsPointer) * -1).First()))
                Console.WriteLine($"method {t.Name}.{m.Name}(" + string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}")) + $") -> {m.ReturnType.Name}");
            continue;
        }
        if (t.IsSubclassOf(typeof(MulticastDelegate)))
        {
            var inv = t.GetMethod("Invoke")!;
            Console.WriteLine($"delegate {t.FullName}(" + string.Join(", ", inv.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}")) + ")");
        }
    }
}
// Нативные файлы
foreach (var f in Directory.GetFiles(AppContext.BaseDirectory, "*wgpu*", SearchOption.AllDirectories)) Console.WriteLine("native " + Path.GetRelativePath(AppContext.BaseDirectory, f));
