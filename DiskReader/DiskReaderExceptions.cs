namespace DiskReader;

public class DiskReaderException : Exception
{
    public DiskReaderException(string message) : base(message)
    {
    }

    public DiskReaderException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class UnsupportedFormatException : DiskReaderException
{
    public UnsupportedFormatException(string message) : base(message)
    {
    }

    public UnsupportedFormatException(string message, Exception innerException) : base(message, innerException)
    {
    }
}