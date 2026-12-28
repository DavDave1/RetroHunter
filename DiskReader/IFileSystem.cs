namespace DiskReader;

public interface IFileSystem
{
    byte[]? ReadFile(string fileName);

    byte[] GetVolumeHeader();
}