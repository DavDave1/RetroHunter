using System;
using System.Collections.Generic;

namespace RetroHunter.Models;

public static class GameSystemData
{
    // values must match https://github.com/warmenhoven/rcheevos/blob/develop/include/rc_consoles.h
    public enum GameSystemType
    {
        Genesis = 1,
        Nintendo64 = 2,
        SuperNintendo = 3,
        GameBoy = 4,
        GameBoyAdvance = 5,
        GameBoyColor = 6,
        Nes = 7,
        PcEngine = 8,
        SegaCD = 9,
        Sega32x = 10,
        MasterSystem = 11,
        PlayStation = 12,
        AtariLynx = 13,
        NeoGeoPocket = 14,
        GameGear = 15,
        GameCube = 16,
        AtariJaguar = 17,
        NintendoDS = 18,
        Wii = 19,
        PlayStation2 = 21,
        MagnavoxOdyssey2 = 23,
        PokemonMini = 24,
        Atari2600 = 25,
        Arcade = 27,
        VirtualBoy = 28,
        Msx = 29,
        Sg1000 = 33,
        AmstradCPC = 37,
        AppleII = 38,
        Saturn = 39,
        Dreamcast = 40,
        Psp = 41,
        ThreeDo = 43,
        ColecoVision = 44,
        Intellivision = 45,
        Vectrex = 46,
        Pc8000 = 47,
        PcFx = 49,
        Atari7800 = 51,
        WonderSwan = 53,
        NeoGeoCD = 56,
        FairchildChannelF = 57,
        Supervision = 63,
        MegaDuck = 69,
        Arduboy = 71,
        Wasm4 = 72,
        Arcadia2001 = 73,
        IntertonVC4000 = 74,
        ElektorTvGamesComputer = 75,
        PcEngineCD = 76,
        AtariJaguarCD = 77,
        NintendoDSi = 78,
        Uzebox = 80
    }

    public enum CompressionKind
    {
        None = 0,
        DolphinTool,
        Chdman,
        Zip
    }

    public sealed record GameSystemDescriptor(
        string Name,
        GameSystemCompany Company,
        string IconUrl,
        string RetroAchievementsFolderName,
        string EmuDeckFolderName,
        IReadOnlyList<string> Extensions,
        long RomSizeLimit,
        CompressionKind CompressionKind);

    private static readonly Dictionary<GameSystemType, GameSystemDescriptor> SystemDescriptors = new()
    {
        // Nintendo
        [GameSystemType.GameBoy] = new(
            "Game Boy",
            GameSystemCompany.Nintendo,
            "",
            "Game Boy",
            "gb",
            [".gb"],
            0,
            CompressionKind.Zip),
        [GameSystemType.GameBoyColor] = new(
            "Game Boy Color",
            GameSystemCompany.Nintendo,
            "",
            "Game Boy Color",
            "gbc",
            [".gbc"],
            0,
            CompressionKind.Zip),
        [GameSystemType.GameBoyAdvance] = new(
            "Game Boy Advance",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Gameboy Advance.png",
            "Game Boy Advance",
            "gba",
            [".gba"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Nes] = new(
            "NES/Famicom",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo NES.png",
            "NES",
            "nes",
            [".nes", ".fds"],
            0,
            CompressionKind.Zip),
        [GameSystemType.SuperNintendo] = new(
            "SNES/Super Famicom",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo SNES.png",
            "SNES",
            "snes",
            [".sfc", ".smc"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Nintendo64] = new(
            "Nintendo 64",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo 64.png",
            "Nintendo 64",
            "n64",
            [".d64", ".ndd", ".n64", ".v64", ".z64"],
            0,
            CompressionKind.Zip),
        [GameSystemType.GameCube] = new(
            "Game Cube",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo Gamecube.png",
            "Game Cube",
            "gc",
            [".iso", ".gcz", ".rvz"],
            0,
            CompressionKind.DolphinTool),
        [GameSystemType.Wii] = new(
            "Wii",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo Wii.png",
            "Wii",
            "wii",
            [".iso", ".gcz", ".rvz", ".wbfs"],
            0,
            CompressionKind.DolphinTool),
        [GameSystemType.NintendoDS] = new(
            "Nintendo DS",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo DS.png",
            "Nintendo DS",
            "nds",
            [".nds"],
            0,
            CompressionKind.Zip),
        [GameSystemType.NintendoDSi] = new(
            "Nintendo DSi",
            GameSystemCompany.Nintendo,
            "avares://RetroHunter/Assets/GameSystem/Nintendo DS.png",
            "Nintendo DSi",
            "nds",
            [".nds"],
            0,
            CompressionKind.Zip),
        [GameSystemType.PokemonMini] = new(
            "Pokemon Mini",
            GameSystemCompany.Nintendo,
            "",
            "Pokemon Mini",
            "pokemini",
            [".min"],
            0,
            CompressionKind.Zip),
        [GameSystemType.VirtualBoy] = new(
            "Virtual Boy",
            GameSystemCompany.Nintendo,
            "",
            "Virtual Boy",
            "virtualboy",
            [".vb", ".vboy"],
            0,
            CompressionKind.Zip),

        // Sony
        [GameSystemType.PlayStation] = new(
            "PlayStation",
            GameSystemCompany.Sony,
            "",
            "PlayStation",
            "psx",
            [".cue", ".iso", ".chd"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.PlayStation2] = new(
            "PlayStation 2",
            GameSystemCompany.Sony,
            "avares://RetroHunter/Assets/GameSystem/Sony Playstation 2.png",
            "PlayStation 2",
            "ps2",
            [".iso", ".chd"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.Psp] = new(
            "PlayStation Portable",
            GameSystemCompany.Sony,
            "avares://RetroHunter/Assets/GameSystem/Sony Playstation Portable.png",
            "PlayStation Portable",
            "psp",
            [".iso", ".chd"],
            0,
            CompressionKind.Chdman),

        // Atari
        [GameSystemType.Atari2600] = new(
            "Atari 2600",
            GameSystemCompany.Atari,
            "",
            "Atari 2600",
            "atari2600",
            [".a26"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Atari7800] = new(
            "Atari 7800",
            GameSystemCompany.Atari,
            "",
            "Atari 7800",
            "atari7800",
            [".a78"],
            0,
            CompressionKind.Zip),
        [GameSystemType.AtariJaguar] = new(
            "Atari Jaguar",
            GameSystemCompany.Atari,
            "",
            "Atari Jaguar",
            "atarijaguar",
            [".j64", ".rom"],
            0,
            CompressionKind.Zip),
        [GameSystemType.AtariJaguarCD] = new(
            "Atari Jaguar CD",
            GameSystemCompany.Atari,
            "",
            "Atari Jaguar CD",
            "atarijaguarcd",
            [".cue"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.AtariLynx] = new(
            "Atari Lynx",
            GameSystemCompany.Atari,
            "",
            "Atari Lynx",
            "lynx",
            [".lyx"],
            0,
            CompressionKind.Zip),

        // Sega
        [GameSystemType.Sg1000] = new(
            "SG-1000",
            GameSystemCompany.Sega,
            "",
            "SG-1000",
            "sg-1000",
            [".sg"],
            0,
            CompressionKind.None),
        [GameSystemType.MasterSystem] = new(
            "Master System",
            GameSystemCompany.Sega,
            "",
            "Master System",
            "mastersystem",
            [".sms"],
            0,
            CompressionKind.Zip),
        [GameSystemType.GameGear] = new(
            "Game Gear",
            GameSystemCompany.Sega,
            "",
            "Game Gear",
            "gamegear",
            [".gg"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Genesis] = new(
            "Genesis/Mega Drive",
            GameSystemCompany.Sega,
            "avares://RetroHunter/Assets/GameSystem/Sega Genesis.png",
            "Genesis/Mega Drive",
            "genesis",
            [".md"],
            0,
            CompressionKind.Zip),
        [GameSystemType.SegaCD] = new(
            "Sega CD",
            GameSystemCompany.Sega,
            "",
            "Sega CD",
            "segacd",
            [".cue", ".chd"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.Sega32x] = new(
            "32X",
            GameSystemCompany.Sega,
            "",
            "32X",
            "sega32x",
            [".32x"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Saturn] = new(
            "Saturn",
            GameSystemCompany.Sega,
            "avares://RetroHunter/Assets/GameSystem/Sega Saturn.png",
            "Saturn",
            "saturn",
            [".cue", ".chd"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.Dreamcast] = new(
            "Dreamcast",
            GameSystemCompany.Sega,
            "avares://RetroHunter/Assets/GameSystem/Sega Dreamcast.png",
            "Dreamcast",
            "dreamcast",
            [".cue", ".chd"],
            0,
            CompressionKind.Chdman),

        // NEC
        [GameSystemType.PcEngine] = new(
            "PC Engine/Turbografx-16",
            GameSystemCompany.NEC,
            "",
            "PC Engine",
            "pcengine",
            [".pce"],
            0,
            CompressionKind.Zip),
        [GameSystemType.PcEngineCD] = new(
            "PC Engine CD/Turbografx-CD",
            GameSystemCompany.NEC,
            "",
            "PC Engine CD",
            "pcenginecd",
            [".cue"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.Pc8000] = new(
            "PC-8000/8800",
            GameSystemCompany.NEC,
            "",
            "PC-8000",
            "pc88",
            [".88d", ".cmt", ".d88", ".t88", ".u88"],
            0,
            CompressionKind.Zip),
        [GameSystemType.PcFx] = new(
            "PC-FX",
            GameSystemCompany.NEC,
            "",
            "PC-FX",
            "pcfx",
            [".cue"],
            0,
            CompressionKind.Chdman),

        // SNK
        [GameSystemType.NeoGeoCD] = new(
            "Neo Geo CD",
            GameSystemCompany.SNK,
            "avares://RetroHunter/Assets/GameSystem/SNK Neo Geo.png",
            "Neo Geo CD",
            "neogeocd",
            [".cue"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.NeoGeoPocket] = new(
            "Neo Geo Pocket",
            GameSystemCompany.SNK,
            "",
            "Neo Geo Pocket",
            "ngp",
            [".ngp", ".ngc"],
            0,
            CompressionKind.Zip),

        // Other
        [GameSystemType.ThreeDo] = new(
            "3DO Interactive Multiplayer",
            GameSystemCompany.Other,
            "",
            "3DO Interactive Multiplayer",
            "3do",
            [".cue"],
            0,
            CompressionKind.Chdman),
        [GameSystemType.AmstradCPC] = new(
            "Amstrad CPC",
            GameSystemCompany.Other,
            "",
            "Amstrad CPC",
            "amstradcpc",
            [],
            0,
            CompressionKind.None),
        [GameSystemType.AppleII] = new(
            "Apple II",
            GameSystemCompany.Other,
            "",
            "Apple II",
            "apple2",
            [".ar2", ".woz"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Arcade] = new(
            "Arcade",
            GameSystemCompany.Other,
            "avares://RetroHunter/Assets/GameSystem/MAME.png",
            "Arcade",
            "fbneo",
            [".zip"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Arcadia2001] = new(
            "Arcadia 2001",
            GameSystemCompany.Other,
            "",
            "Arcadia 2001",
            "arcadia",
            [".bin"],
            65536,
            CompressionKind.Zip),
        [GameSystemType.Arduboy] = new(
            "Arduboy",
            GameSystemCompany.Other,
            "",
            "Arduboy",
            "arduboy",
            [".hex"],
            0,
            CompressionKind.None),
        [GameSystemType.ColecoVision] = new(
            "ColecoVision",
            GameSystemCompany.Other,
            "",
            "ColecoVision",
            "colecovision",
            [".col"],
            0,
            CompressionKind.None),
        [GameSystemType.ElektorTvGamesComputer] = new(
            "Elektor TV Games Computer",
            GameSystemCompany.Other,
            "",
            "Elektor TV Games Computer",
            "tvgc",
            [],
            0,
            CompressionKind.None),
        [GameSystemType.FairchildChannelF] = new(
            "Fairchild Channel F",
            GameSystemCompany.Other,
            "",
            "Fairchild Channel F",
            "channelf",
            [".bin"],
            65536,
            CompressionKind.Zip),
        [GameSystemType.Intellivision] = new(
            "Intellivision",
            GameSystemCompany.Other,
            "",
            "Intellivision",
            "intellivision",
            [".int"],
            0,
            CompressionKind.Zip),
        [GameSystemType.IntertonVC4000] = new(
            "Interton VC 4000",
            GameSystemCompany.Other,
            "",
            "Interton VC 4000",
            "vc4000",
            [".bin"],
            65536,
            CompressionKind.Zip),
        [GameSystemType.MagnavoxOdyssey2] = new(
            "Magnavox Odyssey 2",
            GameSystemCompany.Other,
            "",
            "Magnavox Odyssey 2",
            "odyssey2",
            [".bin"],
            8192,
            CompressionKind.Zip),
        [GameSystemType.MegaDuck] = new(
            "Mega Duck",
            GameSystemCompany.Other,
            "",
            "Mega Duck",
            "megaduck",
            [".bin"],
            65536,
            CompressionKind.Zip),
        [GameSystemType.Msx] = new(
            "MSX",
            GameSystemCompany.Other,
            "",
            "MSX",
            "msx",
            [".rom"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Uzebox] = new(
            "Uzebox",
            GameSystemCompany.Other,
            "",
            "Uzebox",
            "uzebox",
            [],
            0,
            CompressionKind.None),
        [GameSystemType.Vectrex] = new(
            "Vectrex",
            GameSystemCompany.Other,
            "",
            "Vectrex",
            "vectrex",
            [".vec"],
            0,
            CompressionKind.Zip),
        [GameSystemType.Wasm4] = new(
            "WASM-4",
            GameSystemCompany.Other,
            "",
            "WASM-4",
            "wasm4",
            [],
            0,
            CompressionKind.None),
        [GameSystemType.Supervision] = new(
            "Watara Supervision",
            GameSystemCompany.Other,
            "",
            "Watara Supervision",
            "supervision",
            [".sv"],
            0,
            CompressionKind.Zip),
        [GameSystemType.WonderSwan] = new(
            "WonderSwan",
            GameSystemCompany.Other,
            "",
            "WonderSwan",
            "wonderswan",
            [".ws", ".wsc"],
            0,
            CompressionKind.Zip)
    };

    public static IReadOnlyDictionary<GameSystemType, GameSystemDescriptor> Descriptors => SystemDescriptors;

    public static GameSystemDescriptor Descriptor(this GameSystemType type)
    {
        return SystemDescriptors.TryGetValue(type, out var descriptor)
            ? descriptor
            : throw new ArgumentOutOfRangeException(nameof(type), type, $"Unknown Game System {type}");
    }

    public static string Name(this GameSystemType type) => Descriptor(type).Name;

    public static string IconUrl(this GameSystemType type) => Descriptor(type).IconUrl;

    public static string IconUrl(this GameSystemCompany company)
    {
        return company switch
        {
            GameSystemCompany.Atari => "",
            GameSystemCompany.Nintendo => "",
            GameSystemCompany.Sega => "avares://RetroHunter/Assets/sega.png",
            GameSystemCompany.Sony => "",
            GameSystemCompany.NEC => "",
            GameSystemCompany.SNK => "",
            GameSystemCompany.Other => "",
            _ => throw new NotImplementedException($"Unknown icon url for Game System Company {company}")
        };
    }

    public static GameSystemCompany Company(this GameSystemType type) => Descriptor(type).Company;

    public static string FolderName(this GameSystemType type, DirStructureStyle style)
    {
        return style switch
        {
            DirStructureStyle.Retroachievements => Descriptor(type).RetroAchievementsFolderName,
            DirStructureStyle.EmuDeck => SystemDescriptors.TryGetValue(type, out var descriptor)
                ? descriptor.EmuDeckFolderName
                : throw new Exception($"Unknown emudeck folder name for {type}"),
            _ => throw new Exception($"Unknown dir structure style {style}")
        };
    }

    public static List<string> Extensions(this GameSystemType type) => [.. Descriptor(type).Extensions];

    public static long RomSizeLimit(this GameSystemType type) => Descriptor(type).RomSizeLimit;

    public static CompressionKind GetCompressionKind(this GameSystemType type) => Descriptor(type).CompressionKind;
}