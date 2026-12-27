using DiskReader.IsoFS;
using DiskReader.OperaFS;

namespace DiskReader;

public class DiskImage : IDisposable
{
    public enum ReadMode
    {
        SkipAudioTracks,
        TreatAudioTracksAsData
    }

    private readonly IFileSystemProvider _fsProvider;

    public DiskImage(string filePath, ReadMode readMode = ReadMode.SkipAudioTracks)
    {
        if (string.Equals(Path.GetExtension(filePath), ".iso", StringComparison.OrdinalIgnoreCase))
        {
            _fsProvider = new IsoImageFileSystemProvider(filePath);
        }
        else
        {
            var fsProvider = (CreateProvider(filePath, readMode, ProviderType.RawIso) ?? CreateProvider(filePath, readMode, ProviderType.Opera)) ??
                             CreateProvider(filePath, readMode, ProviderType.Raw);

            _fsProvider = fsProvider ?? throw new UnsupportedFormatException($"Unknown filesystem for {filePath}");
        }
    }

    public void Dispose()
    {
        _fsProvider.Dispose();
    }

    public List<string> GetAllTrackFiles()
    {
        return _fsProvider.GetAllTrackFiles();
    }

    public byte[]? ReadFile(string filename)
    {
        return _fsProvider.ReadFile(filename);
    }

    public byte[] GetVolumeHeader()
    {
        return _fsProvider.GetVolumeHeader();
    }

    public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1)
    {
        return _fsProvider.ReadDataRaw(buffer, sector, track, session);
    }

    private static IFileSystemProvider? CreateProvider(string filePath, ReadMode mode, ProviderType type)
    {
        try
        {
            return type switch
            {
                ProviderType.RawIso => new RawIsoFileSystemProvider(filePath, mode),
                ProviderType.Opera => new OperaFileSystemProvider(filePath, mode),
                _ => new RawFileSystemProvider(filePath, mode)
            };
        }
        catch (UnsupportedFormatException)
        {
        }

        return null;
    }


    private enum ProviderType
    {
        RawIso,
        Opera,
        Raw
    }
}