using DiscUtils.Iso9660;

namespace DiskReader.IsoFS;

public class IsoImageFileSystemProvider : IFileSystem, IDisposable
{
    private readonly CDReader _cdReader;
    private readonly Stream _isoStream;
    private readonly bool _leaveOpen;
    private readonly Lock _streamLock = new();
    private bool _disposed;

    public IsoImageFileSystemProvider(string filePath)
        : this(CreateFileStream(filePath), leaveOpen: false)
    {
    }

    public IsoImageFileSystemProvider(Stream isoStream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(isoStream);

        if (!isoStream.CanRead || !isoStream.CanSeek)
            throw new ArgumentException("ISO stream must be readable and seekable.", nameof(isoStream));

        _isoStream = isoStream;
        _leaveOpen = leaveOpen;
        try
        {
            _cdReader = new CDReader(_isoStream, true);
        }
        catch
        {
            if (!_leaveOpen)
                _isoStream.Dispose();

            throw;
        }
    }

    public byte[]? ReadFile(string fileName)
    {
        try
        {
            using var fileStream = _cdReader.OpenFile(fileName, FileMode.Open);

            var buffer = new byte[fileStream.Length];
            fileStream.ReadExactly(buffer);
            return buffer;
        }
        catch (FileNotFoundException)
        {
        }

        return null;
    }

    public byte[] GetVolumeHeader()
    {
        var buffer = new byte[IsoDiscReader.SectorSize];
        if (_isoStream is FileStream fileStream)
        {
            RandomAccess.Read(fileStream.SafeFileHandle, buffer, 0);
            return buffer;
        }

        lock (_streamLock)
        {
            var savedPosition = _isoStream.Position;
            try
            {
                _isoStream.Seek(0, SeekOrigin.Begin);
                var totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    var read = _isoStream.Read(buffer, totalRead, buffer.Length - totalRead);
                    if (read == 0)
                        break;

                    totalRead += read;
                }
            }
            finally
            {
                _isoStream.Position = savedPosition;
            }
        }

        return buffer;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _cdReader.Dispose();
        }
        finally
        {
            if (!_leaveOpen)
                _isoStream.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private static FileStream CreateFileStream(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return File.OpenRead(filePath);
    }
}