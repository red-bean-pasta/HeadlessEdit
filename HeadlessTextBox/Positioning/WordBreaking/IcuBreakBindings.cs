using System.Runtime.InteropServices;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

internal sealed unsafe class IcuBreakBindings
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr UbrkOpenDelegate(
        int type,
        [MarshalAs(UnmanagedType.LPStr)] string locale,
        char* text,
        int textLen,
        out ErrorCode status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void UbrkSetTextDelegate(
        IcuBreakIteratorHandle breakIterator,
        char* text,
        int textLength,
        out ErrorCode errorCode);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int UbrkFirstDelegate(IcuBreakIteratorHandle breakIterator);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int UbrkNextDelegate(IcuBreakIteratorHandle breakIterator);

    private static readonly object Sync = new();
    private static volatile IcuBreakBindings? _cached;

    private IcuBreakBindings(
        IntPtr libraryHandle,
        object sessionToken,
        UbrkOpenDelegate open,
        UbrkSetTextDelegate setText,
        UbrkFirstDelegate first,
        UbrkNextDelegate next,
        delegate* unmanaged[Cdecl]<IntPtr, void> closePtr)
    {
        LibraryHandle = libraryHandle;
        SessionToken = sessionToken;
        Open = open;
        SetText = setText;
        First = first;
        Next = next;
        ClosePtr = closePtr;
    }

    internal IntPtr LibraryHandle { get; }
    internal object SessionToken { get; }
    internal UbrkOpenDelegate Open { get; }
    internal UbrkSetTextDelegate SetText { get; }
    internal UbrkFirstDelegate First { get; }
    internal UbrkNextDelegate Next { get; }
    internal delegate* unmanaged[Cdecl]<IntPtr, void> ClosePtr { get; }

    internal static IcuBreakBindings GetCurrent()
    {
        var cached = _cached;
        if (cached is not null && IcuHooks.IsSessionActive(cached.LibraryHandle, cached.SessionToken))
            return cached;

        lock (Sync)
        {
            cached = _cached;
            if (cached is not null && IcuHooks.IsSessionActive(cached.LibraryHandle, cached.SessionToken))
                return cached;

            var (libraryHandle, sessionToken, version) = IcuHooks.GetActiveSessionWithVersion();
            var open = Marshal.GetDelegateForFunctionPointer<UbrkOpenDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_open"));
            var setText = Marshal.GetDelegateForFunctionPointer<UbrkSetTextDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_setText"));
            var first = Marshal.GetDelegateForFunctionPointer<UbrkFirstDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_first"));
            var next = Marshal.GetDelegateForFunctionPointer<UbrkNextDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_next"));
            var closePtr = (delegate* unmanaged[Cdecl]<IntPtr, void>)
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_close");

            var created = new IcuBreakBindings(libraryHandle, sessionToken, open, setText, first, next, closePtr);
            _cached = created;
            return created;
        }
    }
}
