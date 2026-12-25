using System;
using System.Threading.Tasks;
using RetroHunter.Models;

namespace RetroHunter.Services;

public class CompressProgress
{
    public float Percent { get; set; }
}

public interface ICompressService
{
    public Task CompressRom(UserConfig config, Rom rom, IProgress<CompressProgress>? progress = null);
}