using System.Runtime.InteropServices;

namespace HeadlessEdit.TextSegmentation;

internal sealed unsafe class IcuBreakIteratorHandle : SafeHandle
{
    private readonly delegate* unmanaged[Cdecl]<IntPtr, void> _closePtr;

    public IcuBreakIteratorHandle(
        IntPtr nativeHandle,
        delegate* unmanaged[Cdecl]<IntPtr, void> closePtr)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        if (nativeHandle == IntPtr.Zero)
            throw new ArgumentException("Native ICU break iterator handle cannot be zero.", nameof(nativeHandle));
        if (closePtr == null)
            throw new ArgumentNullException(nameof(closePtr));
        _closePtr = closePtr;
        SetHandle(nativeHandle);
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        // The native library stays loaded for the process lifetime.
        if (handle != IntPtr.Zero && !Environment.HasShutdownStarted)
            _closePtr(handle);

        return true;
    }
}
