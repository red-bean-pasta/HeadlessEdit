using System.Runtime.InteropServices;
using HeadlessEdit.TextSegmentation;
using Xunit;

namespace HeadlessEdit.Tests;

public class IcuLibraryTests
{
    private const int MinIcuMajor = 48;
    private const int MaxIcuMajor = 150;

    // Keep this caller-owned handle valid for every loader configured with it.
    private static readonly Lazy<(string Path, IntPtr Handle, string Suffix)> InstalledIcu = new(LoadInstalledIcu);

    [Fact]
    public void GetExport_AutoDiscoveryResolvesRequiredSymbols()
    {
        var loader = new IcuLibraryLoader();
        var symbols = new[]
        {
            "ubrk_open", "ubrk_setText", "ubrk_first", "ubrk_next", "ubrk_preceding",
            "ubrk_following", "ubrk_isBoundary", "ubrk_getRuleStatus", "ubrk_close", "u_hasBinaryProperty"
        };

        foreach (var symbol in symbols)
            Assert.NotEqual(IntPtr.Zero, loader.GetExport(symbol));
    }

    [Fact]
    public void PublicConfigure_RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentException>("libraryPath", () => IcuLibrary.Configure(null!));
        Assert.Throws<ArgumentException>("libraryPath", () => IcuLibrary.Configure(""));
        Assert.Throws<ArgumentException>("libraryHandle", () => IcuLibrary.Configure(IntPtr.Zero));
    }

    [Fact]
    public void GetExport_RejectsInvalidNamesBeforeInitialization()
    {
        var loader = new IcuLibraryLoader();

        Assert.Throws<ArgumentNullException>("symbolName", () => loader.GetExport(null!));
        Assert.Throws<ArgumentException>("symbolName", () => loader.GetExport(""));
        loader.Configure(InstalledIcu.Value.Handle);
    }

    [Fact]
    public void GetExport_ThrowsForMissingSymbol()
    {
        var loader = new IcuLibraryLoader();

        Assert.Throws<EntryPointNotFoundException>(() => loader.GetExport("headless_edit_nonexistent_icu_export"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public void ConfigurePath_RejectsInvalidPath(string? libraryPath)
    {
        var loader = new IcuLibraryLoader();

        Assert.Throws<ArgumentException>("libraryPath", () => loader.Configure(libraryPath!));
    }

    [Fact]
    public void ConfigurePath_MissingLibraryAllowsAutoDiscovery()
    {
        var loader = new IcuLibraryLoader();
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing-icu");

        Assert.Throws<DllNotFoundException>(() => loader.Configure(missingPath));
        Assert.NotEqual(IntPtr.Zero, loader.GetExport("ubrk_open"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfigurePath_ResolvesExportsAndCanOnlySucceedOnce(bool useExplicitSuffix)
    {
        var loader = new IcuLibraryLoader();
        var (path, handle, suffix) = InstalledIcu.Value;

        loader.Configure(path, useExplicitSuffix ? suffix : null);

        Assert.Equal(NativeLibrary.GetExport(handle, "ubrk_open" + suffix), loader.GetExport("ubrk_open"));
        Assert.Throws<InvalidOperationException>(() => loader.Configure(path));
        Assert.Throws<InvalidOperationException>(() => loader.Configure(handle));
    }

    [Fact]
    public void ConfigurePath_WrongExplicitSuffixCanBeRetried()
    {
        var loader = new IcuLibraryLoader();
        var (path, handle, suffix) = InstalledIcu.Value;

        Assert.Throws<EntryPointNotFoundException>(() => loader.Configure(path, "_headless_edit_invalid"));
        loader.Configure(path);

        Assert.Equal(NativeLibrary.GetExport(handle, "ubrk_open" + suffix), loader.GetExport("ubrk_open"));
    }

    [Fact]
    public void ConfigureHandle_RejectsZeroAndNonIcuLibraryAndCanBeRetried()
    {
        var loader = new IcuLibraryLoader();
        var nonIcuHandle = OperatingSystem.IsWindows()
            ? NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "kernel32.dll"))
            : NativeLibrary.Load("System.Native", typeof(object).Assembly, null);

        try
        {
            Assert.Throws<ArgumentException>("libraryHandle", () => loader.Configure(IntPtr.Zero));
            Assert.Throws<EntryPointNotFoundException>(() => loader.Configure(nonIcuHandle));
        }
        finally
        {
            NativeLibrary.Free(nonIcuHandle);
        }

        loader.Configure(InstalledIcu.Value.Handle);
        Assert.NotEqual(IntPtr.Zero, loader.GetExport("ubrk_open"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfigureHandle_ResolvesExportsAndCanOnlySucceedOnce(bool useExplicitSuffix)
    {
        var loader = new IcuLibraryLoader();
        var (_, handle, suffix) = InstalledIcu.Value;

        loader.Configure(handle, useExplicitSuffix ? suffix : null);

        Assert.Equal(NativeLibrary.GetExport(handle, "u_hasBinaryProperty" + suffix), loader.GetExport("u_hasBinaryProperty"));
        Assert.Throws<InvalidOperationException>(() => loader.Configure(handle));
    }

    [Fact]
    public void Configure_RejectsOverridesAfterAutoDiscovery()
    {
        var loader = new IcuLibraryLoader();
        var (path, handle, _) = InstalledIcu.Value;

        loader.GetExport("ubrk_open");

        Assert.Throws<InvalidOperationException>(() => loader.Configure(path));
        Assert.Throws<InvalidOperationException>(() => loader.Configure(handle));
    }

    [Fact]
    public async Task GetExport_ConcurrentFirstUseReturnsTheSameExport()
    {
        const int workerCount = 8;
        var loader = new IcuLibraryLoader();
        using var barrier = new Barrier(workerCount);

        var workers = Enumerable.Range(0, workerCount).Select(_ => Task.Factory.StartNew(() =>
        {
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            return loader.GetExport("ubrk_open");
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var exports = await Task.WhenAll(workers);
        Assert.NotEqual(IntPtr.Zero, exports[0]);
        Assert.All(exports, export => Assert.Equal(exports[0], export));
    }

    private static (string Path, IntPtr Handle, string Suffix) LoadInstalledIcu()
    {
        foreach (var path in GetInstalledIcuPaths())
        {
            if (!NativeLibrary.TryLoad(path, out var handle))
                continue;

            if (NativeLibrary.TryGetExport(handle, "ubrk_open", out _))
                return (path, handle, "");

            for (var major = MaxIcuMajor; major >= MinIcuMajor; major--)
            {
                var suffix = $"_{major}";
                if (NativeLibrary.TryGetExport(handle, "ubrk_open" + suffix, out _))
                    return (path, handle, suffix);
            }

            NativeLibrary.Free(handle);
        }

        throw new DllNotFoundException("Tests require a native ICU library with the break-iterator exports.");
    }

    private static IEnumerable<string> GetInstalledIcuPaths()
    {
        if (OperatingSystem.IsWindows())
            return new[]
            {
                Path.Combine(Environment.SystemDirectory, "icu.dll"),
                Path.Combine(Environment.SystemDirectory, "icuuc.dll")
            };
        if (OperatingSystem.IsMacOS())
            return new[] { "/usr/lib/libicucore.dylib" };
        if (OperatingSystem.IsAndroid())
            return new[] { "libicu.so", "libicuuc.so" };

        return new[] { "libicuuc.so" }.Concat(Enumerable.Range(MinIcuMajor, MaxIcuMajor - MinIcuMajor + 1)
            .Reverse()
            .Select(major => $"libicuuc.so.{major}"));
    }
}
