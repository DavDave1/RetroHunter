using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RetroHunter.Services;
using RetroHunter.Utils;

namespace RetroHunter.Tests.ChdmanTests;

[Trait("Category", "Integration")]
public class ChdmanTests(ITestOutputHelper outputHelper) : IDisposable
{
    private readonly ServiceProvider _serviceProvider = new ServiceCollection()
        .AddLogging(builder => builder.AddXUnit(outputHelper))
        .BuildServiceProvider();

    public void Dispose()
    {
        _serviceProvider.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("../../../TestRoms/ps1/007 Racing (USA).cue")]
    public async Task CompressCD(string inputPath)
    {
        if (!Path.Exists(inputPath)) Assert.Skip($"Test ROM not found: {inputPath}");

        var chdmanPath = FileUtils.FindTool("chdman");
        if (string.IsNullOrEmpty(chdmanPath)) Assert.Skip("chdman executable not found.");

        var outPath = Path.Combine(Path.GetTempPath(), $"RetroHunter_ChdmanTest_{Guid.NewGuid():N}.chd");
        try
        {
            var chdman = new Chdman(null, chdmanPath);

            await chdman.Compress(Chdman.CompressType.CD, inputPath, outPath);

            Assert.True(File.Exists(outPath));
        }
        finally
        {
            if (File.Exists(outPath))
                File.Delete(outPath);
        }
    }
}