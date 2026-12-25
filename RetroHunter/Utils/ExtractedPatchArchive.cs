using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace RetroHunter.Utils;

internal class ExtractedPatchArchive(string archiveFilePath) : IDisposable
{
    private DirectoryInfo? _extractDirInfo;

    public void Dispose()
    {
        _extractDirInfo?.Delete(true);
        File.Delete(archiveFilePath);
    }

    public async Task ExtractPatch()
    {
        var extractDir = Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(archiveFilePath));
        _extractDirInfo = Directory.CreateDirectory(extractDir);

        // Open file as archive
        {
            using Stream stream = File.OpenRead(archiveFilePath);
            using var reader = ReaderFactory.OpenReader(stream);

            await Task.Run(() =>
                reader.WriteAllToDirectory(extractDir, new ExtractionOptions
                {
                    ExtractFullPath = true,
                    Overwrite = true
                }));
        }
    }

    public IEnumerable<FileInfo> FindPatchByName(string romName, string extension)
    {
        return _extractDirInfo?
            .EnumerateFiles($"{Path.GetFileNameWithoutExtension(romName)}.{extension}") ?? [];
    }

    public IEnumerable<FileInfo> FindPatchByExtension(string extension)
    {
        return _extractDirInfo?.EnumerateFiles($"*.{extension}") ?? [];
    }
}