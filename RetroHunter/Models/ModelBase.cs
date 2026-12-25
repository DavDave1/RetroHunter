using System.Text.Json.Serialization;

namespace RetroHunter.Models;

public class ModelBase
{
    public ModelBase()
    {
    }

    public ModelBase(ModelBase parent)
    {
        Parent = parent;
    }

    [JsonIgnore] public ModelBase? Parent { get; set; }
}