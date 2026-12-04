using System.Runtime.InteropServices;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>
/// Минимальный мост к Objective-C (Metal, AVFoundation): objc_msgSend с нужными сигнатурами.
/// Каждая перегрузка — отдельный прототип; так P/Invoke передаёт аргументы по правилам ABI
/// (в том числе структуры MTLSize по значению на arm64 и x64).
/// </summary>
internal static class ObjC
{
    private const string Lib = "/usr/lib/libobjc.A.dylib";

    [DllImport(Lib)] public static extern IntPtr objc_getClass(string name);
    [DllImport(Lib)] private static extern IntPtr sel_registerName(string name);
    [DllImport(Lib)] public static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(Lib)] public static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(Lib)] public static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nint extraBytes);
    [DllImport(Lib)] public static extern void objc_registerClassPair(IntPtr cls);
    [DllImport(Lib)] public static extern byte class_addMethod(IntPtr cls, IntPtr sel, IntPtr imp, string types);
    [DllImport(Lib)] public static extern byte class_addProtocol(IntPtr cls, IntPtr protocol);
    [DllImport(Lib)] public static extern IntPtr objc_getProtocol(string name);

    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, IntPtr a, IntPtr b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, nuint a, nuint b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, nuint a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern nint MsgI(IntPtr r, IntPtr s, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, IntPtr a, nuint b, nuint c);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, MtlSize a, MtlSize b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr MsgBool(IntPtr r, IntPtr s, byte a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr r, IntPtr s, [MarshalAs(UnmanagedType.LPUTF8Str)] string a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern nuint MsgU(IntPtr r, IntPtr s);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern nint MsgI(IntPtr r, IntPtr s);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern byte MsgB(IntPtr r, IntPtr s);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern byte MsgB(IntPtr r, IntPtr s, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern double MsgD(IntPtr r, IntPtr s);

    private static readonly Dictionary<string, IntPtr> Selectors = new();

    public static IntPtr Sel(string name)
    {
        lock (Selectors)
        {
            if (!Selectors.TryGetValue(name, out var s)) Selectors[name] = s = sel_registerName(name);
            return s;
        }
    }

    public static IntPtr Class(string name) => objc_getClass(name);

    /// <summary>NSString (autorelease) из строки .NET.</summary>
    public static IntPtr Str(string s) => Msg(Class("NSString"), Sel("stringWithUTF8String:"), s);

    public static string? ToStr(IntPtr nsString) =>
        nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Msg(nsString, Sel("UTF8String")));

    public static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero) Msg(obj, Sel("release"));
    }

    public static IntPtr Retain(IntPtr obj) => obj == IntPtr.Zero ? obj : Msg(obj, Sel("retain"));

    /// <summary>Текст NSError.</summary>
    public static string ErrorText(IntPtr error) =>
        error == IntPtr.Zero ? "unknown error" : ToStr(Msg(error, Sel("localizedDescription"))) ?? "unknown error";

    /// <summary>Элементы NSArray.</summary>
    public static IEnumerable<IntPtr> Items(IntPtr array)
    {
        if (array == IntPtr.Zero) yield break;
        var n = MsgU(array, Sel("count"));
        for (nuint i = 0; i < n; i++) yield return Msg(array, Sel("objectAtIndex:"), i);
    }

    /// <summary>[[cls alloc] init]</summary>
    public static IntPtr New(string cls) => Msg(Msg(Class(cls), Sel("alloc")), Sel("init"));
}

[StructLayout(LayoutKind.Sequential)]
internal struct MtlSize(nuint w, nuint h, nuint d)
{
    public nuint Width = w, Height = h, Depth = d;
}
