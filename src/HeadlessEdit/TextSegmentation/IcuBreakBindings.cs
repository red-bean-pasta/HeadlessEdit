using System.Runtime.InteropServices;

namespace HeadlessEdit.TextSegmentation;

internal sealed unsafe class IcuBreakBindings
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate IntPtr UbrkOpenDelegate(
        int type,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string locale,
        char* text,
        int textLen,
        ref int status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void UbrkSetTextDelegate(
        IcuBreakIteratorHandle breakIterator,
        char* text,
        int textLength,
        ref int status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int UbrkFirstDelegate(IcuBreakIteratorHandle breakIterator);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int UbrkNextDelegate(IcuBreakIteratorHandle breakIterator);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int UbrkPrecedingDelegate(IcuBreakIteratorHandle breakIterator, int offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int UbrkFollowingDelegate(IcuBreakIteratorHandle breakIterator, int offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate byte UbrkIsBoundaryDelegate(IcuBreakIteratorHandle breakIterator, int offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int UbrkGetRuleStatusDelegate(IcuBreakIteratorHandle breakIterator);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte UHasBinaryPropertyDelegate(int codePoint, int property);

    // ICU uchar.h: UProperty.UCHAR_TERMINAL_PUNCTUATION = 28 (stable ABI constant across ICU releases).
    private const int UCharTerminalPunctuation = 28;

    private static readonly object Sync = new();
    private static volatile IcuBreakBindings? _instance;
    private readonly UHasBinaryPropertyDelegate _hasBinaryProperty;

    private IcuBreakBindings(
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

    public UbrkOpenDelegate Open { get; }
    public UbrkSetTextDelegate SetText { get; }
    public UbrkFirstDelegate First { get; }
    public UbrkNextDelegate Next { get; }
    public UbrkPrecedingDelegate Preceding { get; }
    public UbrkFollowingDelegate Following { get; }
    public UbrkIsBoundaryDelegate IsBoundary { get; }
    public UbrkGetRuleStatusDelegate GetRuleStatus { get; }
    public delegate* unmanaged[Cdecl]<IntPtr, void> ClosePtr { get; }

    public bool IsTerminalPunctuation(int codePoint)
        => _hasBinaryProperty(codePoint, UCharTerminalPunctuation) != 0;

    public static IcuBreakBindings Instance
    {
        get
        {
            var instance = _instance;
            if (instance is not null)
                return instance;

            lock (Sync)
            {
                // Retry a failed discovery so callers can configure ICU and try again.
                return _instance ??= Create();
            }
        }
    }

    private static IcuBreakBindings Create() => new(
        Marshal.GetDelegateForFunctionPointer<UbrkOpenDelegate>(IcuLibrary.GetExport("ubrk_open")),
        Marshal.GetDelegateForFunctionPointer<UbrkSetTextDelegate>(IcuLibrary.GetExport("ubrk_setText")),
        Marshal.GetDelegateForFunctionPointer<UbrkFirstDelegate>(IcuLibrary.GetExport("ubrk_first")),
        Marshal.GetDelegateForFunctionPointer<UbrkNextDelegate>(IcuLibrary.GetExport("ubrk_next")),
        Marshal.GetDelegateForFunctionPointer<UbrkPrecedingDelegate>(IcuLibrary.GetExport("ubrk_preceding")),
        Marshal.GetDelegateForFunctionPointer<UbrkFollowingDelegate>(IcuLibrary.GetExport("ubrk_following")),
        Marshal.GetDelegateForFunctionPointer<UbrkIsBoundaryDelegate>(IcuLibrary.GetExport("ubrk_isBoundary")),
        Marshal.GetDelegateForFunctionPointer<UbrkGetRuleStatusDelegate>(IcuLibrary.GetExport("ubrk_getRuleStatus")),
        Marshal.GetDelegateForFunctionPointer<UHasBinaryPropertyDelegate>(IcuLibrary.GetExport("u_hasBinaryProperty")),
        (delegate* unmanaged[Cdecl]<IntPtr, void>)IcuLibrary.GetExport("ubrk_close"));
}
