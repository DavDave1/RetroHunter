using System;
using System.Threading.Tasks;
using RetroHunter.Models;

namespace RetroHunter.Services;

public interface IPatchService
{
    Task<bool> ApplyPatchAsync(Rom rom, IProgress<TaskProgressUpdate>? progress = null);
}
