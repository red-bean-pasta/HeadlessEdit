using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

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
                var suffix = ResolveConfiguredSuffix(handle, symbolSuffix, libraryPath);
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
        var candidates = GetLibraryCandidates().ToArray();
        foreach (var candidate in candidates)
        {
            if (!TryLoadCandidate(candidate, out var handle))
                continue;

            if (DetectSymbolSuffix(handle, GetFilenameSuffix(candidate)) is { } suffix)
                return (handle, suffix);

            NativeLibrary.Free(handle);
        }

        throw new DllNotFoundException(
            $"No usable ICU library was found on {RuntimeInformation.OSDescription}. " +
            $"Tried {string.Join(", ", candidates)}. Use IcuLibrary.Configure(...) to provide an ICU library.");
    }

    internal static bool TryLoadCandidate(string candidate, out IntPtr handle) =>
        OperatingSystem.IsWindows()
            // Keep the current working directory out of automatic DLL discovery.
            ? NativeLibrary.TryLoad(candidate, typeof(IcuLibrary).Assembly, DllImportSearchPath.SafeDirectories, out handle)
            : NativeLibrary.TryLoad(candidate, out handle);

    internal static IEnumerable<string> GetLibraryCandidates()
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

    private static string ResolveConfiguredSuffix(IntPtr handle, string? symbolSuffix, string? libraryPath = null)
    {
        if (symbolSuffix is not null)
        {
            NativeLibrary.GetExport(handle, ProbeSymbol + symbolSuffix);
            return symbolSuffix;
        }

        var preferredSuffix = libraryPath is null ? null : GetFilenameSuffix(libraryPath);
        return DetectSymbolSuffix(handle, preferredSuffix)
            ?? throw new EntryPointNotFoundException($"The configured library does not export {ProbeSymbol} with a recognized suffix.");
    }

    private static string? GetFilenameSuffix(string path)
    {
        var match = Regex.Match(Path.GetFileName(path),
            @"^(?:icuuc(?<major>[0-9]+)\.dll|libicuuc\.so\.(?<major>[0-9]+)(?:\.[0-9]+)*|libicuuc\.(?<major>[0-9]+)(?:\.[0-9]+)*\.dylib)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? "_" + match.Groups["major"].Value : null;
    }

    private static string? DetectSymbolSuffix(IntPtr handle, string? preferredSuffix)
    {
        if (preferredSuffix is not null && NativeLibrary.TryGetExport(handle, ProbeSymbol + preferredSuffix, out _))
            return preferredSuffix;

        if (NativeLibrary.TryGetExport(handle, ProbeSymbol, out _))
            return string.Empty;

        // Even an unversioned filename can point to a library with versioned exports.
        for (var version = MaxVersion; version >= MinVersion; version--)
        {
            var suffix = $"_{version}";
            if (suffix != preferredSuffix && NativeLibrary.TryGetExport(handle, ProbeSymbol + suffix, out _))
                return suffix;
        }

        return null;
    }
}
