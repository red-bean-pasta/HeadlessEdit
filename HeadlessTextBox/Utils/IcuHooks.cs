using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;

namespace HeadlessTextBox.Utils;

public static class IcuHooks
{
    private static readonly Func<IntPtr> ReadCommonLibHandle;
    private static readonly Func<int> ReadIcuVersion;
    private static readonly Func<object> ReadSessionToken;

    static IcuHooks()
    {
        var nativeMethodsType = typeof(Icu.Wrapper).Assembly.GetType("Icu.NativeMethods")
            ?? throw new InvalidOperationException("Failed to locate internal type 'Icu.NativeMethods'.");

        // Read the raw _IcuCommonLibHandle field rather than the IcuCommonLibHandle property,
        // because icu.net's property getter lazily loads libicuuc when uninitialized.
        var commonLibHandleField = GetRequiredStaticField(nativeMethodsType, "_IcuCommonLibHandle");
        var icuVersionField = GetRequiredStaticField(nativeMethodsType, "IcuVersion");

        // icu.net's Cleanup() replaces NativeMethods.Methods before calling u_cleanup()/dlclose(),
        // giving us an ABA-free session token even if dlopen reuses the same native library handle.
        var methodsField = GetRequiredStaticField(nativeMethodsType, "Methods");

        ReadCommonLibHandle = Expression.Lambda<Func<IntPtr>>(
            Expression.Field(null, commonLibHandleField)).Compile();
        ReadIcuVersion = Expression.Lambda<Func<int>>(
            Expression.Field(null, icuVersionField)).Compile();
        ReadSessionToken = Expression.Lambda<Func<object>>(
            Expression.Convert(Expression.Field(null, methodsField), typeof(object))).Compile();
    }

    public static T GetMethodPtr<T>(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var (libraryHandle, _, version) = GetActiveSessionWithVersion();
        var ptr = GetExportAddress(libraryHandle, version, name);
        return Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }

    internal static (IntPtr LibraryHandle, object SessionToken) GetActiveSession()
    {
        var sessionToken = ReadSessionToken();
        Thread.MemoryBarrier();
        var handle = ReadCommonLibHandle();

        if (handle == IntPtr.Zero || !ReferenceEquals(sessionToken, ReadSessionToken()))
            throw new InvalidOperationException(
                "ICU native library is not initialized. Call Icu.Wrapper.Init() before using ICU line breaking.");

        return (handle, sessionToken);
    }

    internal static (IntPtr LibraryHandle, object SessionToken, int Version) GetActiveSessionWithVersion()
    {
        var (handle, sessionToken) = GetActiveSession();
        var version = ReadIcuVersion();
        return (handle, sessionToken, version);
    }

    internal static bool IsSessionActive(IntPtr libraryHandle, object sessionToken) =>
        libraryHandle != IntPtr.Zero
        && !Environment.HasShutdownStarted
        && ReferenceEquals(ReadSessionToken(), sessionToken)
        && ReadCommonLibHandle() == libraryHandle;

    internal static IntPtr GetExportAddress(IntPtr libraryHandle, int version, string name)
    {
        var mangled = $"{name}_{version}";
        if (NativeLibrary.TryGetExport(libraryHandle, mangled, out var ptr)
            || NativeLibrary.TryGetExport(libraryHandle, name, out ptr))
            return ptr;

        throw new InvalidOperationException($"ICU Error: Failed to locate method '{name}'.");
    }

    private static FieldInfo GetRequiredStaticField(Type type, string fieldName) =>
        type.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException(
            $"Failed to locate static field '{type.FullName}.{fieldName}'.");
}
