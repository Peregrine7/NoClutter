# Configuration

All settings are in Configuration Manager or `BepInEx/config/HudDeclutter.cfg`, and none need a restart.

## How icons change

Four separate things can happen to an icon. Each has its own cause, and they stack: a distant unit behind a hill that nobody has seen for a while is dimmed, striped and full of static.

| Cause | Changes | Choices |
| --- | --- | --- |
| Distance | Opacity | `Normal`, `DimLight` (50%), `Dim` (25%), `DimHeavy` (10%), `Hide` |
| Terrain in the way | Stripes, at any distance | `Normal`, `Striped`, `Hide` |
| Position out of date (the "?" state, unseen for 10 s) | Static | `Normal`, `Static`, `Hide` |
| Everything else | Size | `Normal`, `Minimize` (the game's small dot), `Pixel2x2`, `Pixel1x1`, `Hide` |

![Simulated preview of each effect](effects-preview.png)

*Simulated from the game's icons and marker shader at 1080p, enlarged, with approximate glow. Not a screenshot.*

If several size rules match, the strongest wins. `Hide` from any rule hides the icon. The 2x2 and 1x1 dots are too small to show stripes or static, but they still dim.

## Modes

Switch with **HUD Declutter Cycle Mode**, or set `Mode` in Configuration Manager.

| Rule | Light | Standard (default) | Minimal |
| --- | --- | --- | --- |
| `BeyondClose`: past 6 km (surface) or 15 km (air) | - | DimLight | Dim |
| `BeyondFar`: past 12 km or 35 km | DimLight | Dim | DimHeavy |
| `Distant`: past 20 km or 60 km | Dim | Hide | Hide |
| `TerrainBlocked` | Striped | Striped | Hide |
| `UnknownPosition` | Static | Static | Hide |
| `GameMinimized`: icons the game shrinks to a dot | - | - | Hide |
| `WrongWeapon`: enemies your selected weapon can't damage | - | Minimize | Pixel2x2 |
| `OutsideFocus`: over 15° from the centre of your view | - | - | - |
| `Crowded`: beyond the nearest 40 icons in view | - | Minimize | Hide |
| `FriendlyAircraft` | - | - | - |
| `FriendlySurface`: vehicles, ships | - | Minimize | Hide |
| `FriendlyBuildings`: including helipads and hangars | - | Hide | Hide |
| `FriendlyMissiles` | - | Hide | Hide |
| `EnemyBuildings` | - | - | Minimize |
| `Neutral` | - | Hide | Hide |
| `Objectives`: mission objective markers and their text | - | - | Hide |

**Off** is the stock HUD. **Custom** lets you set each rule; editing any rule under *Custom mode* switches to it. The mode is shown on the HUD for a moment whenever it changes (see *Mode indicator* in the config).

## Distances

Set the three distances under *Distances*, separately for surface units and for aircraft and missiles. Only the furthest one passed counts.

Units nearer than Close are never dimmed by distance. They are still striped behind terrain, and `TerrainBlocked = Hide` stripes them instead of hiding them.

## Fine-tuning

Stripes, all under *Appearance* unless noted, and applied while you play:

- `StripePattern`: Diagonal, DiagonalReversed, Horizontal, Vertical, CrossHatch or Checker.
- `StripeStyle`: `Dashed` cuts the pattern out of the icon's lines. `Hatched` keeps the outline and fills the inside, which stands out more.
- `StripeSpacing`, `StripeThickness`, `StripeGapOpacity`: how bold the pattern is.
- `StripeScrollSpeed` (under *Animation*): stripes scroll across the icon. 0 keeps them still.
- `StripedDotScale`: enlarges striped dots. They are only 3 to 6 pixels wide at 1080p, so raise this if the pattern is hard to see.

Static, under *Map* and shared by the map and the HUD: `StaticAmount`, `StaticSpeed` and `StaticDetail`. Small HUD icons use fewer, larger chunks.

Icons can also pulse in opacity. Choose which with `Pulse` under *Animation*: None (default), Striped, Static, Dimmed, Pixels or All. `PulseSpeed` and `PulseDepth` adjust it. Icons shown normally never pulse, so the game's own flashing for incoming missiles stays distinct.

## Objectives and the map

`Objectives` can be `Normal`, `DimLight`, `Dim`, `DimHeavy` or `Hide`. It covers the arrow or dot, the area circle, and the name and distance text on the HUD, all together. Objectives stay on the map, where the game's own map options can hide them.

On the map and minimap, units in the "?" state show static: small chunks of the icon drop out and keep changing, with about 10 to 20% missing at a time. This works in every mode except Off, whatever `UnknownPosition` is set to. `UnknownStatic` under *Map* turns it off.

## Never decluttered

- Selected targets, missiles your warning system has detected, and radars locked onto you.
- New contacts, for their first 4 seconds.
- Threats: enemy missiles, and enemies within 1.25x their longest anti-air range. By default (`ThreatProtection = NeverHidden`) they are never dimmed, shrunk or hidden, but still get stripes and static at full brightness. `Full` leaves them untouched; `None` removes the exemption.

Hidden units can't be picked with the HUD select button unless you turn on `TargetHiddenIcons`. You can still select them on the map.
