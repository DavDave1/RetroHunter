namespace DiskReader;

public interface IDiscReaderFactory
{
    IDiscReader Create(string filePath, DiscReadMode readMode);
}