using Icu;
using Xunit;

namespace HeadlessTextBox.Tests.Fixtures;

public sealed class IcuFixture : IDisposable
{
    static IcuFixture()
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
    }

    public IcuFixture()
    {
        Wrapper.Init();
    }

    public void Dispose()
    {
        Wrapper.Cleanup();
    }
}

[CollectionDefinition("ICU Collection")]
public class IcuCollection : ICollectionFixture<IcuFixture>
{ }
