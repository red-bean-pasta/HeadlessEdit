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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int UbrkPrecedingDelegate(IcuBreakIteratorHandle breakIterator, int offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int UbrkFollowingDelegate(IcuBreakIteratorHandle breakIterator, int offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate byte UbrkIsBoundaryDelegate(IcuBreakIteratorHandle breakIterator, int offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int UbrkGetRuleStatusDelegate(IcuBreakIteratorHandle breakIterator);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate byte UHasBinaryPropertyDelegate(int codePoint, int property);

    // ICU uchar.h: UProperty.UCHAR_TERMINAL_PUNCTUATION = 28 (stable ABI constant across ICU releases).
    private const int UCharTerminalPunctuation = 28;

    private static readonly object Sync = new();
    private static volatile IcuBreakBindings? _cached;
    private readonly UHasBinaryPropertyDelegate _hasBinaryProperty;

    private IcuBreakBindings(
        IntPtr libraryHandle,
        object sessionToken,
        UbrkOpenDelegate open,
        UbrkSetTextDelegate setText,
        UbrkFirstDelegate first,
        UbrkNextDelegate next,
        UbrkPrecedingDelegate preceding,
        UbrkFollowingDelegate following,
        UbrkIsBoundaryDelegate isBoundary,
        UbrkGetRuleStatusDelegate getRuleStatus,
        UHasBinaryPropertyDelegate hasBinaryProperty,
        delegate* unmanaged[Cdecl]<IntPtr, void> closePtr)
    {
        LibraryHandle = libraryHandle;
        SessionToken = sessionToken;
        Open = open;
        SetText = setText;
        First = first;
        Next = next;
        Preceding = preceding;
        Following = following;
        IsBoundary = isBoundary;
        GetRuleStatus = getRuleStatus;
        _hasBinaryProperty = hasBinaryProperty;
        ClosePtr = closePtr;
    }

    internal IntPtr LibraryHandle { get; }
    internal object SessionToken { get; }
    internal UbrkOpenDelegate Open { get; }
    internal UbrkSetTextDelegate SetText { get; }
    internal UbrkFirstDelegate First { get; }
    internal UbrkNextDelegate Next { get; }
    internal UbrkPrecedingDelegate Preceding { get; }
    internal UbrkFollowingDelegate Following { get; }
    internal UbrkIsBoundaryDelegate IsBoundary { get; }
    internal UbrkGetRuleStatusDelegate GetRuleStatus { get; }
    internal delegate* unmanaged[Cdecl]<IntPtr, void> ClosePtr { get; }

    internal bool IsTerminalPunctuation(int codePoint)
        => _hasBinaryProperty(codePoint, UCharTerminalPunctuation) != 0;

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
            var preceding = Marshal.GetDelegateForFunctionPointer<UbrkPrecedingDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_preceding"));
            var following = Marshal.GetDelegateForFunctionPointer<UbrkFollowingDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_following"));
            var isBoundary = Marshal.GetDelegateForFunctionPointer<UbrkIsBoundaryDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_isBoundary"));
            var getRuleStatus = Marshal.GetDelegateForFunctionPointer<UbrkGetRuleStatusDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_getRuleStatus"));
            var hasBinaryProperty = Marshal.GetDelegateForFunctionPointer<UHasBinaryPropertyDelegate>(
                IcuHooks.GetExportAddress(libraryHandle, version, "u_hasBinaryProperty"));
            var closePtr = (delegate* unmanaged[Cdecl]<IntPtr, void>)
                IcuHooks.GetExportAddress(libraryHandle, version, "ubrk_close");

            var created = new IcuBreakBindings(
                libraryHandle,
                sessionToken,
                open,
                setText,
                first,
                next,
                preceding,
                following,
                isBoundary,
                getRuleStatus,
                hasBinaryProperty,
                closePtr);
            _cached = created;
            return created;
        }
    }
}
