using System;
using Microsoft.Extensions.Logging;
using RetroHunter.Models;

namespace RetroHunter.Services;

public interface ICompressServiceFactory
{
    ICompressService CreateCompressService(RetroHunterSettings settings, Rom rom);
}

public class CompressServiceFactory(ILoggerFactory loggerFactory) : ICompressServiceFactory
{
    public ICompressService CreateCompressService(RetroHunterSettings settings, Rom rom)
    {
        var game = rom.Game ?? throw new Exception($"Game is null for rom ${rom.RaName}");
        var gameSystem = game.GameSystem ?? throw new Exception($"GameSystem is null for rom ${game.Name}");

        var gameSystemType = gameSystem.GameSystemType;

        return gameSystemType.GetCompressionKind() switch
        {
            GameSystemData.CompressionKind.DolphinTool
                => new DolphinTool(loggerFactory.CreateLogger<DolphinTool>(), settings.DolphinToolExePath),
            GameSystemData.CompressionKind.Chdman
                => new Chdman(loggerFactory.CreateLogger<Chdman>(), settings.ChdmanExePath),
            GameSystemData.CompressionKind.Zip
                => throw new Exception(
                    $"zip compression service not yet implemented for {gameSystemType.Name()}"),
            GameSystemData.CompressionKind.None
                => throw new Exception($"compression service not available for {gameSystemType.Name()}"),
            _ => throw new Exception(
                $"Compression service not available for unknown game system {gameSystemType.Name()}")
        };
    }
}