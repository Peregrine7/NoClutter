# HUD Declutter

A mod for [Nuclear Option](https://store.steampowered.com/app/2168680/Nuclear_Option/) that clears up the HUD, so the icons you can see are the ones that matter.

> **AI-created:** all of this mod's code and documentation was written by AI (Anthropic's Claude Opus 5.6). A human provided the ideas, direction and in-game testing.


![Turning declutter on, flying towards a mountain ridge](docs/declutter-2.gif)

## What it does

Each effect means one thing, and they can stack on the same icon.

| When a unit is... | Its icon |
| --- | --- |
| Far away | Dims in steps, then hides |
| Behind terrain | Gets stripes |
| Not seen for a while (the "?" state) | Breaks up with static, on the HUD and the map |
| Low priority, such as friendly vehicles | Shrinks to a dot, or hides |

Mission objective markers are hidden on the HUD by default. They stay on the map, and `Light` mode or the `Objectives` setting brings them back.

Selected targets, missiles your warning system has detected and radars locked onto you always show at full size and brightness. So do missiles you fired, unless you turn that off. Behind terrain, targets and missiles locked onto you get a few thin cuts instead of stripes. Other enemies that can reach you are never dimmed, shrunk or hidden.

Enemy missiles that aren't locked onto you stay fully visible only while they point roughly your way with no terrain in between. The rest shrink to faint 2x2 dots. Turn off *Only missiles facing you* to keep them all visible.

### Line of sight

Icons are striped while terrain is in the way, and go solid when you have a clear view.

![An aircraft icon changing from striped to solid as it clears a ridge](docs/line-of-sight.gif)

### Stale tracks

Units with an out-of-date position flicker with static on the map.

![Map icons flickering with static](docs/stale-tracks.gif)

## Install

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64) for Nuclear Option.
2. Download the **HudDeclutter** zip from [Releases](https://github.com/Peregrine7/NoClutter/releases/latest).
3. With the game closed, extract it into your Nuclear Option folder, the one with `NuclearOption.exe` in it. The mod ends up at `BepInEx/plugins/HudDeclutter/HudDeclutter.dll`.

To uninstall, delete the `BepInEx/plugins/HudDeclutter` folder.

## Build it yourself

You need the [.NET SDK](https://dotnet.microsoft.com/download). If the game isn't in the default Steam folder, create `GameDir.local.targets` next to the project first:

```xml
<Project><PropertyGroup><GameDir>D:\SteamLibrary\steamapps\common\Nuclear Option</GameDir></PropertyGroup></Project>
```

Then, with the game closed, build it and copy it into the game:

```powershell
dotnet build HudDeclutter.csproj -c Release -p:InstallToGame=true
```

Leave out `-p:InstallToGame=true` to build only.

## Use

Bind these in the game under **Settings > Controls > Flight Controls**. Neither has a default.

- **HUD Declutter Cycle Mode**: Off, Light, Standard (the default), Minimal, Custom.
- **HUD Declutter Show All (Hold)**: shows every icon while held.

Every rule, distance and effect can be changed: see [Configuration](docs/CONFIGURATION.md).

## Compatibility

Written for Nuclear Option 0.35. It works with both the 3D HUD and the classic one, and doesn't need any other mod. NO_Optimisation has its own distance hiding for neutral icons (5 km by default), which still applies. See [Tests](docs/TESTING.md) for what is and isn't checked automatically.

## Credits and license

[MIT](LICENSE). The code that adds the control bindings follows [ArcadeCam](https://github.com/deworadityapanji-ai/ArcadeCam), a fork of [ChaseCamPlus by CarloApri](https://github.com/CarloApri/NO-ChaseCamPlus). This is an unofficial fan mod, not affiliated with the game's developers.
