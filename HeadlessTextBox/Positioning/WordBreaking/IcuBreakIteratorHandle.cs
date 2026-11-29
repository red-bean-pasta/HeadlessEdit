using System.Runtime.InteropServices;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning.WordBreaking;

internal unsafe class IcuBreakIteratorHandle : SafeHandle
{
    private readonly delegate* unmanaged[Cdecl]<IntPtr, void> _closePtr;
    private readonly IntPtr _libraryHandle;
    private readonly object _sessionToken;

    internal IcuBreakIteratorHandle(
        IntPtr nativeHandle,
        delegate* unmanaged[Cdecl]<IntPtr, void> closePtr,
        IntPtr libraryHandle,
        object sessionToken)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        if (nativeHandle == IntPtr.Zero)
            throw new ArgumentException("Native ICU break iterator handle cannot be zero.", nameof(nativeHandle));
        if (closePtr == null)
            throw new ArgumentNullException(nameof(closePtr));
        if (libraryHandle == IntPtr.Zero)
            throw new ArgumentException("ICU library handle cannot be zero.", nameof(libraryHandle));
        ArgumentNullException.ThrowIfNull(sessionToken);

        _closePtr = closePtr;
        _libraryHandle = libraryHandle;
        _sessionToken = sessionToken;
        SetHandle(nativeHandle);
    }

    protected IcuBreakIteratorHandle(IntPtr nativeHandle)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        if (nativeHandle == IntPtr.Zero)
            throw new ArgumentException("Native ICU break iterator handle cannot be zero.", nameof(nativeHandle));

        _sessionToken = null!;
        SetHandle(nativeHandle);
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected virtual bool IsNativeSessionActive() =>
        IcuHooks.IsSessionActive(_libraryHandle, _sessionToken);

    protected virtual void CloseNativeHandle(IntPtr nativeHandle) =>
        _closePtr(nativeHandle);

    protected override bool ReleaseHandle()
    {
        // Icu.Wrapper.Cleanup() invokes u_cleanup() and dlclose/FreeLibrary on libicuuc;
        // skip ubrk_close if ICU was already torn down so finalization cannot jump into unloaded code,
        // and use an unmanaged function pointer to avoid managed delegate finalization-order issues.
        if (handle != IntPtr.Zero && IsNativeSessionActive())
            CloseNativeHandle(handle);

        return true;
    }
}
