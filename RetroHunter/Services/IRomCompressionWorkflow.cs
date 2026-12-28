using System;
using System.Threading.Tasks;
using RetroHunter.Models;

namespace RetroHunter.Services;

public interface IRomCompressionWorkflow
{
    Task<bool> CompressRomAsync(Rom rom, IProgress<TaskProgressUpdate>? progress = null);
}
