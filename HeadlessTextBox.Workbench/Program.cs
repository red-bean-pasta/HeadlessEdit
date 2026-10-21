using Avalonia;
using Icu;

namespace HeadlessTextBox.Workbench;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(
                typeof(Wrapper).Assembly,
                (libraryName, _, _) =>
                {
                    if (libraryName is "libdl.so" or "libdl")
                    {
                        if (System.Runtime.InteropServices.NativeLibrary.TryLoad("libdl.so.2", out var handle))
                            return handle;
                        if (System.Runtime.InteropServices.NativeLibrary.TryLoad("libc.so.6", out handle))
                            return handle;
                    }
                    return IntPtr.Zero;
                });

            Wrapper.Init();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FATAL] ICU Native Library initialization failed: {ex.Message}");
            throw;
        }

        BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
