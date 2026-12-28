using System.Text.Json.Serialization;

namespace RetroHunter.Models;

public class RomFile : ModelBase
{
    public string FilePath { get; set; } = string.Empty;

    public uint Crc32 { get; set; }

    [JsonIgnore] public Rom? Rom => Parent as Rom;

    public void SetParent(Rom rom)
    {
        Parent = rom;
    }
}