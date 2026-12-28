using System;
using System.Collections.Generic;
using RetroHunter.Models;
using RetroHunter.Utils.Matchers;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Services;

public class MatcherFactory(
    IDiskImageFactory? diskImageFactory = null,
    IProcessRunner? processRunner = null)
{
    public MatcherFactory() : this(null, null)
    {
    }

    public MatcherBase CreateMatcher(Dictionary<string, Rom> romsDictionary, GameSystem system,
        RetroHunterSettings settings, MatcherCache? cache = null)
    {
        return system.GameSystemType switch
        {
            GameSystemType.GameBoy or
                GameSystemType.GameBoyColor or
                GameSystemType.GameBoyAdvance or
                GameSystemType.PokemonMini or
                GameSystemType.VirtualBoy or
                GameSystemType.Atari2600 or
                GameSystemType.AtariJaguar or
                GameSystemType.Sg1000 or
                GameSystemType.MasterSystem or
                GameSystemType.GameGear or
                GameSystemType.Genesis or
                GameSystemType.Sega32x or
                GameSystemType.Pc8000 or
                GameSystemType.AmstradCPC or
                GameSystemType.AppleII or
                GameSystemType.Arcadia2001 or
                GameSystemType.ColecoVision or
                GameSystemType.ElektorTvGamesComputer or
                GameSystemType.FairchildChannelF or
                GameSystemType.Intellivision or
                GameSystemType.IntertonVC4000 or
                GameSystemType.MagnavoxOdyssey2 or
                GameSystemType.MegaDuck or
                GameSystemType.Msx or
                GameSystemType.Uzebox or
                GameSystemType.Vectrex or
                GameSystemType.Wasm4 or
                GameSystemType.Supervision or
                GameSystemType.WonderSwan or
                GameSystemType.NeoGeoPocket
                => new Md5Matcher(system, romsDictionary, cache),
            GameSystemType.Nes => new NesMatcher(system, romsDictionary, cache),
            GameSystemType.SuperNintendo => new SnesMatcher(system, romsDictionary, cache),
            GameSystemType.Nintendo64 => new N64Matcher(system, romsDictionary, cache),
            GameSystemType.GameCube or
                GameSystemType.Wii => new GameCubeMatcher(
                    system,
                    romsDictionary,
                    settings.DolphinToolExePath,
                    cache,
                    processRunner),
            GameSystemType.NintendoDS or
                GameSystemType.NintendoDSi => new NdsMatcher(system, romsDictionary, cache),
            GameSystemType.PlayStation => new Ps1Matcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.PlayStation2 => new Ps2Matcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.Psp => new PspMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.Atari7800 => new Atari7800Matcher(system, romsDictionary, cache),
            GameSystemType.AtariJaguarCD => new JaguarCDMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.AtariLynx => new LynxMatcher(system, romsDictionary, cache),
            GameSystemType.Saturn or
                GameSystemType.SegaCD => new SegaSaturnAndCDMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.Dreamcast => new DreamcastMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.PcEngine => new PcEngineMatcher(system, romsDictionary, cache),
            GameSystemType.PcEngineCD => new PcEngineCDMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.PcFx => new PcFxMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.NeoGeoCD => new NeoGeoCDMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.ThreeDo => new ThreeDOMatcher(system, romsDictionary, cache, diskImageFactory),
            GameSystemType.Arcade => new FileNameHashMatcher(system, romsDictionary, cache),
            GameSystemType.Arduboy => new ArduboyMatcher(system, romsDictionary, cache),
            _ => throw new Exception($"Unknown matcher for Game System {system.GameSystemType}")
        };
    }
}