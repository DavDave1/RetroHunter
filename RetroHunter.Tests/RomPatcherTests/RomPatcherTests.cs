using RomPatcher;

namespace RetroHunter.Tests.RomPatcherTests;

[Trait("Category", "Integration")]
public class RomPatcherTest
{
    [Theory]
    [InlineData("../../../TestRoms/patch/test_patch.bps")]
    public async Task ReadBpsPatch(string patch)
    {
        if (!Path.Exists(patch)) Assert.Skip($"Test patch not found: {patch}");

        using var bps = await Bps.Create(patch);

        Assert.True(bps.IsValid());
    }

    [Theory]
    [InlineData("../../../TestRoms/patch/test_patch.bps", "../../../TestRoms/patch/source.sfc")]
    public async Task ApplyPatch(string patch, string source)
    {
        if (!Path.Exists(patch)) Assert.Skip($"Test patch not found: {patch}");
        if (!Path.Exists(source)) Assert.Skip($"Test ROM not found: {source}");

        var target = Path.Combine(Path.GetTempPath(), $"RetroHunter_PatchTest_{Guid.NewGuid():N}.sfc");
        try
        {
            using var sourceStream = File.OpenRead(source);
            var patcher = new Patcher(patch, sourceStream, target);
            await patcher.ApplyPatch();

            Assert.True(File.Exists(target));
        }
        finally
        {
            if (File.Exists(target))
                File.Delete(target);
        }
    }
}