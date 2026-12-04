using System.Runtime.InteropServices;

namespace ProLootTester.Services.Platform.Mac;

/// <summary>CoreFoundation и IOKit: то, что нужно для датчиков, SMART и звука.</summary>
internal static unsafe class CF
{
    private const string Lib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(Lib)] public static extern void CFRelease(IntPtr obj);
    [DllImport(Lib)] public static extern IntPtr CFRetain(IntPtr obj);
    [DllImport(Lib)] public static extern nint CFGetTypeID(IntPtr obj);
    [DllImport(Lib)] public static extern nint CFStringGetTypeID();
    [DllImport(Lib)] public static extern nint CFNumberGetTypeID();
    [DllImport(Lib)] public static extern nint CFDataGetTypeID();
    [DllImport(Lib)] public static extern nint CFDictionaryGetTypeID();
    [DllImport(Lib)] public static extern nint CFArrayGetTypeID();
    [DllImport(Lib)] public static extern nint CFBooleanGetTypeID();

    [DllImport(Lib)] private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, [MarshalAs(UnmanagedType.LPUTF8Str)] string s, uint encoding);
    [DllImport(Lib)] private static extern byte CFStringGetCString(IntPtr s, byte* buffer, nint size, uint encoding);
    [DllImport(Lib)] public static extern nint CFArrayGetCount(IntPtr array);
    [DllImport(Lib)] public static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);
    [DllImport(Lib)] public static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(Lib)] public static extern IntPtr CFDictionaryCreateMutable(IntPtr alloc, nint capacity, IntPtr keyCallbacks, IntPtr valueCallbacks);
    [DllImport(Lib)] public static extern IntPtr CFDictionaryCreateMutableCopy(IntPtr alloc, nint capacity, IntPtr dict);
    [DllImport(Lib)] public static extern void CFDictionarySetValue(IntPtr dict, IntPtr key, IntPtr value);
    [DllImport(Lib)] public static extern nint CFDictionaryGetCount(IntPtr dict);
    [DllImport(Lib)] private static extern IntPtr CFNumberCreate(IntPtr alloc, nint type, void* value);
    [DllImport(Lib)] private static extern byte CFNumberGetValue(IntPtr number, nint type, void* value);
    [DllImport(Lib)] public static extern nint CFDataGetLength(IntPtr data);
    [DllImport(Lib)] public static extern byte* CFDataGetBytePtr(IntPtr data);
    [DllImport(Lib)] public static extern byte CFBooleanGetValue(IntPtr b);
    [DllImport(Lib)] public static extern IntPtr CFUUIDGetConstantUUIDWithBytes(IntPtr alloc,
        byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7,
        byte b8, byte b9, byte b10, byte b11, byte b12, byte b13, byte b14, byte b15);

    private static readonly IntPtr Handle = NativeLibrary.Load(Lib);
    public static readonly IntPtr DictKeyCallbacks = NativeLibrary.GetExport(Handle, "kCFTypeDictionaryKeyCallBacks");
    public static readonly IntPtr DictValueCallbacks = NativeLibrary.GetExport(Handle, "kCFTypeDictionaryValueCallBacks");

    private const uint Utf8 = 0x08000100;

    /// <summary>CFString (+1, освободить через CFRelease).</summary>
    public static IntPtr Str(string s) => CFStringCreateWithCString(IntPtr.Zero, s, Utf8);

    public static string? ToStr(IntPtr s)
    {
        if (s == IntPtr.Zero || CFGetTypeID(s) != CFStringGetTypeID()) return null;
        var buf = stackalloc byte[512];
        return CFStringGetCString(s, buf, 512, Utf8) != 0 ? Marshal.PtrToStringUTF8((IntPtr)buf) : null;
    }

    public static IntPtr Int(int v) => CFNumberCreate(IntPtr.Zero, 9 /* kCFNumberIntType */, &v);

    public static double? Num(IntPtr n)
    {
        if (n == IntPtr.Zero || CFGetTypeID(n) != CFNumberGetTypeID()) return null;
        double d;
        return CFNumberGetValue(n, 13 /* kCFNumberDoubleType */, &d) != 0 ? d : null;
    }

    public static long? Long(IntPtr n)
    {
        if (n == IntPtr.Zero || CFGetTypeID(n) != CFNumberGetTypeID()) return null;
        long v;
        return CFNumberGetValue(n, 11 /* kCFNumberSInt64Type */, &v) != 0 ? v : null;
    }

    /// <summary>Значение словаря по строковому ключу (без +1).</summary>
    public static IntPtr Get(IntPtr dict, string key)
    {
        if (dict == IntPtr.Zero) return IntPtr.Zero;
        var k = Str(key);
        try { return CFDictionaryGetValue(dict, k); }
        finally { CFRelease(k); }
    }

    public static byte[]? Bytes(IntPtr data)
    {
        if (data == IntPtr.Zero || CFGetTypeID(data) != CFDataGetTypeID()) return null;
        var len = (int)CFDataGetLength(data);
        var result = new byte[len];
        new ReadOnlySpan<byte>(CFDataGetBytePtr(data), len).CopyTo(result);
        return result;
    }

    public static IntPtr Uuid(ReadOnlySpan<byte> b) => CFUUIDGetConstantUUIDWithBytes(IntPtr.Zero,
        b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15]);
}

internal static unsafe class IOKit
{
    private const string Lib = "/System/Library/Frameworks/IOKit.framework/IOKit";

    [DllImport(Lib)] public static extern IntPtr IOServiceMatching([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern IntPtr IOServiceNameMatching([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern int IOServiceGetMatchingServices(uint mainPort, IntPtr matching, out uint iterator);
    [DllImport(Lib)] public static extern uint IOServiceGetMatchingService(uint mainPort, IntPtr matching);
    [DllImport(Lib)] public static extern uint IOIteratorNext(uint iterator);
    [DllImport(Lib)] public static extern int IOObjectRelease(uint obj);
    [DllImport(Lib)] public static extern int IORegistryEntryCreateCFProperties(uint entry, out IntPtr properties, IntPtr alloc, uint options);
    [DllImport(Lib)] public static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr alloc, uint options);
    [DllImport(Lib)] public static extern int IORegistryEntryGetName(uint entry, byte* name);
    [DllImport(Lib)] public static extern int IOServiceOpen(uint service, uint owningTask, uint type, out uint connect);
    [DllImport(Lib)] public static extern int IOServiceClose(uint connect);
    [DllImport(Lib)] public static extern int IOConnectCallStructMethod(uint connect, uint selector, void* input, nint inputSize, void* output, nint* outputSize);
    [DllImport(Lib)] public static extern int IOCreatePlugInInterfaceForService(uint service, IntPtr pluginType, IntPtr interfaceType, out IntPtr** plugin, out int score);
    [DllImport(Lib)] public static extern int IODestroyPlugInInterface(IntPtr** plugin);

    [DllImport("/usr/lib/libSystem.dylib")] public static extern uint mach_task_self();

    /// <summary>Перебрать службы IOKit по классу; obj освобождается после callback.</summary>
    public static void ForEach(string className, Func<uint, bool> callback)
    {
        if (IOServiceGetMatchingServices(0, IOServiceMatching(className), out var it) != 0) return;
        try
        {
            uint obj;
            while ((obj = IOIteratorNext(it)) != 0)
            {
                bool more;
                try { more = callback(obj); }
                finally { IOObjectRelease(obj); }
                if (!more) break;
            }
        }
        finally { IOObjectRelease(it); }
    }

    public static string Name(uint entry)
    {
        var buf = stackalloc byte[128];
        return IORegistryEntryGetName(entry, buf) == 0 ? Marshal.PtrToStringUTF8((IntPtr)buf) ?? "" : "";
    }

    /// <summary>Свойство записи реестра (+1, освободить через CFRelease).</summary>
    public static IntPtr Property(uint entry, string key)
    {
        var k = CF.Str(key);
        try { return IORegistryEntryCreateCFProperty(entry, k, IntPtr.Zero, 0); }
        finally { CF.CFRelease(k); }
    }
}
