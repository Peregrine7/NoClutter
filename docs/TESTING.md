# Tests

```powershell
dotnet run --project tests/Rules.Tests
```

`tests/Patch.Tests` applies the hooks to your installed game's code inside the game's own Mono runtime, without starting the game. Build `host`, `payload` and the mod, then run `Host.dll <game folder> <Payload.exe> <HudDeclutter.dll>`. It prints "out of sync" warnings from Mono, which are expected outside Unity.

These cover the rules and whether the hooks fit the game. They can't show how it looks, so check in flight:

- [ ] The log says `Added N altered icons to the 3D HUD atlas`, with no HUD Declutter errors.
- [ ] On the classic HUD (which UI Plus switches to for some of its HUD features), the log says `Drawing stripes on the classic HUD` and `Drawing static on the classic HUD` once each appears.
- [ ] Each mode in both HUD styles: opacity, stripes, and no flicker.
- [ ] Striped icons and dots keep their shape, and changing the pattern updates them within a second.
- [ ] Stripes scroll smoothly without a jump, and stop when the speed is 0.
- [ ] Pulse affects only the chosen effects.
- [ ] Pixel2x2 and Pixel1x1 are sharp and the right size.
- [ ] The mode appears on the HUD when cycled and when changed in Configuration Manager.
- [ ] Icons dim in steps with distance. A ridge stripes them at any distance, aircraft included, without dimming close ones.
- [ ] A distant unit behind terrain that nobody has seen for 10 s is dimmed, striped and shows static, all at once.
- [ ] A SAM in range stays visible in Minimal; an incoming missile is always full brightness.
- [ ] Cycle to Off, and hold Show All: every icon returns to its normal size and look.
- [ ] Objective markers and their text dim or disappear together with each `Objectives` setting, in both HUD styles, and return in Off or while holding Show All.
- [ ] On the map and minimap, a unit unseen for 10 s shows static, and it clears within a second of being spotted.
- [ ] The select button ignores hidden icons.
- [ ] Frame rate in a large mission, compared with Off.
