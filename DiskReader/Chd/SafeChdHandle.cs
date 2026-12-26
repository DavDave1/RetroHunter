using System.Runtime.InteropServices;

namespace DiskReader.Chd;

internal sealed class SafeChdHandle : SafeHandle
{
    public SafeChdHandle() : base(IntPtr.Zero, ownsHandle: true)
    {
    }

    internal SafeChdHandle(IntPtr preexistingHandle, bool ownsHandle) : base(IntPtr.Zero, ownsHandle)
    {
        SetHandle(preexistingHandle);
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        LibChdAccess.Close(handle);
        return true;
    }
}
