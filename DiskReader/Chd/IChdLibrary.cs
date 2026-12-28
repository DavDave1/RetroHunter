using System.Text;

namespace DiskReader.Chd;

internal interface IChdHandle : IDisposable
{
}

internal interface IChdLibrary
{
    int Open(string filePath, out IChdHandle? handle);

    ChdHeader GetHeader(IChdHandle handle);

    bool TryGetMetadata(IChdHandle handle, uint tag, uint index, out string metadata);

    bool ReadHunk(IChdHandle handle, uint hunkIndex, byte[] buffer);
}

internal sealed class NativeChdLibrary : IChdLibrary
{
    public static NativeChdLibrary Instance { get; } = new();

    private NativeChdLibrary()
    {
    }

    public int Open(string filePath, out IChdHandle? handle)
    {
        var result = LibChdAccess.Open(filePath, ChdConstants.CHD_OPEN_READ, IntPtr.Zero, out var chd);
        if (result != 0 || chd.IsInvalid)
        {
            chd.Dispose();
            handle = null;
            return result;
        }

        handle = new NativeChdHandle(chd);
        return result;
    }

    public ChdHeader GetHeader(IChdHandle handle)
    {
        return LibChdAccess.GetHeader(Unwrap(handle));
    }

    public bool TryGetMetadata(IChdHandle handle, uint tag, uint index, out string metadata)
    {
        var buffer = new byte[256];
        uint resultLen = 0;

        var result = LibChdAccess.GetMetadata(Unwrap(handle), tag, index, buffer, (uint)buffer.Length, ref resultLen);
        if (result != 0)
        {
            metadata = string.Empty;
            return false;
        }

        var length = (int)Math.Min(resultLen, (uint)buffer.Length);
        metadata = Encoding.UTF8.GetString(buffer, 0, length);
        return true;
    }

    public bool ReadHunk(IChdHandle handle, uint hunkIndex, byte[] buffer)
    {
        return LibChdAccess.ReadHunk(Unwrap(handle), hunkIndex, buffer) == 0;
    }

    private static SafeChdHandle Unwrap(IChdHandle handle)
    {
        return handle is NativeChdHandle native
            ? native.Handle
            : throw new ArgumentException("Handle was not created by NativeChdLibrary.", nameof(handle));
    }

    private sealed class NativeChdHandle(SafeChdHandle handle) : IChdHandle
    {
        public SafeChdHandle Handle { get; } = handle;

        public void Dispose()
        {
            Handle.Dispose();
        }
    }
}
