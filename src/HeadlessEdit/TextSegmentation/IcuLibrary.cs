using System.Runtime.InteropServices;

namespace HeadlessEdit.TextSegmentation;

/// <summary>Configures the native ICU library used by HeadlessEdit.</summary>
public static class IcuLibrary
{
    private static readonly IcuLibraryLoader Default = new();

    /// <summary>Loads and validates a custom ICU library before the first ICU operation.</summary>
    /// <param name="libraryPath">A native library path or name. The library stays loaded for the life of the process.</param>
    /// <param name="symbolSuffix">The exact suffix, such as <c>_78</c>, or an empty string for unversioned exports. Pass null to detect it.</param>
    public static void Configure(string libraryPath, string? symbolSuffix = null) =>
        Default.Configure(libraryPath, symbolSuffix);

    /// <summary>Validates an already loaded ICU library before the first ICU operation.</summary>
    /// <param name="libraryHandle">A native handle that the caller must keep valid for the life of the process.</param>
    /// <param name="symbolSuffix">The exact suffix, such as <c>_78</c>, or an empty string for unversioned exports. Pass null to detect it.</param>
    public static void Configure(IntPtr libraryHandle, string? symbolSuffix = null) =>
        Default.Configure(libraryHandle, symbolSuffix);

    internal static IntPtr GetExport(string symbolName) => Default.GetExport(symbolName);
}

internal sealed class IcuLibraryLoader
{
    private const int MinVersion = 48;
    private const int MaxVersion = 150;
    private const string ProbeSymbol = "ubrk_open";

    private readonly object _gate = new();
    private (IntPtr Handle, string SymbolSuffix)? _library;

    internal void Configure(string libraryPath, string? symbolSuffix = null)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
            throw new ArgumentException("An ICU library path is required.", nameof(libraryPath));

        lock (_gate)
        {
            EnsureUninitialized();
            var handle = NativeLibrary.Load(libraryPath);
            try
            {
                var suffix = ResolveConfiguredSuffix(handle, symbolSuffix);
                _library = (handle, suffix);
            }
            catch
            {
                // Release only the reference acquired by this unsuccessful configuration.
                NativeLibrary.Free(handle);
                throw;
            }
        }
    }

    internal void Configure(IntPtr libraryHandle, string? symbolSuffix = null)
    {
        if (libraryHandle == IntPtr.Zero)
            throw new ArgumentException("A nonzero ICU library handle is required.", nameof(libraryHandle));

        lock (_gate)
        {
            EnsureUninitialized();
            var suffix = ResolveConfiguredSuffix(libraryHandle, symbolSuffix);
            _library = (libraryHandle, suffix);
        }
    }

    internal IntPtr GetExport(string symbolName)
    {
        ArgumentNullException.ThrowIfNull(symbolName);
        if (symbolName.Length == 0)
            throw new ArgumentException("An ICU symbol name is required.", nameof(symbolName));

        (IntPtr Handle, string SymbolSuffix) library;
        lock (_gate)
        {
            library = _library ??= DiscoverLibrary();
        }

        return NativeLibrary.GetExport(library.Handle, symbolName + library.SymbolSuffix);
    }

    private void EnsureUninitialized()
    {
        if (_library.HasValue)
            throw new InvalidOperationException("The ICU library has already been initialized.");
    }

    private static (IntPtr Handle, string SymbolSuffix) DiscoverLibrary()
    {
        foreach (var candidate in GetLibraryCandidates())
        {
            if (!TryLoadCandidate(candidate, out var handle))
                continue;

            if (DetectSymbolSuffix(handle) is { } suffix)
                return (handle, suffix);

            NativeLibrary.Free(handle);
        }

        throw new DllNotFoundException(
            $"No usable ICU library was found on {RuntimeInformation.OSDescription}. " +
            $"Tried {DescribeLibraryCandidates()}. Use IcuLibrary.Configure(...) to provide an ICU library.");
    }

    private static bool TryLoadCandidate(string candidate, out IntPtr handle) =>
        OperatingSystem.IsWindows()
            // Plugin DLLs can live beside HeadlessEdit.dll in a separate directory from the host.
            ? NativeLibrary.TryLoad(candidate, typeof(IcuLibrary).Assembly,
                DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories, out handle)
            : NativeLibrary.TryLoad(candidate, out handle);

    private static IEnumerable<string> GetLibraryCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Environment.SystemDirectory, "icu.dll");
            yield return Path.Combine(Environment.SystemDirectory, "icuuc.dll");
            for (var version = MaxVersion; version >= MinVersion; version--)
                yield return $"icuuc{version}.dll";
            yield break;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return "/usr/lib/libicucore.dylib";
            yield return "libicucore.dylib";
            yield break;
        }

        if (OperatingSystem.IsAndroid())
        {
            yield return "libicu.so";
            yield return "libicuuc.so";
            yield break;
        }

        yield return "libicuuc.so";
        for (var version = MaxVersion; version >= MinVersion; version--)
            yield return $"libicuuc.so.{version}";
    }

    private static string DescribeLibraryCandidates()
    {
        if (OperatingSystem.IsWindows())
            return $"icu.dll, icuuc.dll, icuuc{MaxVersion}..{MinVersion}.dll";
        if (OperatingSystem.IsMacOS())
            return "/usr/lib/libicucore.dylib, libicucore.dylib";
        if (OperatingSystem.IsAndroid())
            return "libicu.so, libicuuc.so";

        return $"libicuuc.so, libicuuc.so.{MaxVersion}..{MinVersion}";
    }

    private static string ResolveConfiguredSuffix(IntPtr handle, string? symbolSuffix)
    {
        if (symbolSuffix is not null)
        {
            NativeLibrary.GetExport(handle, ProbeSymbol + symbolSuffix);
            return symbolSuffix;
        }

        return DetectSymbolSuffix(handle)
            ?? throw new EntryPointNotFoundException($"The configured library does not export {ProbeSymbol} with a recognized suffix.");
    }

    private static string? DetectSymbolSuffix(IntPtr handle)
    {
        if (NativeLibrary.TryGetExport(handle, ProbeSymbol, out _))
            return string.Empty;

        // Even an unversioned filename can point to a library with versioned exports.
        for (var version = MaxVersion; version >= MinVersion; version--)
        {
            var suffix = $"_{version}";
            if (NativeLibrary.TryGetExport(handle, ProbeSymbol + suffix, out _))
                return suffix;
        }

        return null;
    }
}
