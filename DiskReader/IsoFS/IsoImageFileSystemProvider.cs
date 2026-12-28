using DiscUtils.Iso9660;

namespace DiskReader.IsoFS;

public class IsoImageFileSystemProvider : IFileSystem, IDisposable
{
    private readonly CDReader _cdReader;
    private readonly FileStream _isoStream;
    private bool _disposed;

    public IsoImageFileSystemProvider(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        _isoStream = File.OpenRead(filePath);
        try
        {
            _cdReader = new CDReader(_isoStream, true);
        }
        catch
        {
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
        RandomAccess.Read(_isoStream.SafeFileHandle, buffer, 0);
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
            _isoStream.Dispose();
        }

        GC.SuppressFinalize(this);
    }
}