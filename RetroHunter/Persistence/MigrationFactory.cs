using System;
using System.Collections.Generic;
using RetroHunter.Models;
using RetroHunter.Persistence.Migrations;

namespace RetroHunter.Persistence;

public static class MigrationFactory
{
    private static readonly Dictionary<Type, IMigration> _migrations = [];

    static MigrationFactory()
    {
    }


    public static bool ExecuteAll(Ra2DatModel model)
    {
        var modelChanged = false;
        foreach (var migration in _migrations.Values) modelChanged |= migration.Execute(model);

        return modelChanged;
    }
}