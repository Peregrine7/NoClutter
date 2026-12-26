# Configuration

All settings are in Configuration Manager or `BepInEx/config/HudDeclutter.cfg`, and none need a restart.

In the menu, hover over a setting's name to see what it does. It is grouped by what you are changing:

| Menu group | Contains |
| --- | --- |
| Mode | The mode, and whether the select button can pick hidden icons |
| Distance | Where each distance band starts for ground and air units, how much it dims, and the opacity of each level |
| Behind terrain | The rule, and how the stripes look |
| Out-of-date position | The rules for the HUD and the map, and how the static looks |
| Unit types and objectives | Friendly, enemy and neutral units, and mission objectives |
| Situational | Wrong weapon, already a dot, away from view centre, too many icons |
| Threats and missiles | What is protected from decluttering |
| Advanced | Fading, pulse, stripe spacing and the mode name. Shown when *Advanced settings* is ticked at the top of the menu |

The rows for Custom mode's rules are faded in the other modes. Clicking one switches to Custom.

The names below are the ones in the config file. The menu shortens the choices: Light, Medium and Heavy are `DimLight`, `Dim` and `DimHeavy`, and Dot, 2x2 px and 1 px are `Minimize`, `Pixel2x2` and `Pixel1x1`.

## How icons change

Four separate things can happen to an icon. Each has its own cause, and they stack: a distant unit behind a hill that nobody has seen for a while is dimmed, striped and full of static.

| Cause | Changes | Choices |
| --- | --- | --- |
| Distance | Opacity | `Normal`, `DimLight` (50%), `Dim` (25%), `DimHeavy` (10%), `Hide` |
| Terrain in the way | Stripes, at any distance | `Normal`, `Striped`, `Hide` |
| Position out of date (the "?" state, unseen for 10 s) | Static | `Normal`, `Static`, `Hide` |
| Everything else | Size | `Normal`, `Minimize` (the game's small dot), `Pixel2x2`, `Pixel1x1`, `Hide` |

If several size rules match, the strongest wins. `Hide` from any rule hides the icon. The 2x2 and 1x1 dots are too small to show stripes or static, but they still dim.

## Modes

Switch with **HUD Declutter Cycle Mode**, or set `Mode` in Configuration Manager.

| Rule | Light | Standard (default) | Minimal |
| --- | --- | --- | --- |
| `BeyondClose`: past 1.3 km (surface) or 10 km (air) | - | DimLight | Dim |
| `BeyondFar`: past 12 km or 35 km | DimLight | Dim | DimHeavy |
| `Distant`: past 20 km or 100 km | Dim | Hide | Hide |
| `TerrainBlocked` | Striped | Striped | Hide |
| `UnknownPosition` | Static | Static | Hide |
| `GameMinimized`: icons the game shrinks to a dot | - | - | Hide |
| `WrongWeapon`: enemies your selected weapon can't damage | - | - | Pixel2x2 |
| `OutsideFocus`: over 15° from the centre of your view | - | - | - |
| `Crowded`: beyond the nearest 40 icons in view | - | - | Hide |
| `FriendlyAircraft` | - | - | - |
| `FriendlySurface`: vehicles, ships | - | Minimize | Hide |
| `FriendlyBuildings`: including helipads and hangars | - | Hide | Hide |
| `FriendlyMissiles` | - | Hide | Hide |
| `EnemyBuildings` | - | - | Minimize |
| `Neutral` | - | Hide | Hide |
| `Objectives`: mission objective markers and their text | - | Hide | Hide |

**Off** is the stock HUD. **Custom** lets you set each rule; editing any of its rules switches to it. The mode is shown on the HUD for a moment whenever it changes (see *Advanced*).

## Distances

Set the three distances separately for surface units and for aircraft and missiles. Only the furthest one passed counts.

Units nearer than Close are never dimmed by distance. They are still striped behind terrain, and `TerrainBlocked = Hide` stripes them instead of hiding them.

## Fine-tuning

Stripes, applied while you play:

- `StripePattern`: Diagonal, DiagonalReversed, Horizontal, Vertical, CrossHatch or Checker.
- `StripeStyle`: `Dashed` cuts the pattern out of the icon's lines. `Hatched` keeps the outline and fills the inside, which stands out more.
- `StripeSpacing`, `StripeThickness`, `StripeGapOpacity`: how bold the pattern is.
- `StripeScrollSpeed`: stripes scroll across the icon. 0 keeps them still.
- `StripedDotScale`: enlarges striped dots. They are only 3 to 6 pixels wide at 1080p, so raise this if the pattern is hard to see.

Static, shared by the map and the HUD: `StaticAmount`, `NoiseOpacity`, `StaticSpeed` and `StaticDetail`. `StaticAmount` is how much of the icon goes missing. `NoiseOpacity` (*Added noise* in the menu) adds faint squares that roughly follow its shape, in the icon's colour, at 10% of its opacity by default; 0 turns them off. Small HUD icons use fewer, larger chunks.

Icons can also pulse in opacity. Choose which with `Pulse` under *Advanced*: None (default), Striped, Static, Dimmed, Pixels or All. `PulseSpeed` and `PulseDepth` adjust it. Icons shown normally never pulse, so the game's own flashing for incoming missiles stays distinct.

## Enemy missiles

An enemy missile stays fully visible only while it points within `ApproachAngle` (45°) of you with no terrain in between. Turn off `OnlyApproachingMissiles` (*Only missiles facing you* in the menu) to count every enemy missile as a threat instead. The rest get:

- `OtherMissilesSize`: `Normal`, `Minimize`, `Pixel2x2` (default), `Pixel1x1` or `Hide`.
- `OtherMissilesDim`: `Normal`, `DimLight` (default), `Dim`, `DimHeavy` or `Hide`.

They also follow the distance, terrain and other rules like any other unit, so in Standard they hide past 100 km. It works in every mode except Off.

Missiles locked onto you always stay at full size and brightness, whichever way they point and even behind terrain (see below). A missile nobody can see any more is judged by the way it was last seen pointing.

## Objectives and the map

`Objectives` can be `Normal`, `DimLight`, `Dim`, `DimHeavy` or `Hide`. It covers the arrow or dot, the area circle, and the name and distance text on the HUD, all together. Objectives stay on the map, where the game's own map options can hide them.

On the map and minimap, units in the "?" state show static: small chunks of the icon drop out and keep changing, with about 15 to 30% missing at a time. This works in every mode except Off, whatever `UnknownPosition` is set to. `UnknownStatic` (*On the map* in the menu) turns it off.

## Never decluttered

- Missiles aimed at you, once your warning system has detected them (the ones that flash yellow). They always show at full size and brightness on the HUD, with no static, on the map too. Behind terrain they get thin cuts (see below). They also stay on the HUD with your landing gear down, when the game hides everything except aircraft. No setting changes this, but in Off mode you get the game's own behaviour.
- Missiles, bombs and rockets fired by the aircraft you are flying. They stay at full size and brightness at any range, and with the landing gear down. Turn off `OwnMissilesFull` (*Own missiles always full* in the menu) to treat them like other friendly missiles.
- Anything you have locked, and radars locked onto you.
- New contacts, for their first 4 seconds.
- Threats: approaching enemy missiles (see *Enemy missiles*), and enemies within 1.25x their longest anti-air range. By default (`ThreatProtection = NeverHidden`) they are never dimmed, shrunk or hidden, but still get stripes and static at full brightness. `Full` leaves them untouched; `None` removes the exemption.

Targets you have locked and missiles locked onto you get thin cuts while behind terrain, much lighter than stripes. `LockedCutSize` (*Cuts on locked targets* in the menu, 20%) sets how much is cut away; 0 turns them off. They use your `StripePattern` (diagonal if that is CrossHatch or Checker) and `StripeScrollSpeed`, and appear whenever `TerrainBlocked` isn't `Normal`.

Hidden units can't be picked with the HUD select button unless you turn on `TargetHiddenIcons`. You can still select them on the map.
