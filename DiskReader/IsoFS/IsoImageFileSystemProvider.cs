using DiscUtils.Iso9660;

namespace DiskReader.IsoFS;

public class IsoImageFileSystemProvider : IFileSystemProvider
{
    private readonly CDReader _cdReader;

    private readonly string _isoFileName;
    private readonly FileStream _isoStream;
    private bool _disposed;

    public IsoImageFileSystemProvider(string filePath)
    {
        _isoFileName = filePath;
        _isoStream = File.OpenRead(_isoFileName);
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

    public List<string> GetAllTrackFiles()
    {
        return [_isoFileName];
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
        throw new NotImplementedException();
    }

    public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session)
    {
        throw new NotImplementedException();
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
    }
}