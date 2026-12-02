using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;

namespace HeadlessTextBox.Benchmarks.Infrastructure;

public sealed class BenchmarkAvaloniaApp : Application
{
}

public static class AvaloniaHeadlessBootstrap
{
    private static readonly object SyncLock = new();
    private static bool _initialized;

    public static FontFamily BenchmarkFontFamily { get; } =
        new("avares://HeadlessTextBox.Benchmarks/Assets#Liberation Sans");

    public static void EnsureInitialized()
    {
        if (_initialized)
            return;

        lock (SyncLock)
        {
            if (_initialized)
                return;

            AppBuilder.Configure<BenchmarkAvaloniaApp>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();

            _initialized = true;
        }
    }
}
