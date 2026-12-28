using System;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using SharpCompress.Common;

namespace RetroHunter.Services;

public class RomFileStream(string absolutePath) : IDisposable
{
    public enum OpenMode
    {
        ExtractToTempFile,
        StreamCompressed
    }

    private readonly string _absolutePath = absolutePath;
    private IWritableArchive? _archiveReader;
    private Stream? _archiveStream;
    private long _crc32 = -1;

    private Stream? _fileStream;

    private bool _isTempFile;
    private string _tempFolderPath = string.Empty;

    public void Dispose()
    {
        Close();
        GC.SuppressFinalize(this);
    }

    public Stream GetStream()
    {
        return _fileStream!;
    }

    public void Open(OpenMode openMode)
    {
        if (_fileStream != null) return;

        if (!RomPathResolver.IsCompressed(_absolutePath))
        {
            _fileStream = File.OpenRead(_absolutePath);
            return;
        }

        try
        {
            _archiveStream?.Dispose();
            _archiveStream = File.OpenRead(_absolutePath);
            _archiveReader?.Dispose();
            _archiveReader = ZipArchive.OpenArchive(_archiveStream);

            var entry = _archiveReader.Entries.FirstOrDefault(e => !e.IsDirectory)
                        ?? throw new InvalidDataException($"Zip archive '{_absolutePath}' contains no entries.");
            _crc32 = entry.Crc;

            _isTempFile = openMode == OpenMode.ExtractToTempFile;
            if (_isTempFile)
            {
                var baseName = Path.GetFileNameWithoutExtension(_absolutePath);
                _tempFolderPath = Path.Combine(Path.GetTempPath(), $"RetroHunter_{baseName}_{Guid.NewGuid():N}");
                Directory.CreateDirectory(_tempFolderPath);

                entry.WriteToDirectory(_tempFolderPath, new ExtractionOptions
                {
                    ExtractFullPath = true,
                    Overwrite = true
                });

                var extractedFile = Directory.EnumerateFiles(_tempFolderPath, "*", SearchOption.AllDirectories)
                                        .FirstOrDefault()
                                    ?? throw new InvalidDataException(
                                        $"No file extracted from zip archive '{_absolutePath}'.");
                _fileStream = File.OpenRead(extractedFile);
            }
            else
            {
                _fileStream = entry.OpenEntryStream();
            }
        }
        catch
        {
            Close();
            throw;
        }
    }

    public void Close()
    {
        _fileStream?.Dispose();
        _fileStream = null;

        _archiveReader?.Dispose();
        _archiveReader = null;

        _archiveStream?.Dispose();
        _archiveStream = null;

        if (_isTempFile)
        {
            var tempFolder = _tempFolderPath;
            _isTempFile = false;
            _tempFolderPath = string.Empty;

            if (!string.IsNullOrEmpty(tempFolder) && Directory.Exists(tempFolder))
                Directory.Delete(tempFolder, true);
        }
    }

    public async Task<uint> GetCrc32()
    {
        Open(OpenMode.StreamCompressed);

        // If crc is not computed, compute it now.
        // NOTE: for compressed files, CRC is always computed from the archive entry header.
        if (_crc32 == -1)
        {
            if (_fileStream!.CanSeek && _fileStream.Position != 0)
                _fileStream.Position = 0;

            var crc32 = new Crc32();
            await crc32.AppendAsync(_fileStream);
            _crc32 = crc32.GetCurrentHashAsUInt32();
        }

        Close();
        return (uint)_crc32;
    }
}