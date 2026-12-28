using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RetroHunter.Models;

public class Rom : ModelBase
{
    public string Hash { get; set; } = string.Empty;

    public List<RomFile> RomFiles { get; set; } = [];

    public string PatchUrl { get; set; } = string.Empty;

    public string RaName { get; set; } = string.Empty;

    [JsonIgnore] public Game? Game => Parent != null ? (Game)Parent : null;

    public RomFile AddRomFile(string filePath, uint crc32)
    {
        var romFile = new RomFile { FilePath = filePath.TrimStart('/'), Crc32 = crc32 };
        romFile.SetParent(this);
        RomFiles.Add(romFile);

        return romFile;
    }

    public void InitParents(ModelBase parent)
    {
        Parent = parent;
        RomFiles.ForEach(rf => rf.SetParent(this));
    }
}