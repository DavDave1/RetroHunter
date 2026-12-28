using System;
using System.Collections.Generic;
using DiskReader;

namespace RetroHunter.Utils.Matchers;

public interface IDiskImage : IDisposable
{
    List<string> GetAllTrackFiles();

    byte[]? ReadFile(string filename);

    byte[]? GetVolumeHeader();

    bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1);
}

public interface IDiskImageFactory
{
    IDiskImage Open(string filePath, DiskImage.ReadMode readMode = DiskImage.ReadMode.SkipAudioTracks);
}

public sealed class DiskImageAdapter(DiskImage diskImage) : IDiskImage
{
    public void Dispose()
    {
        diskImage.Dispose();
    }

    public List<string> GetAllTrackFiles()
    {
        return diskImage.GetAllTrackFiles();
    }

    public byte[]? ReadFile(string filename)
    {
        return diskImage.ReadFile(filename);
    }

    public byte[]? GetVolumeHeader()
    {
        return diskImage.GetVolumeHeader();
    }

    public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1)
    {
        return diskImage.ReadDataRaw(buffer, sector, track, session);
    }
}

public sealed class DiskImageFactory : IDiskImageFactory
{
    public static DiskImageFactory Default { get; } = new();

    public IDiskImage Open(string filePath, DiskImage.ReadMode readMode = DiskImage.ReadMode.SkipAudioTracks)
    {
        return new DiskImageAdapter(new DiskImage(filePath, readMode));
    }
}