using System.Runtime.InteropServices;
using RetroHunter.Utils;

namespace RetroHunter.Tests.UtilsTests;

public class FileUtilsTests : IDisposable
{
    private readonly string _tempDir;

    public FileUtilsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterFileUtilsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void UniquePath_WhenPathDoesNotExist_ReturnsOriginalPath()
    {
        var path = Path.Combine(_tempDir, "rom.sfc");

        Assert.Equal(path, FileUtils.UniquePath(path));
    }

    [Fact]
    public void UniquePath_WhenDuplicatesExist_IncrementsCounterFromBasePathWithoutChaining()
    {
        var basePath = Path.Combine(_tempDir, "foo");
        File.WriteAllText(basePath, "0");

        var first = FileUtils.UniquePath(basePath);
        Assert.Equal($"{basePath} (0)", first);
        File.WriteAllText(first, "1");

        var second = FileUtils.UniquePath(basePath);
        Assert.Equal($"{basePath} (1)", second);
        File.WriteAllText(second, "2");

        var third = FileUtils.UniquePath(basePath);
        Assert.Equal($"{basePath} (2)", third);
    }

    [Fact]
    public void UniquePath_WhenDirectoryExists_IncrementsCounterFromBasePath()
    {
        var baseDir = Path.Combine(_tempDir, "mydir");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory($"{baseDir} (0)");

        Assert.Equal($"{baseDir} (1)", FileUtils.UniquePath(baseDir));
    }

    [Fact]
    public void FindTool_FindsExistingToolInPathAndReturnsEmptyWhenMissing()
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var toolBaseName = $"retrohunter_test_tool_{Guid.NewGuid():N}";
            var executableName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? toolBaseName + ".exe"
                : toolBaseName;
            var expectedPath = Path.Combine(_tempDir, executableName);
            File.WriteAllText(expectedPath, string.Empty);

            var updatedPath = string.IsNullOrEmpty(originalPath)
                ? _tempDir
                : $"{_tempDir}{Path.PathSeparator}{originalPath}";
            Environment.SetEnvironmentVariable("PATH", updatedPath);

            Assert.Equal(expectedPath, FileUtils.FindTool("nonexistent_first_choice", toolBaseName));
            Assert.Equal(string.Empty, FileUtils.FindTool($"missing_{Guid.NewGuid():N}"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    [Fact]
    public void MoveToTrash_WhenFileMissing_ThrowsFileNotFoundMessage()
    {
        var missingPath = Path.Combine(_tempDir, "does_not_exist.bin");

        var ex = Assert.Throws<Exception>(() => FileUtils.MoveToTrash(missingPath));

        Assert.Contains(missingPath, ex.Message);
    }
}