using System.Runtime.InteropServices;
using Icu;

namespace HeadlessTextBox.Benchmarks.Infrastructure;

public static class IcuBootstrap
{
    private static readonly object SyncLock = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        if (_initialized)
            return;

        lock (SyncLock)
        {
            if (_initialized)
                return;

            NativeLibrary.SetDllImportResolver(
                typeof(Wrapper).Assembly,
                static (libraryName, _, _) =>
                {
                    if (libraryName is "libdl.so" or "libdl")
                    {
                        if (NativeLibrary.TryLoad("libdl.so.2", out var handle))
                            return handle;
                        if (NativeLibrary.TryLoad("libc.so.6", out handle))
                            return handle;
                    }

                    return IntPtr.Zero;
                });

            Wrapper.Init();
            _initialized = true;
        }
    }
}
