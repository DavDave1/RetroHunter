using System;
using System.Collections.Generic;
using System.Linq;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Models;

public class Ra2DatModel : ModelBase
{
    public UserConfig UserConfig { get; set; } = new();

    public List<GameSystem> Systems { get; set; } = [];

    public bool InitGameSystems()
    {
        var added = false;
        foreach (var type in Enum.GetValues<GameSystemType>())
            if (Systems.All(s => s.GameSystemType != type))
            {
                Systems.Add(new GameSystem(type));
                added = true;
            }

        return added;
    }

    public void InitParents()
    {
        Systems.ForEach(s => s.InitParents(this));
    }
}