using System;
using System.Collections.Generic;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Models;

public class Ra2DatModel : ModelBase
{
    public UserConfig UserConfig { get; set; } = new();

    public List<GameSystem> Systems { get; set; } = [];

    public void InitGameSystems()
    {
        foreach (var type in Enum.GetValues<GameSystemType>()) Systems.Add(new GameSystem(type));
    }

    public void InitParents()
    {
        Systems.ForEach(s => s.InitParents(this));
    }
}